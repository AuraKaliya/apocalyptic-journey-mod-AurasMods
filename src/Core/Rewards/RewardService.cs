#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;

namespace Aura.Core.Rewards
{
    internal sealed partial class RewardService
    {
        private readonly ScopeCatalog scopes;
        private readonly RegistrationRegistry registrations;
        private readonly OperationCoordinator operations;
        private readonly SessionAccess host;
        private readonly IOperationApi commands;
        private readonly RewardGrantJournal? grants;
        internal Func<IRewardAccount?>? CurrentAccount;
        internal readonly Action<string> Log;
        private readonly Dictionary<ScopeRef,RewardLedger> rewards = new Dictionary<ScopeRef,RewardLedger>();
        private readonly Dictionary<OperationId,RewardDraw> draws = new Dictionary<OperationId,RewardDraw>();
        private NativeRewardHooks? native;
        private bool closed;
        internal RewardService(ScopeCatalog scopes, RegistrationRegistry registrations, OperationCoordinator operations,
            SessionAccess host, Action<string> log,string? dataRoot = null)
        {
            this.scopes = scopes; this.registrations = registrations; this.operations = operations; this.host = host;
            Log = log; commands = operations.Bind(host);
            if (dataRoot != null) grants = new RewardGrantJournal(dataRoot);
        }
        internal IRewardApi Bind(SessionAccess access) => new Bound(this,access,registrations.Bind(access));
        internal void AttachNative()
        {
            if (closed) return;
            CurrentAccount = NativeRewardAccount.Current;
            (native ??= new NativeRewardHooks(this,scopes)).Attach();
        }
        internal event Action<string,string,string,string,string>? JourneyOrder;
        internal event Action<RewardGrantReceipt>? JourneyNotice;
        internal Func<string,string,string,IDisposable?>? JourneyWindow;
        internal RewardGrantRecord? JournalGrant;
        internal RewardGrantReceipt? JournalResult(OperationId id)
        {
            var account=CurrentAccount?.Invoke();if(account==null||grants==null)return null;
            var view=grants.Read(account,id);return view.IsSuccess?view.Value:null;
        }
        internal RewardGrantRecord? BeginGrant(RewardLedger reward,string entry,string provider,string module,OperationId operation,RewardGrantPlan? plan)
        {
            if (plan==null || grants==null) return null;
            if (!(reward.Surface is IRewardGrantSource source)) throw new InvalidOperationException("Native reward account is unavailable.");
            var record=grants.Begin(source.Account,reward,entry,provider,module,operation,plan);
            Diag.For(Log, "reward.grant-prepared")?.Write(
                ("scope", reward.Scope.InstanceId), ("operation", operation), ("save", record.Save),
                ("receiver", record.Player), ("entry", entry), ("kind", record.Kind),
                ("instance", record.Instance), ("walletBefore", record.Before), ("expectedWallet", record.Expected));
            JourneyOrder?.Invoke("Reward",record.Operation,record.Player,record.Kind.ToString(),record.NativeId??record.Entry);
            return record;
        }
        internal void CompleteGrant(RewardLedger reward,RewardGrantRecord? record)
        {
            if (record==null) return;
            grants!.Complete(((IRewardGrantSource)reward.Surface).Account,record);
            if(JourneyNotice!=null&&JournalResult(new OperationId(record.Operation)) is RewardGrantReceipt fact)JourneyNotice(fact);
            Diag.For(Log, "reward.grant-observed")?.Write(
                ("scope", reward.Scope.InstanceId), ("operation", record.Operation), ("entry", record.Entry),
                ("receiver", record.Player));
        }
        internal void CloseScope(ScopeRef scope)
        {
            if (rewards.TryGetValue(scope,out var reward)) { reward.Closing = true; rewards.Remove(scope); }
            native?.Forget(scope);
        }
        internal void Close()
        {
            if (closed) return;
            closed = true; native?.Detach();
            foreach (var reward in rewards.Keys.ToArray()) scopes.Close(reward);
            rewards.Clear(); draws.Clear();
        }
        internal RewardLedger Open(IRewardSurface surface, ScopeRef adventure, ScopeRef? battle, string identity,
            RewardOrigin origin, string mode, string note)
        {
            var scope = scopes.Open(ScopeKind.Interaction,adventure,host.LocalPlayer,"Reward/" + identity,"BattleRewards." + origin);
            if (rewards.TryGetValue(scope,out var existing)) return existing;
            var reward = new RewardLedger(surface,scope,adventure,battle,origin,mode,note);
            rewards.Add(scope,reward);
            Diag.For(Log, "reward.open")?.Write(
                ("scope", scope.InstanceId), ("adventure", adventure.InstanceId), ("battle", battle?.InstanceId),
                ("receiver", scope.Owner.Id), ("source", origin), ("mode", mode));
            return reward;
        }
        internal void End(RewardLedger reward)
        {
            reward.Closing = true;
            scopes.Close(reward.Scope);
            CloseScope(reward.Scope);
        }
        internal void NativeRow(RewardLedger ledger, RewardRow row)
        {
            if (ledger.Closing || ledger.Find(row.Id) != null) return;
            ledger.Rows.Add(row); ledger.Version++;
        }
        private Result<RewardLedger> Query(SessionAccess access, ScopeRef scope)
        {
            var allow = access.CheckRead(scope);
            if (!allow.IsSuccess) return Result<RewardLedger>.Failure(allow.Error);
            var matches = rewards.Values.Where(r => !r.Closing && scopes.Contains(scope,r.Scope) && access.CanRead(r.Scope.Owner)).ToArray();
            if (matches.Length == 1) return Result<RewardLedger>.Success(matches[0]);
            return Result<RewardLedger>.Failure(matches.Length == 0 ? CoreErrorCode.SourceUnavailable : CoreErrorCode.Conflict,
                matches.Length == 0 ? "No active reward in this scope." : "Select a concrete reward interaction.");
        }
        private RewardPoolSpec? Pool(RegistrationFrame frame, string provider, string id)
        {
            var definitions = frame.ResolveList(BattleRewardPoints.Pools);
            return definitions.IsSuccess ? definitions.Value.FirstOrDefault(p => p.Provider == provider && p.Pool.LocalId == id)?.Pool : null;
        }
        internal void EntriesReady(RewardLedger reward)
        {
            if (reward.Ready || reward.Closing || reward.Rows.Count == 0) return;
            reward.Ready = true;
            if (reward.Origin == RewardOrigin.Unattributed)
            {
                Diag.For(Log, "reward.observed")?.Write(
                    ("scope", reward.Scope.InstanceId), ("source", "Unattributed"), ("rows", reward.Rows.Count),
                    ("untracked", reward.UntrackedButtons));
                return;
            }
            var start = Start(reward,"ready","BattleRewards.EntriesReady");
            if (!start.IsSuccess || !start.Value.IsNew) return;
            var tx = start.Value.Transaction!;
            var frame = registrations.Capture(reward.Scope,tx.Operation,new Revision(reward.Version),reward.Source);
            var baseline = reward.Snapshot();
            var rejected = new HashSet<string>(StringComparer.Ordinal);
            void Reject(string provider,CoreError error,IEnumerable<string>? entries = null)
            {
                rejected.Add(provider);
                Diag.For(Log, "reward.edit-rejected")?.Write(
                    ("scope", reward.Scope.InstanceId), ("provider", provider), ("entries", string.Join(",",entries ?? error.RelatedIds)),
                    ("code", error.Code), ("reason", error.Message));
            }
            var sets = frame.Transform(BattleRewardPoints.EditEntries,() => baseline,(p,e) => Reject(p.Value,e));
            if (sets.IsSuccess)
            {
                var plans = new List<(string Provider,IReadOnlyList<RowMutation> Rows)>();
                foreach (var provider in sets.Value.Where(c => c != null && ReferenceEquals(c.Authority,frame) && c.Edits.Count != 0)
                    .GroupBy(c => c.Provider!,StringComparer.Ordinal))
                {
                    if (rejected.Contains(provider.Key)) continue;
                    var proposed = provider.SelectMany(c => c.Edits).ToArray();
                    try
                    {
                        var plan = reward.Prepare(provider.Key,proposed,(p,id) => Pool(frame,p,id));
                        if (plan.IsSuccess) plans.Add((provider.Key,plan.Value));
                        else Reject(provider.Key,plan.Error);
                    }
                    catch (Exception ex) { Reject(provider.Key,new CoreError(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message),proposed.Select(e=>e.EntryId)); }
                }
                var touched = plans.SelectMany(p => p.Rows.Select(r => (Provider:p.Provider,Entry:r.Before!.Id)));
                foreach (var conflict in touched.GroupBy(x => x.Entry,StringComparer.Ordinal).Where(g => g.Count() > 1))
                {
                    foreach (var item in conflict) rejected.Add(item.Provider);
                    Diag.For(Log, "reward.edit-conflict")?.Write(
                        ("scope", reward.Scope.InstanceId), ("entry", conflict.Key), ("providers", string.Join(",",conflict.Select(x => x.Provider))));
                }
                var accepted = plans.Where(p => !rejected.Contains(p.Provider)).ToArray();
                if (accepted.Length > 0)
                {
                    var staged = operations.StageNativeStep(host,tx,"reward/table/" + reward.Scope.InstanceId,() =>
                        reward.Version == baseline.Revision.Value && !reward.Closing ? RewardRules.Ok() :
                            RewardRules.Reject(CoreErrorCode.StaleRevision,"The generated table changed before editing."),
                        () =>
                        {
                            foreach (var plan in accepted)
                            {
                                var edited = reward.Apply(plan.Rows);
                                if (!edited.IsSuccess) Reject(plan.Provider,edited.Error,plan.Rows.Select(r=>r.Before!.Id));
                            }
                        });
                    if (!staged.IsSuccess) Failure(reward,"edit",staged.Error);
                }
            }
            else Failure(reward,"transform",sets.Error);
            var receipt = commands.Commit(tx);
            if (!receipt.IsSuccess || receipt.Value.Status != OperationStatus.Committed) return;
            var snapshot = reward.Snapshot();
            Diag.For(Log, "reward.entries-ready")?.Write(
                ("scope", reward.Scope.InstanceId), ("operation", tx.Operation), ("origin", reward.Origin),
                ("revision", reward.Version), ("rows", snapshot.Entries.Count));
            readyDispatch.Add(frame.Operation,reward);
            try
            {
                var steps = frame.Append(BattleRewardPoints.EntriesReady,() => snapshot,receipt.Value,operations.RunChild);
                if (!steps.IsSuccess) Failure(reward,"append",steps.Error);
            }
            finally { readyDispatch.Remove(frame.Operation); }
        }
        private static IReadOnlyList<WeightedRewardCard> Restricted(RewardRow row,IReadOnlyList<WeightedRewardCard> native)
        {
            var allowed = new HashSet<string>(native.Select(x => x.NativeId),StringComparer.Ordinal);
            return row.Pool != null && row.Pool.Cards.Count != 0
                ? row.Pool.Cards.Where(x => allowed.Contains(x.NativeId)).ToArray() : native;
        }
        internal IReadOnlyList<WeightedRewardCard> DrawWeights(RewardLedger reward, RewardRow row,IReadOnlyList<WeightedRewardCard> native, bool refresh)
        {
            var original = Restricted(row,native);
            if (reward.Origin == RewardOrigin.Unattributed) return original;
            var operation = new OperationId("draw/" + reward.Scope.InstanceId + "/" + row.Id + "/" + row.Version + "/" + refresh);
            var frame = registrations.Capture(reward.Scope,operation,new Revision(row.Version),reward.Source);
            var snapshot = new RewardDraw(reward.Snapshot(),row.Id,original,row.LastApplied);
            var previous = RewardRules.Weights(row.LastApplied,false,original.Select(x => x.NativeId)).IsSuccess ? row.LastApplied : original;
            draws.Add(operation,snapshot);
            try
            {
                var proposals = frame.Transform(BattleRewardPoints.BeforeCardDraw,() => snapshot);
                if (!proposals.IsSuccess) { Failure(reward,"weights",proposals.Error); return row.LastApplied = previous.ToArray(); }
                var changes = proposals.Value.Where(x => x != null && ReferenceEquals(x.Authority,frame)).ToArray();
                if (changes.Length == 0) return row.LastApplied = original.ToArray();
                var first = changes[0].Cards.Select(c => (c.NativeId,c.Weight)).ToArray();
                if (changes.Skip(1).Any(x => !x.Cards.Select(c => (c.NativeId,c.Weight)).SequenceEqual(first)))
                {
                    Failure(reward,"weights",new CoreError(CoreErrorCode.Conflict,"Competing replacements of the draw table. Preserved the previous eligible table."));
                    return row.LastApplied = previous.ToArray();
                }
                return row.LastApplied = changes[0].Cards.ToArray();
            }
            finally { draws.Remove(operation); }
        }
        internal bool NativeClick(RewardLedger reward, RewardClaim claim)
        {
            var check = reward.Check(claim,out var row);
            if (!check.IsSuccess || !reward.Surface.CheckClaim(row!,claim).IsSuccess) return false;
            var start = Start(reward,"claim/" + claim.EntryId + "/" + claim.Expected.Value + "/" + claim.Slot,"BattleRewards.Claim");
            if (!start.IsSuccess || !start.Value.IsNew) return false;
            var tx = start.Value.Transaction!;
            var step = StageClaim(host,tx,claim);
            if (!step.IsSuccess) { commands.Cancel(tx,CancelReason.PrerequisiteLost); Failure(reward,"claim",step.Error); return false; }
            var result = commands.Commit(tx);
            if (!result.IsSuccess || result.Value.Status != OperationStatus.Committed)
            { Diag.For(Log, "reward.claim-rejected")?.Write(
                ("scope", reward.Scope.InstanceId), ("reason", (result.IsSuccess ? result.Value.Reason : result.Error.Message))); return false; }
            return true;
        }
        internal void NativeRefresh(RewardLedger reward,RewardRow row)
        {
            var start = Start(reward,"refresh/" + row.Id + "/" + row.Version,"BattleRewards.Refresh");
            if (!start.IsSuccess || !start.Value.IsNew) return;
            var tx = start.Value.Transaction!;
            var step = StageChoice(host,tx,new ChoiceRefresh(row.Id,new Revision(row.Version)),true);
            if (!step.IsSuccess) { commands.Cancel(tx,CancelReason.PrerequisiteLost); Failure(reward,"refresh",step.Error); return; }
            var result = commands.Commit(tx);
            if (!result.IsSuccess) Failure(reward,"refresh",result.Error);
        }
        internal Action? ChoiceChanged;
        internal void ChoiceBound(RewardLedger reward, RewardRow row, string[] ids)
        {
            if (reward.Closing || !ReferenceEquals(reward.Find(row.Id),row) || row.State != RewardEntryState.Choosing) return;
            row.Candidates = (string[])ids.Clone(); row.LastDrawFailure = null; reward.Changed(row); ChoiceChanged?.Invoke();
            Diag.For(Log, "reward.candidates")?.Write(
                ("scope", reward.Scope.InstanceId), ("entry", row.Id), ("revision", row.Version),
                ("remaining", row.Refreshes), ("ids", string.Join(",",ids)));
        }
        internal void ObserveNativeSelect(RewardLedger reward,RewardRow row,string id)
        {
            if (reward.InFlight != null || row.State != RewardEntryState.Choosing || reward.Closing) return;
            row.State = RewardEntryState.Claimed; reward.Changed(row); ChoiceChanged?.Invoke();
            PublishClaim(reward,row,id);
        }
        internal void ChoiceClosed(RewardLedger reward,RewardRow row)
        {
            if (row.State != RewardEntryState.Choosing || reward.Closing) return;
            row.State = RewardEntryState.Abandoned; reward.Changed(row); ChoiceChanged?.Invoke();
            Diag.For(Log, "reward.abandoned")?.Write(("scope", reward.Scope.InstanceId), ("entry", row.Id), ("revision", row.Version));
        }
        private void PublishClaim(RewardLedger reward,RewardRow row,string? nativeId)
        {
            var start = Start(reward,"claimed/" + row.Id + "/" + row.Version,"BattleRewards.Claimed");
            if (!start.IsSuccess || !start.Value.IsNew) return;
            var frame = registrations.Capture(reward.Scope,start.Value.Operation,new Revision(reward.Version),reward.Source);
            var result = commands.Commit(start.Value.Transaction!);
            if (!result.IsSuccess || result.Value.Status != OperationStatus.Committed) return;
            var fact = new RewardClaimed(reward.Snapshot(),row.Id,nativeId);
            Diag.For(Log, "reward.claimed")?.Write(
                ("scope", reward.Scope.InstanceId), ("entry", row.Id), ("provider", row.Provider),
                ("native", nativeId), ("operation", result.Value.Operation));
            var steps = frame.Append(BattleRewardPoints.Claimed,() => fact,result.Value,operations.RunChild);
            if (!steps.IsSuccess) Failure(reward,"after-claim",steps.Error);
        }
        private Result<OperationStart> Start(RewardLedger reward,string id,string kind) =>
            commands.BeginOperation(new OperationRequest(reward.Scope,id,reward.Scope.Owner,kind));
        private void Failure(RewardLedger reward,string kind,CoreError error) =>
            Diag.For(Log, "reward." + kind + "-rejected")?.Write(("scope", reward.Scope.InstanceId), ("code", error.Code), ("reason", error.Message));
    }
}
