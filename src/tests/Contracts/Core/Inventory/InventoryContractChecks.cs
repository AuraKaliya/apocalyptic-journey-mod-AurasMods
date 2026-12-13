using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Inventory;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Inventory;
using Aura.Core.State.Transactions;

namespace Aura.Stage05.Tests
{
    internal static class InventoryContractChecks
    {
        private const string Card = "card-a", Other = "card-b", FoodA = "food-a", FoodB = "food-b";
        private sealed class Host : IInventoryHost
        {
            internal readonly Dictionary<string, InventoryContainer> Items = new Dictionary<string, InventoryContainer>
            {
                [Card] = InventoryContainer.UnequippedCards, [Other] = InventoryContainer.UnequippedCards,
                [FoodA] = InventoryContainer.LocalFood, [FoodB] = InventoryContainer.LocalFood
            };
            internal bool Vault = true, Refuse;
            internal bool Unavailable;
            internal int MealCount, Moves, Health = 12, Maximum = 50, Wallet = 230, VaultMoney = 100, Quota = 5;
            internal Action? AfterMove;
            internal bool AssignNewId;
            internal string Player = "player";
            public Result<InventoryReading> Read()
            {
                if (Unavailable) return Result<InventoryReading>.Failure(CoreErrorCode.SourceUnavailable, "Native view temporarily unavailable");
                var items = Items.Select(p => new InventoryItem(p.Key, p.Key.StartsWith("food") ? "Soup" : "SameCard",
                    p.Key, p.Value, p.Value == InventoryContainer.VaultCards));
                return Result<InventoryReading>.Success(new InventoryReading("save-0001", Player, items,
                    new InventoryBalances(Wallet, VaultMoney, Health, Maximum, false, 0,0,false,false,Quota,5),
                    Vault ? 17 : 0, "chapter-2"));
            }
            public Result<Unit> Apply(InventoryAction action, InventoryContainer? from, string item, Action<string> identityChanged)
            {
                if (Refuse) return Result<Unit>.Success(Unit.Value);
                switch (action)
                {
                    case InventoryAction.Eat:
                        Items.Remove(item); MealCount++; Health += MealCount; Maximum += 2;
                        break;
                    case InventoryAction.Move:
                        var target = from == InventoryContainer.VaultCards ? InventoryContainer.Deck : InventoryContainer.VaultCards;
                        Items.Remove(item);
                        string next = AssignNewId ? "new-" + item : item;
                        Items[next] = target;
                        identityChanged(next);
                        Moves++; AfterMove?.Invoke(); break;
                    case InventoryAction.DepositMoney:
                        Wallet -= 23; VaultMoney += 23; Quota--; break;
                    default: throw new NotSupportedException();
                }
                return Result<Unit>.Success(Unit.Value);
            }
        }
        private sealed class Fixture
        {
            internal readonly Host Host;
            internal readonly IInventoryApi Api;
            internal readonly SessionAccess Module;
            internal readonly IOperationApi Operations;
            internal readonly ScopeRef Adventure;
            internal Fixture(string path, Host host)
            {
                Host = host;
                var scopes = new ScopeCatalog("test", 1, Console.WriteLine) { LocalPlayer = new OwnerRef(OwnerKind.Player, "player") };
                Module = new SessionAccess(scopes, "Atlas", "Items", Console.WriteLine);
                Adventure = scopes.Open(ScopeKind.Adventure, scopes.Root, OwnerRef.System, "adventure");
                var operations = new OperationCoordinator(path, Console.WriteLine);
                Operations = operations.Bind(Module);
                Api = new InventoryService(path, operations, Console.WriteLine, host).Bind(Module);
            }
            internal InventorySnapshot View() => Take(Api.GetInventory(Adventure, Module.LocalPlayer));
        }

