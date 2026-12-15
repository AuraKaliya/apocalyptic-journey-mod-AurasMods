using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Inventory;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;

namespace Aura.Core.Inventory
{
    internal sealed partial class InventoryService
    {
        private readonly InventoryJournal journal;
        private readonly Action<string> log;
        private readonly OperationCoordinator operations;
        private IInventoryHost? native;
        [ThreadStatic] internal static bool ContinuingMeal;
        [ThreadStatic] internal static (string Operation,string Food)? Dining;
        internal event Action<ScopeRef,OwnerRef,string,string>? CompletedMeal;
        private readonly Dictionary<ScopeRef, (string Hash, long Revision)> observations = new Dictionary<ScopeRef, (string, long)>();

        internal InventoryService(string dataRoot, OperationCoordinator operations, Action<string> log, IInventoryHost? host = null)
        { journal = new InventoryJournal(dataRoot); this.operations = operations; this.log = log; native = host; }
        internal Func<ScopeRef,bool,string> MapRestriction=(_,_)=>"";
        internal void AttachNative() => native = NativeInventoryHost.Attach(OnLocalBite,()=>mealPolicy!=null,log);
        internal void CloseScope(ScopeRef scope) { observations.Remove(scope);(native as NativeInventoryHost)?.CloseMapVault(scope); }
        internal void Close() { currentBatch=null;mealPolicy=null;(native as IDisposable)?.Dispose(); native = null; observations.Clear(); }
        internal IInventoryApi Bind(SessionAccess access) => new Api(this, access);

        private Result<InventoryReading> Read(SessionAccess access, ScopeRef scope, OwnerRef owner, bool write)
        {
            var control = write ? access.CheckWrite(scope) : access.CheckRead(scope);
            if (!control.IsSuccess) return Result<InventoryReading>.Failure(control.Error);
            if (scope.Kind != ScopeKind.Adventure || !scope.Owner.Equals(OwnerRef.System))
                return Result<InventoryReading>.Failure(CoreErrorCode.InvalidInput, "A live adventure is required.");
            if (!access.HasLocalPlayer || owner.Kind != OwnerKind.Player || !owner.Equals(access.LocalPlayer))
                return Result<InventoryReading>.Failure(CoreErrorCode.NotAuthorized, "Only the local player's inventory is available.");
            if (native == null) return Result<InventoryReading>.Failure(CoreErrorCode.SourceUnavailable, "Native inventory is unavailable.");
            var state = native.Read();
            if (state.IsSuccess && state.Value.Player != owner.Id)
                return Result<InventoryReading>.Failure(CoreErrorCode.NotAuthorized, "The native role does not match the beneficiary.");
            return state;
        }

        private Revision Observe(ScopeRef scope, InventoryReading state)
        {
            string hash = state.Fingerprint();
            observations.TryGetValue(scope, out var last);
            if (last.Hash != hash) observations[scope] = last = (hash, last.Revision + 1);
            return new Revision(last.Revision);
        }

        private Result<InventorySnapshot> Snapshot(SessionAccess access, ScopeRef scope, OwnerRef owner)
        {
            var state = Read(access, scope, owner, false);
            if (!state.IsSuccess) return Result<InventorySnapshot>.Failure(state.Error);
            var value = state.Value;
            return Result<InventorySnapshot>.Success(new InventorySnapshot(scope, owner, Observe(scope, value),
                value.Items, value.Balances, value.VaultWindow != 0));
        }

