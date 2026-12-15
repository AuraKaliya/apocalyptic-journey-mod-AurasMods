#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Rewards;

namespace Aura.Core.Rewards
{
    internal sealed class RewardRow
    {
        internal readonly string Id;
        internal string Provider;
        internal RewardEntrySpec Item;
        internal RewardPoolSpec? Pool;
        internal string[]? FrozenPoolCards;
        internal long Version = 1;
        internal RewardEntryState State = RewardEntryState.Pending;
        internal string[] Candidates = Array.Empty<string>();
        internal WeightedRewardCard[] LastApplied = Array.Empty<WeightedRewardCard>();
        internal string? LastDrawFailure;
        internal OperationId? GrantOperation;
        internal string? NativeInstanceId;
        internal int? DisplayedMoney;
        internal int Refreshes;
        internal object? RefreshSource;
        internal bool ToolOffer=>RefreshSource!=null;

        internal RewardRow(string id, string provider, RewardEntrySpec item, RewardPoolSpec? pool = null)
        { Id = id; Provider = provider; Item = item; Pool = pool; Refreshes = pool?.Refreshes ?? 0; }
        internal RewardEntry Snapshot(int? predicted) => new RewardEntry(Id, Provider, Version, Item, State, Candidates, Refreshes,LastDrawFailure,GrantOperation,
            NativeInstanceId,DisplayedMoney,predicted,ToolOffer);
    }

    internal sealed class RowMutation
    {
        internal readonly RewardRow? Before, After;
        internal RowMutation(RewardRow? before, RewardRow? after) { Before = before; After = after; }
    }

    /// <summary>The host owns dice, concrete instances, interactive views and unclaimed settlement balances.</summary>
    internal interface IRewardSurface
    {
        Result<Unit> Verify(RewardEntrySpec item);
        Result<Unit> Replace(IReadOnlyList<RowMutation> changes);
        Result<Unit> CheckClaim(RewardRow row, RewardClaim claim);
        IReadOnlyList<WeightedRewardCard> ReadEligible(RewardRow row);
        void Claim(RewardRow row, RewardClaim claim);
        Result<string[]> Refresh(RewardRow row);
        void Abandon(RewardRow row);
    }
    internal interface IRewardMoneyQuote { int ExpectedGain(int raw); }