        internal static void Run(string root)
        {
            MapMealChecks.Run();
            var reserve=MapVaultItemRoute.Resolve(false,0,1,1,0,1,false);
            Require(reserve.Error==""&&!reserve.Equipped&&reserve.Original,"Returning an original in reserve must debit reserve and release the original flag.");
            var deck=MapVaultItemRoute.Resolve(false,1,0,1,0,1,false);
            Require(deck.Error==""&&deck.Equipped&&deck.Original,"Reopening the vault lost a deck withdrawal.");
            Require(MapVaultItemRoute.Resolve(true,0,0,1,0,0,true).Error.Length>0&&
                MapVaultItemRoute.Resolve(true,0,0,0,1,0,true).Error.Length>0,"Full deck and reserve allowed a quota write.");
            Require(MapVaultItemRoute.Resolve(true,0,0,1,0,0,false).Error==""&&
                MapVaultItemRoute.Resolve(true,0,1,1,0,1,false).Error.Length>0&&
                MapVaultItemRoute.Resolve(false,1,1,1,0,1,false).Error.Length>0,"An ambiguous or stale card row was transferable.");
            Require(MapVaultItemRoute.Resolve(true,0,0,1,0,1,false).Error.Length>0&&
                MapVaultItemRoute.Resolve(false,1,0,1,0,2,false).Error.Length>0,"A stale discard or duplicate outgoing row could delete a returned original.");
            var deposited=MapVaultItemRoute.Resolve(true,0,0,0,1,0,false);
            Require(deposited.Error==""&&!deposited.Original,"A pending deposit consumed the native withdrawal flag.");
            var f = new Fixture(root, new Host());
            var snapshot = f.View();
            Require(snapshot.Items.Count(i => i.DefinitionId == "SameCard") == 2 && snapshot.Balances.Wallet == 230, "native identities");
            var deposit = Take(f.Api.TransferItem(snapshot, InventoryContainer.UnequippedCards, Card, "deposit"));
            var row = deposit.Changes.Single();
            Require(row.Status == InventoryChangeStatus.Applied && row.InstanceId == Card && row.To == InventoryContainer.VaultCards &&
                f.Host.Items[Other] == InventoryContainer.UnequippedCards, "moved exact instance");
            var duplicate = Take(f.Api.TransferItem(snapshot, InventoryContainer.UnequippedCards, Card, "deposit"));
            Require(duplicate.Operation.Equals(deposit.Operation) && duplicate.Changes[0].Before.Wallet == 230 && f.Host.Moves == 1, "original durable receipt");
            Require(f.Api.TransferItem(snapshot, InventoryContainer.UnequippedCards, Other, "deposit").Error.Code == CoreErrorCode.Conflict, "intent payload collision");
            Require(f.Api.TransferItem(snapshot, InventoryContainer.UnequippedCards, Other, "second").Error.Code == CoreErrorCode.StaleRevision, "external/stale edit");
            f.Host.Vault = false;
            Require(f.View().Items.Single(i => i.InstanceId == Card).PendingVaultDeposit, "closing UI must preserve staging");
            Require(Take(f.Api.TransferItem(f.View(), InventoryContainer.VaultCards, Card, "closed")).Changes[0].Status == InventoryChangeStatus.Rejected, "closed vault");
            f.Host.Vault = true;
            var withdraw = Take(f.Api.TransferItem(f.View(), InventoryContainer.VaultCards, Card, "withdraw"));
            Require(withdraw.Changes[0].To == InventoryContainer.Deck && f.Host.Moves == 2, "native-selected receiver");
            f.Host.Refuse = true;
            Require(Take(f.Api.TransferItem(f.View(), InventoryContainer.Deck, Card, "lower-limit")).Changes[0].Status == InventoryChangeStatus.Rejected, "native capacity refusal");
            f.Host.Refuse = false;
            var balance = Take(f.Api.TransferMoney(f.View(), VaultMoneyAction.Deposit, "money")).Changes.Single();
            Require(balance.Status == InventoryChangeStatus.Applied && balance.Before.Wallet - balance.After.Wallet == 23 &&
                balance.After.VaultMoney == 123 && balance.After.MoneyDepositsLeft == 4, "observed vault and wallet");
            var uncertain = f.View(); int moves = f.Host.Moves;
            f.Host.AssignNewId = true;
            f.Host.AfterMove = () => f.Host.Unavailable = true;
            var pending = Take(f.Api.TransferItem(uncertain, InventoryContainer.UnequippedCards, Other, "lost-observation"));
            Require(pending.Changes[0].Status == InventoryChangeStatus.NeedsReconciliation && !pending.Changes[0].AfterObserved,
                "unknown postcondition cannot be reported as an observed native balance");
            f.Host.Unavailable = false; f.Host.AfterMove = null; f.Host.AssignNewId = false;
            var settled = Take(f.Api.Reconcile(f.Adventure, f.Module.LocalPlayer, pending.Operation));
            Require(settled.Changes[0].Status == InventoryChangeStatus.Applied && settled.Changes[0].AfterObserved &&
                f.Host.Moves == moves + 1 && settled.Changes[0].InstanceId == Other && settled.Changes[0].DestinationInstanceId == "new-" + Other &&
                Take(f.Api.GetReceipt(f.Adventure, f.Module.LocalPlayer, pending.Operation)).Changes[0].To == InventoryContainer.VaultCards,
                "original operation must adopt the observed same-instance destination without calling native code again");
            var stagedMenu = f.View();
            var write = Take(f.Operations.BeginOperation(new OperationRequest(f.Adventure,"staged-wallet",f.Module.LocalPlayer,"Test.Vault"))).Transaction!;
            Take(f.Api.TransferMoney(write, stagedMenu, VaultMoneyAction.Deposit));
            Require(f.Api.TransferItem(write, stagedMenu, InventoryContainer.Deck, Card).Error.Code == CoreErrorCode.UnsupportedBoundary, "two native boundaries in one commit");
            Require(f.Host.Quota == 4 && Take(f.Operations.Commit(write)).Status == OperationStatus.Committed && f.Host.Quota == 3,
                "staging must not spend and a commit applies once");
            Require(Take(f.Api.GetReceipt(f.Adventure, f.Module.LocalPlayer, write.Operation)).Changes[0].After.MoneyDepositsLeft == 3,
                "public receipt must correlate with the transaction ID");

            var menu = f.View();
            var batch = Take(f.Api.ConsumeFood(menu, new[] { FoodA, FoodA, "expired", FoodB }, "lunch"));
            Require(batch.Beneficiary.Equals(f.Module.LocalPlayer) && batch.Changes.Select(s => s.Status).SequenceEqual(new[] {
                InventoryChangeStatus.Applied, InventoryChangeStatus.Rejected, InventoryChangeStatus.Rejected, InventoryChangeStatus.Applied }),
                "separate same-template meals and repeated/missing instances");
            Require(batch.Changes[0].After.Health == 13 && batch.Changes[3].Before.Health == 13 &&
                batch.Changes[3].After.Health == 15 && batch.Changes[3].After.MaxHealth == 54, "actual per-portion vitals");
            Take(f.Api.ConsumeFood(menu, new[] { FoodA, FoodA, "expired", FoodB }, "lunch"));
            Require(f.Host.MealCount == 2, "replaying batch must not feed the role again");
            Require(f.Api.GetInventory(f.Adventure, new OwnerRef(OwnerKind.Player,"remote")).Error.Code == CoreErrorCode.NotAuthorized, "foreign player");
            f.Host.Player = "different";
            Require(f.Api.GetInventory(f.Adventure, f.Module.LocalPlayer).Error.Code == CoreErrorCode.NotAuthorized, "changed native beneficiary");
            f.Module.Close();
            Require(f.Api.GetInventory(f.Adventure, f.Module.LocalPlayer).Error.Code == CoreErrorCode.ScopeClosed, "module unloaded");
        }