        private Result<InventoryReceipt> Execute(SessionAccess access, InventorySnapshot snapshot, InventoryAction action,
            InventoryContainer? from, IReadOnlyList<string>? items, string intent, OperationId? staged = null)
        {
            if (snapshot == null || string.IsNullOrWhiteSpace(intent) || items == null || items.Count == 0 ||
                items.Any(string.IsNullOrWhiteSpace))
                return Result<InventoryReceipt>.Failure(CoreErrorCode.InvalidInput, "A snapshot, intent and concrete items are required.");
            if(action==InventoryAction.Eat&&currentBatch!=null)
                return Result<InventoryReceipt>.Failure(CoreErrorCode.Conflict,"正在享用本次美餐。");
            var live = Read(access, snapshot.Adventure, snapshot.Owner, true);
            if (!live.IsSuccess) return Result<InventoryReceipt>.Failure(live.Error);
            var state = live.Value;
            string operation = staged?.Value ?? InventoryJournal.Key(state.Save, state.Player, access.Provider.Value, access.Module.Value, intent);
            string request = InventoryJournal.Key(new[] { action.ToString(), from?.ToString() ?? "" }.Concat(items).ToArray());
            try
            {
                using var lease = journal.Lock(state.Save, state.Player);
                var record = journal.Read(operation);
                if (record == null)
                {
                    var revision = Observe(snapshot.Adventure, state);
                    if (!revision.Equals(snapshot.Revision))
                        return Result<InventoryReceipt>.Failure(new CoreError(CoreErrorCode.StaleRevision,
                            "The native inventory changed. Read the current snapshot.", "inventory", revision.Value, null));
                    record = new InventoryRecord { Operation = operation, Request = request, Save = state.Save, Player = state.Player,
                        Provider = access.Provider.Value, Module = access.Module.Value, Action = action,
                        Entries = items.Select(item => new InventoryEntry { Item = item, From = from }).ToList() };
                    journal.Save(record);
                }
                else if (record.Request != request || record.Save != state.Save || record.Player != state.Player ||
                    record.Provider != access.Provider.Value || record.Module != access.Module.Value)
                    return Result<InventoryReceipt>.Failure(CoreErrorCode.Conflict, "This inventory intent has another payload or owner.");

                return Complete(access, snapshot.Adventure, snapshot.Owner, record);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            { return Result<InventoryReceipt>.Failure(CoreErrorCode.NeedsReconciliation, "Inventory operation " + operation + ": " + ex.Message); }
        }

        private Result<InventoryReceipt> Complete(SessionAccess access, ScopeRef scope, OwnerRef owner, InventoryRecord record)
        {
            bool originalMeal=record.Action==InventoryAction.Eat&&!record.Entries.Any(e=>e.Result?.Status==InventoryChangeStatus.Applied);
            string firstFood="";
            try
            {
            foreach (var entry in record.Entries)
            {
                bool mayProveMove = record.Action == InventoryAction.Move && entry.Result?.Status == InventoryChangeStatus.NeedsReconciliation;
                if (entry.Result != null && !mayProveMove) continue;
                // The previous portion may have changed the recipient, capacity or location of the next item.
                var live = Read(access, scope, owner, true);
                if (!live.IsSuccess) return Result<InventoryReceipt>.Failure(live.Error);
                if (record.Save != live.Value.Save) return Result<InventoryReceipt>.Failure(CoreErrorCode.ScopeClosed, "The save changed during the operation.");
                var previous=Dining;var continuing=ContinuingMeal;
                try
                {
                    if(record.Action==InventoryAction.Eat){Dining=(record.Operation,entry.Item);ContinuingMeal=!originalMeal||firstFood.Length!=0;}
                    Settle(record, entry, live.Value);
                    if(originalMeal&&firstFood.Length==0&&entry.Result?.Status==InventoryChangeStatus.Applied)
                        firstFood=live.Value.Find(entry.Item).FirstOrDefault()?.DefinitionId??"";
                }
                finally{Dining=previous;ContinuingMeal=continuing;}
            }
            return ReceiptOf(record, owner);
            }
            finally
            {
                if(firstFood.Length!=0)try{CompletedMeal?.Invoke(scope,owner,record.Operation,firstFood);}
                catch(Exception error){Diag.For(log, "inventory.meal-presentation-failed")?.Write(("operation", record.Operation), ("reason", error.GetBaseException()));}
            }
        }
        private static Result<InventoryReceipt> ReceiptOf(InventoryRecord record, OwnerRef owner) =>
            Result<InventoryReceipt>.Success(new InventoryReceipt(new OperationId(record.Operation), owner, record.Entries.Select(e => e.Result!)));

        private void Settle(InventoryRecord record, InventoryEntry entry, InventoryReading state)
        {
            if (entry.Before != null)
            {
                // Only a vault transfer has a stable, independently readable destination after reopening the game.
                var observed = state.Find(entry.DestinationId ?? entry.Item);
                bool proved = record.Action == InventoryAction.Move && observed.Length == 1 &&
                    Destination(entry.From!.Value, observed[0].Container);
                if (!proved && entry.Result != null) return;
                Finish(record, entry, proved ? InventoryChangeStatus.Applied : InventoryChangeStatus.NeedsReconciliation,
                    proved ? "Recovered from the native item's destination." : "The native outcome cannot be established after interruption.",
                    observed.Length == 1 ? observed[0].Container : (InventoryContainer?)null, state.Balances);
                return;
            }
            entry.Before = state.Balances;
            if (record.Action != InventoryAction.Eat && state.VaultWindow == 0)
            { Finish(record, entry, InventoryChangeStatus.Rejected, "The native vault is closed.", entry.From, state.Balances); return; }
            if (entry.From.HasValue && state.Find(entry.Item).Count(i => i.Container == entry.From.Value) != 1)
            { Finish(record, entry, InventoryChangeStatus.Rejected, "The instance is missing or ambiguous in its source.", entry.From, state.Balances); return; }
            journal.Save(record);
            Result<Unit> applied;
            Result<InventoryReading> after;
            try
            {
                applied = native!.Apply(record.Action, entry.From, entry.Item, id =>
                {
                    if (record.Action != InventoryAction.Move || string.IsNullOrWhiteSpace(id) || id == (entry.DestinationId ?? entry.Item)) return;
                    entry.DestinationId = id;
                    journal.Save(record);
                });
                after = native.Read();
            }
            catch (Exception ex)
            {
                Finish(record, entry, InventoryChangeStatus.NeedsReconciliation,
                    "Native outcome requires verification: " + ex.GetBaseException().Message, null, state.Balances, afterObserved: false);
                return;
            }
            if (!after.IsSuccess || after.Value.Player != record.Player || after.Value.Save != record.Save)
            { Finish(record, entry, InventoryChangeStatus.NeedsReconciliation, "The original inventory is unavailable after the native call.", null, state.Balances, afterObserved: false); return; }
            var actual = after.Value;
            var found = actual.Find(entry.DestinationId ?? entry.Item);
            InventoryContainer? location = found.Length == 1 ? found[0].Container : (InventoryContainer?)null;
            bool changed;
            switch (record.Action)
            {
                case InventoryAction.Move: changed = location.HasValue && Destination(entry.From!.Value, location.Value); break;
                case InventoryAction.Eat: changed = found.Length == 0; break;
                case InventoryAction.DepositMoney: changed = actual.Balances.MoneyDepositsLeft < state.Balances.MoneyDepositsLeft; break;
                default: changed = actual.Balances.MoneyWithdrawalsLeft < state.Balances.MoneyWithdrawalsLeft; break;
            }
            var status = changed && applied.IsSuccess ? InventoryChangeStatus.Applied :
                changed || (record.Action == InventoryAction.Move && !location.HasValue) ?
                InventoryChangeStatus.NeedsReconciliation : InventoryChangeStatus.Rejected;
            string reason = !applied.IsSuccess ? applied.Error.Message : status == InventoryChangeStatus.NeedsReconciliation ?
                "The moved native instance could not be uniquely located." : changed ? "" : "The native rules declined the requested action.";
            Finish(record, entry, status, reason, location, actual.Balances);
        }

        private Result<InventoryReceipt> GetReceipt(SessionAccess access, ScopeRef adventure, OwnerRef owner, OperationId operation, bool reconcile)
        {
            if (operation.Value == null || operation.Value.Length != 64 || !operation.Value.All(Uri.IsHexDigit))
                return Result<InventoryReceipt>.Failure(CoreErrorCode.InvalidInput, "Invalid inventory operation ID.");
            var state = Read(access, adventure, owner, reconcile);
            if (!state.IsSuccess) return Result<InventoryReceipt>.Failure(state.Error);
            try
            {
                using var lease = reconcile ? journal.Lock(state.Value.Save, owner.Id) : null;
                var record = journal.Read(operation.Value);
                if (record == null) return Result<InventoryReceipt>.Failure(CoreErrorCode.SourceUnavailable, "Unknown inventory operation.");
                if (record.Player != owner.Id || record.Save != state.Value.Save || record.Provider != access.Provider.Value || record.Module != access.Module.Value)
                    return Result<InventoryReceipt>.Failure(CoreErrorCode.NotAuthorized, "The inventory operation belongs to a different owner.");
                if (reconcile) return Complete(access, adventure, owner, record);
                if (record.Entries.Any(e => e.Result == null))
                    return Result<InventoryReceipt>.Failure(CoreErrorCode.NeedsReconciliation, "Resubmit the original inventory intent to reconcile its observed items.");
                return ReceiptOf(record, owner);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            { return Result<InventoryReceipt>.Failure(CoreErrorCode.NeedsReconciliation, ex.Message); }
        }

        private Result<StepId> Stage(SessionAccess access, IStagingContext write, InventorySnapshot snapshot, InventoryAction action,
            InventoryContainer? from, IReadOnlyList<string> items)
        {
            var permitted = operations.ValidateStaging(access, write);
            if (!permitted.IsSuccess) return Result<StepId>.Failure(permitted.Error);
            if (snapshot == null || !write.Scope.Equals(snapshot.Adventure) || items == null || items.Count == 0 || items.Any(string.IsNullOrWhiteSpace))
                return Result<StepId>.Failure(CoreErrorCode.InvalidInput, "The inventory action requires its own adventure transaction and concrete item IDs.");
            string[] fixedItems = items.ToArray();
            Result<Unit> Check()
            {
                var actual = Snapshot(access, snapshot.Adventure, snapshot.Owner);
                if (!actual.IsSuccess) return Result<Unit>.Failure(actual.Error);
                return actual.Value.Revision.Equals(snapshot.Revision) ? Result<Unit>.Success(Unit.Value) :
                    Result<Unit>.Failure(CoreErrorCode.StaleRevision, "The native inventory changed before commit.");
            }
            return operations.StageNativeStep(access, write, "Inventory/" + action, Check, () =>
            {
                var receipt = Execute(access, snapshot, action, from, fixedItems, write.Operation.Value, write.Operation);
                if (!receipt.IsSuccess) throw new InvalidOperationException(receipt.Error.Message);
                if (receipt.Value.Changes.Any(change => change.Status == InventoryChangeStatus.NeedsReconciliation))
                    throw new InvalidOperationException("Read the inventory receipt for the unresolved native item.");
            });
        }

        private static bool Destination(InventoryContainer from, InventoryContainer to)
        {
            switch (from)
            {
                case InventoryContainer.VaultCards: return to == InventoryContainer.Deck || to == InventoryContainer.UnequippedCards;
                case InventoryContainer.VaultRelics: return to == InventoryContainer.EquippedRelics || to == InventoryContainer.UnequippedRelics;
                case InventoryContainer.Deck:
                case InventoryContainer.UnequippedCards: return to == InventoryContainer.VaultCards;
                case InventoryContainer.EquippedRelics:
                case InventoryContainer.UnequippedRelics: return to == InventoryContainer.VaultRelics;
                default: return false;
            }
        }

        private void Finish(InventoryRecord record, InventoryEntry entry, InventoryChangeStatus status,
            string reason, InventoryContainer? to, InventoryBalances after, bool afterObserved = true)
        {
            entry.Result = new InventoryChange(entry.Item, entry.From, to, status, reason, entry.Before!, after, afterObserved,
                to.HasValue ? entry.DestinationId ?? entry.Item : null);
            journal.Save(record);
            Diag.For(log, "inventory.item")?.Write(
                ("operation", record.Operation), ("provider", record.Provider), ("player", record.Player),
                ("instance", entry.Item), ("destinationInstance", entry.Result.DestinationInstanceId), ("from", entry.From),
                ("to", to), ("status", status), ("wallet", after.Wallet),
                ("hp", after.Health + "/" + after.MaxHealth), ("reason", reason));
        }

        private sealed class Api : IInventoryApi, IMapVaultApi, IMapVaultAvailability, ILocalMealBatchApi
        {
            private readonly InventoryService service;
            private readonly SessionAccess access;
            internal Api(InventoryService service, SessionAccess access) { this.service = service; this.access = access; }
            public Result<IDisposable> RegisterLocalMealBatch(Func<ScopeRef,int> portionLimit) =>
                service.RegisterMealBatch(access,portionLimit);
            public string MapVaultDisabledReason(ScopeRef adventure)
            {
                var check=access.CheckRead(adventure);
                if(check.IsSuccess&&adventure.Kind==ScopeKind.Adventure&&service.native is NativeInventoryHost game)
                    game.PrepareMapVault(access,adventure);
                return check.IsSuccess?service.MapRestriction(adventure,false):check.Error.Message;
            }
            public Result<Unit> OpenMapVault(ScopeRef adventure)
            {
                var permit=access.CheckWrite(adventure);
                if(!permit.IsSuccess)return permit;
                if(adventure.Kind!=ScopeKind.Adventure||!adventure.Owner.Equals(OwnerRef.System)||!access.HasLocalPlayer)
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"当前冒险或本机角色不可用。");
                // Opening a native view does not require a full localized inventory or a scene food scan.
                return service.native is NativeInventoryHost game?game.OpenOnMap(adventure,access.LocalPlayer.Id,service.MapRestriction):
                    Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"原生地图保险箱不可用。");
            }
            public Result<InventorySnapshot> GetInventory(ScopeRef adventure, OwnerRef owner) => service.Snapshot(access, adventure, owner);
            public Result<InventoryReceipt> TransferItem(InventorySnapshot snapshot, InventoryContainer from, string instanceId, string intentId) =>
                !Enum.IsDefined(typeof(InventoryContainer), from) || from == InventoryContainer.LocalFood
                    ? Result<InventoryReceipt>.Failure(CoreErrorCode.InvalidInput, "Expected a card or relic container.")
                    : service.Execute(access, snapshot, InventoryAction.Move, from, new[] { instanceId }, intentId);
            public Result<InventoryReceipt> TransferMoney(InventorySnapshot snapshot, VaultMoneyAction action, string intentId) =>
                !Enum.IsDefined(typeof(VaultMoneyAction), action)
                    ? Result<InventoryReceipt>.Failure(CoreErrorCode.InvalidInput, "Unknown vault money action.")
                    : service.Execute(access, snapshot, action == VaultMoneyAction.Deposit ? InventoryAction.DepositMoney : InventoryAction.WithdrawMoney,
                        null, new[] { "wallet" }, intentId);
            public Result<InventoryReceipt> ConsumeFood(InventorySnapshot snapshot, IReadOnlyList<string> instanceIds, string intentId) =>
                service.Execute(access, snapshot, InventoryAction.Eat, InventoryContainer.LocalFood, instanceIds, intentId);
            public Result<StepId> TransferItem(IStagingContext write, InventorySnapshot snapshot, InventoryContainer from, string instanceId) =>
                !Enum.IsDefined(typeof(InventoryContainer), from) || from == InventoryContainer.LocalFood ?
                    Result<StepId>.Failure(CoreErrorCode.InvalidInput, "Expected a card or relic container.") :
                    service.Stage(access, write, snapshot, InventoryAction.Move, from, new[] { instanceId });
            public Result<StepId> TransferMoney(IStagingContext write, InventorySnapshot snapshot, VaultMoneyAction action) =>
                !Enum.IsDefined(typeof(VaultMoneyAction), action) ? Result<StepId>.Failure(CoreErrorCode.InvalidInput, "Unknown vault money action.") :
                    service.Stage(access, write, snapshot, action == VaultMoneyAction.Deposit ? InventoryAction.DepositMoney : InventoryAction.WithdrawMoney, null, new[] { "wallet" });
            public Result<StepId> ConsumeFood(IStagingContext write, InventorySnapshot snapshot, IReadOnlyList<string> instanceIds) =>
                service.Stage(access, write, snapshot, InventoryAction.Eat, InventoryContainer.LocalFood, instanceIds);
            public Result<InventoryReceipt> GetReceipt(ScopeRef adventure, OwnerRef owner, OperationId operation) => service.GetReceipt(access, adventure, owner, operation, false);
            public Result<InventoryReceipt> Reconcile(ScopeRef adventure, OwnerRef owner, OperationId operation) => service.GetReceipt(access, adventure, owner, operation, true);
        }
    }
}