    internal sealed class RewardLedger
    {
        internal readonly IRewardSurface Surface;
        internal readonly ScopeRef Scope, Adventure;
        internal readonly ScopeRef? Battle;
        internal readonly RewardOrigin Origin;
        internal readonly string Mode, BattleNote;
        internal readonly OperationId SettlementOperation;
        internal readonly List<RewardRow> Rows = new List<RewardRow>();
        internal long Version = 1;
        internal bool Ready, Closing;
        internal int UntrackedButtons;
        internal RewardRow? InFlight;
        internal RewardLedger(IRewardSurface surface, ScopeRef scope, ScopeRef adventure, ScopeRef? battle,
            RewardOrigin origin, string mode, string note)
        { Surface = surface; Scope = scope; Adventure = adventure; Battle = battle; Origin = origin; Mode = mode; BattleNote = note;
          SettlementOperation=new OperationId(RewardGrantJournal.Key("exit",scope.InstanceId,scope.Owner.Id)); }
        internal string Source => Origin.ToString();
        internal RewardSnapshot Snapshot() => new RewardSnapshot(Scope, Adventure, Battle, Origin, Mode, BattleNote, Version,
            Rows.Select(r => r.Snapshot(r.State==RewardEntryState.Pending && r.Item.Kind==RewardEntryKind.Money ?
                (Surface as IRewardMoneyQuote)?.ExpectedGain(r.Item.Amount) : null)),UntrackedButtons,SettlementOperation);
        internal RewardRow? Find(string id) => Rows.Find(x => x.Id == id);
        internal void Changed(RewardRow row) { row.Version++; Version++; }
        internal Result<Unit> Check(RewardTarget target, out RewardRow? row)
        {
            row = target == null ? null : Find(target.EntryId);
            if (Closing) return RewardRules.Reject(CoreErrorCode.ScopeClosed, "The reward window has closed.");
            if (row == null) return RewardRules.Reject(CoreErrorCode.SourceUnavailable, "Reward entry is unavailable.");
            if (target!.Expected.Value != row.Version)
                return Result<Unit>.Failure(new CoreError(CoreErrorCode.StaleRevision, "Reward entry revision changed.", "entry", row.Version, new[]{row.Id}));
            if (row.State != RewardEntryState.Pending && row.State != RewardEntryState.Choosing || InFlight != null)
                return RewardRules.Reject(CoreErrorCode.Conflict, "Reward is already in progress or settled: " + row.State);
            return RewardRules.Ok();
        }
        internal Result<IReadOnlyList<RowMutation>> Prepare(string provider,IEnumerable<RewardEntryEdit> edits,Func<string,string,RewardPoolSpec?> pool)
        {
            Result<IReadOnlyList<RowMutation>> Rejected(string? row,CoreErrorCode code,string message) =>
                Result<IReadOnlyList<RowMutation>>.Failure(new CoreError(code,message,"entry",Version,new[]{provider,row ?? "<missing>"}));
            var names = new HashSet<string>(StringComparer.Ordinal);
            var changes = new List<RowMutation>();
            foreach (var edit in edits)
            {
                if (edit == null || !names.Add(edit.EntryId))
                    return Rejected(edit?.EntryId,CoreErrorCode.Conflict,"Conflicting edits to one reward entry.");
                var before = Find(edit.EntryId);
                if (before == null || before.State != RewardEntryState.Pending || InFlight != null)
                    return Rejected(edit.EntryId,CoreErrorCode.StaleRevision,"Only a pending generated reward may be edited.");
                RewardRow? after = null;
                if (edit.Replacement != null)
                {
                    var item = edit.Replacement;
                    var valid = RewardRules.Item(item);
                    if (!valid.IsSuccess) return Rejected(edit.EntryId,valid.Error.Code,valid.Error.Message);
                    valid = Surface.Verify(item);
                    if (!valid.IsSuccess) return Rejected(edit.EntryId,valid.Error.Code,valid.Error.Message);
                    var selectedPool = item.PoolId == null ? null : pool(provider,item.PoolId);
                    if (item.PoolId != null && selectedPool == null)
                        return Rejected(edit.EntryId,CoreErrorCode.SourceUnavailable,"Reward pool is unavailable: " + item.PoolId);
                    after = new RewardRow(before.Id, provider, item, selectedPool) { Version = before.Version + 1 };
                }
                changes.Add(new RowMutation(before,after));
            }
            return Result<IReadOnlyList<RowMutation>>.Success(changes);
        }
        internal Result<Unit> Apply(IReadOnlyList<RowMutation> changes)
        {
            if (changes.Count == 0) return RewardRules.Ok();
            var applied = Surface.Replace(changes);
            if (!applied.IsSuccess) return applied;
            foreach (var change in changes)
            {
                var before = change.Before!;
                before.State = RewardEntryState.Withdrawn; before.Version++;
                if (change.After != null) Rows[Rows.IndexOf(before)] = change.After;
            }
            Version++;
            return RewardRules.Ok();
        }
    }

    internal static class RewardRules
    {
        internal static Result<Unit> Ok() => Result<Unit>.Success(Unit.Value);
        internal static Result<Unit> Reject(CoreErrorCode code,string reason) => Result<Unit>.Failure(code,reason);
        internal static bool Id(string? value) => !string.IsNullOrWhiteSpace(value) && value!.Length <= 160 &&
            value.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.');
        private static bool NativeId(string? value) => !string.IsNullOrWhiteSpace(value) && !value!.Any(char.IsControl);
        internal static Result<Unit> Item(RewardEntrySpec? item)
        {
            if (item == null || !Enum.IsDefined(typeof(RewardEntryKind),item.Kind) ||
                (item.Kind == RewardEntryKind.Money ? item.Amount <= 0 : item.Amount != 0) ||
                (item.Kind == RewardEntryKind.Relic ? !NativeId(item.NativeId) : item.NativeId != null) ||
                item.PoolId != null && (item.Kind != RewardEntryKind.CardChoice || !Id(item.PoolId)))
                return Reject(CoreErrorCode.InvalidInput,"Invalid reward kind, amount, native ID or choice pool.");
            return Ok();
        }
        internal static Result<Unit> Weights(IReadOnlyList<WeightedRewardCard> cards, bool canBeEmpty, IEnumerable<string>? allowed = null)
        {
            var eligible = allowed == null ? null : new HashSet<string>(allowed,StringComparer.Ordinal);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            float sum = 0;
            if (cards.Count == 0 && !canBeEmpty) return Reject(CoreErrorCode.InvalidInput,"The draw has no eligible cards.");
            foreach (var c in cards)
            {
                if (c == null || !NativeId(c.NativeId) || !ids.Add(c.NativeId) || float.IsNaN(c.Weight) || float.IsInfinity(c.Weight) ||
                    c.Weight <= 0 || eligible != null && !eligible.Contains(c.NativeId))
                    return Reject(CoreErrorCode.InvalidInput,"Ineligible, duplicate or invalid weight: " + c?.NativeId);
                sum += c.Weight;
            }
            return float.IsInfinity(sum) ? Reject(CoreErrorCode.InvalidInput,"Total draw weight is not finite.") : Ok();
        }
    }
}