        internal static void Interrupt(string root)
        {
            var f = new Fixture(root, new Host());
            f.Host.AssignNewId = true;
            f.Host.AfterMove = () => { File.WriteAllText(Path.Combine(root,"native-card"), "new-" + Card); Environment.Exit(86); };
            f.Api.TransferItem(f.View(), InventoryContainer.UnequippedCards, Card, "recover");
            throw new Exception("Did not interrupt immediately after the physical native write.");
        }
        internal static void Reopen(string root)
        {
            Require(File.ReadAllText(Path.Combine(root,"native-card")) == "new-" + Card, "native write missing");
            var f = new Fixture(root, new Host());
            f.Host.Items.Remove(Card);
            f.Host.Items["new-" + Card] = InventoryContainer.VaultCards;
            var receipt = Take(f.Api.TransferItem(f.View(), InventoryContainer.UnequippedCards, Card, "recover"));
            Require(receipt.Changes[0].Status == InventoryChangeStatus.Applied && receipt.Changes[0].To == InventoryContainer.VaultCards &&
                receipt.Changes[0].DestinationInstanceId == "new-" + Card &&
                f.Host.Moves == 0, "recovery must observe actual destination and avoid reapplying");
        }
        private static T Take<T>(Result<T> result) => result.IsSuccess ? result.Value : throw new Exception(result.Error.Message);
        private static void Require(bool value, string reason) { if (!value) throw new Exception(reason); }
    }
}
