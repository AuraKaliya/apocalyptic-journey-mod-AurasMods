#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Rewards
{
    public enum RewardOrigin { Victory, Event, Unattributed }
    public enum RewardEntryKind { Money, Relic, CardChoice, Blessing }
    public enum RewardEntryState { Pending, Choosing, Opened, Claimed, Withdrawn, Abandoned, NeedsReconciliation }

    public sealed class RewardQuery
    {
        /// <summary>A reward interaction, or its adventure/runtime when there is just one visible reward.</summary>
        public ScopeRef Scope { get; }
        public RewardQuery(ScopeRef scope) => Scope = scope;
    }

    public sealed class RewardEntrySpec
    {
        public RewardEntryKind Kind { get; }
        public int Amount { get; }
        public string? NativeId { get; }
        public string? PoolId { get; }
        public string? Label { get; }
        public RewardEntrySpec(RewardEntryKind kind, int amount = 0, string? nativeId = null, string? poolId = null, string? label = null)
        { Kind = kind; Amount = amount; NativeId = nativeId; PoolId = poolId; Label = label; }
    }

    public sealed class RewardEntry
    {
        public string Id { get; }
        public string Provider { get; }
        public Revision Revision { get; }
        public RewardEntrySpec Item { get; }
        public RewardEntryState State { get; }
        public string? NativeInstanceId { get; }
        /// <summary>The value rendered by this native money row (including display-only modifiers).</summary>
        public int? DisplayedMoney { get; }
        /// <summary>Current native wallet increase if this raw amount is claimed, including multiplier and clamping.</summary>
        public int? ExpectedWalletIncrease { get; }
        public IReadOnlyList<string> Candidates { get; }
        public int RefreshesLeft { get; }
        public bool ToolOffer { get; }
        /// <summary>The reason a counted draw failed. A successful draw clears it.</summary>
        public string? LastDrawFailure { get; }
        public OperationId? GrantOperation { get; }
        internal RewardEntry(string id, string provider, long revision, RewardEntrySpec item, RewardEntryState state,
            IEnumerable<string> candidates, int refreshes,string? lastDrawFailure,OperationId? grantOperation,
            string? nativeInstanceId,int? displayedMoney,int? expectedWalletIncrease,bool toolOffer=false)
        { Id = id; Provider = provider; Revision = new Revision(revision); Item = item; State = state;
          Candidates = Array.AsReadOnly(candidates.ToArray()); RefreshesLeft = refreshes; ToolOffer=toolOffer; LastDrawFailure = lastDrawFailure; GrantOperation=grantOperation;
          NativeInstanceId=nativeInstanceId; DisplayedMoney=displayedMoney; ExpectedWalletIncrease=expectedWalletIncrease; }
    }

    public sealed class RewardSnapshot
    {
        public ScopeRef Scope { get; }
        public ScopeRef Adventure { get; }
        public ScopeRef? Battle { get; }
        public OwnerRef Receiver => Scope.Owner;
        public RewardOrigin Origin { get; }
        public string Mode { get; }
        public string BattleNote { get; }
        public Revision Revision { get; }
        public IReadOnlyList<RewardEntry> Entries { get; }
        /// <summary>The native final conversion has its own durable operation, queryable after the interaction closes.</summary>
        public OperationId SettlementOperation { get; }
        /// <summary>Direct active native buttons for which Core could not establish an award identity.</summary>
        public int UntrackedButtons { get; }
        internal RewardSnapshot(ScopeRef scope, ScopeRef adventure, ScopeRef? battle, RewardOrigin origin,
            string mode, string note, long revision, IEnumerable<RewardEntry> entries,int untrackedButtons,OperationId settlementOperation)
        { Scope = scope; Adventure = adventure; Battle = battle; Origin = origin; Mode = mode; BattleNote = note;
          Revision = new Revision(revision); Entries = Array.AsReadOnly(entries.ToArray()); UntrackedButtons = untrackedButtons; SettlementOperation=settlementOperation; }
    }

    public sealed class RewardEntryEdit
    {
        public string EntryId { get; }
        /// <summary>Null withdraws the precise pending row and its outstanding settlement responsibility.</summary>
        public RewardEntrySpec? Replacement { get; }
        public RewardEntryEdit(string entryId, RewardEntrySpec? replacement = null)
        { EntryId = entryId; Replacement = replacement; }
    }

    public sealed class RewardEntryChanges
    {
        public IReadOnlyList<RewardEntryEdit> Edits { get; }
        internal object? Authority { get; }
        internal string? Provider { get; }
        public RewardEntryChanges(params RewardEntryEdit[] edits) : this(edits, null, null) { }
        internal RewardEntryChanges(IEnumerable<RewardEntryEdit> edits, object? authority, string? provider)
        { Edits = Array.AsReadOnly(edits.ToArray()); Authority = authority; Provider = provider; }
    }

    public sealed class WeightedRewardCard
    {
        public string NativeId { get; }
        public float Weight { get; }
        public WeightedRewardCard(string nativeId, float weight) { NativeId = nativeId; Weight = weight; }
    }

    public sealed class RewardPoolSpec
    {
        public string LocalId { get; }
        /// <summary>Empty uses the live native pool. A published choice with explicit cards freezes its eligible IDs for this receiver.
        /// Core checks that the original card definitions can still be instantiated before drawing or refreshing.</summary>
        public IReadOnlyList<WeightedRewardCard> Cards { get; }
        public int Refreshes { get; }
        public RewardPoolSpec(string localId, IEnumerable<WeightedRewardCard>? cards = null, int refreshes = 0)
        { LocalId = localId; Cards = Array.AsReadOnly((cards ?? Array.Empty<WeightedRewardCard>()).ToArray()); Refreshes = refreshes; }
    }

    internal sealed class RewardPoolRegistration
    {
        public string Provider { get; }
        public RewardPoolSpec Pool { get; }
        public RewardPoolRegistration(string provider, RewardPoolSpec pool) { Provider = provider; Pool = pool; }
    }

    public sealed class RewardDraw
    {
        public RewardSnapshot Reward { get; }
        public string EntryId { get; }
        public IReadOnlyList<WeightedRewardCard> Eligible { get; }
        /// <summary>The last table actually accepted for this entry, empty before its first draw.</summary>
        public IReadOnlyList<WeightedRewardCard> LastApplied { get; }
        internal RewardDraw(RewardSnapshot reward, string entry, IEnumerable<WeightedRewardCard> eligible,IEnumerable<WeightedRewardCard> previous)
        { Reward = reward; EntryId = entry; Eligible = Array.AsReadOnly(eligible.ToArray()); LastApplied = Array.AsReadOnly(previous.ToArray()); }
    }

    public sealed class RewardWeights
    {
        /// <summary>One complete replacement for this draw's temporary, already eligible table. Empty means no change.</summary>
        public IReadOnlyList<WeightedRewardCard> Cards { get; }
        internal object? Authority { get; }
        public RewardWeights(IEnumerable<WeightedRewardCard> cards) : this(cards, null) { }
        internal RewardWeights(IEnumerable<WeightedRewardCard> cards, object? authority)
        { Cards = Array.AsReadOnly(cards.ToArray()); Authority = authority; }
    }

    public class RewardTarget
    {
        public string EntryId { get; }
        public Revision Expected { get; }
        public RewardTarget(string entryId, Revision expected) { EntryId = entryId; Expected = expected; }
    }

    public sealed class RewardClaim : RewardTarget
    {
        /// <summary>For a displayed card, supply both slot and observed ID. For a pending row use slot -1.</summary>
        public int Slot { get; }
        public string? NativeId { get; }
        public RewardClaim(string entryId, Revision expected, int slot = -1, string? nativeId = null) : base(entryId, expected)
        { Slot = slot; NativeId = nativeId; }
    }
    public sealed class ChoiceRefresh : RewardTarget
    { public ChoiceRefresh(string entryId, Revision expected) : base(entryId, expected) { } }
    public sealed class RewardClaimed
    {
        public RewardSnapshot Reward { get; }
        public string EntryId { get; }
        public string? NativeId { get; }
        internal RewardClaimed(RewardSnapshot reward, string entryId, string? nativeId)
        { Reward = reward; EntryId = entryId; NativeId = nativeId; }
    }

    public static class BattleRewardPoints
    {
        public static readonly TransformPoint<RewardSnapshot,RewardEntryChanges> EditEntries = new TransformPoint<RewardSnapshot,RewardEntryChanges>("BattleRewards.EditEntries");
        public static readonly AppendPoint<RewardSnapshot> EntriesReady = new AppendPoint<RewardSnapshot>("BattleRewards.EntriesReady");
        public static readonly TransformPoint<RewardDraw,RewardWeights> BeforeCardDraw = new TransformPoint<RewardDraw,RewardWeights>("BattleRewards.BeforeCardDraw");
        public static readonly AppendPoint<RewardClaimed> Claimed = new AppendPoint<RewardClaimed>("BattleRewards.Claimed");
        internal static readonly ListPoint<RewardPoolRegistration> Pools = new ListPoint<RewardPoolRegistration>("BattleRewards.Pools");
        internal static RegistrationPoint[] All => new RegistrationPoint[] { EditEntries, EntriesReady, BeforeCardDraw, Claimed, Pools };
    }

    /// <summary>Optional on IRewardApi. Only an ordinary victory using the game's own pool is eligible.
    /// Zero disables the offer. Int32.MaxValue allows repeated rerolls until the choice closes.</summary>
    public interface IRewardRefreshPolicy
    {
        Result<IDisposable> RegisterRefreshLimit(Func<ScopeRef,int> limit);
    }

    public interface IRewardApi
    {
        Result<RegistrationHandle> RegisterRewardPool(ScopeRef scope, RewardPoolSpec pool);
        Result<RegistrationHandle> UpdateRewardPool(RegistrationHandle handle, Revision expected, RewardPoolSpec pool);
        Result<Unit> UnregisterRewardPool(RegistrationHandle handle, Revision expected);
        Result<RewardSnapshot> GetBattleRewardEntries(RewardQuery query);
        /// <summary>Reads the current eligible pool and the previous actual weights without invoking hooks or rolling dice.</summary>
        Result<RewardDraw> GetCardPool(RewardQuery query,string entryId);
        Result<RewardGrantReceipt> GetGrantReceipt(ScopeRef adventure,OwnerRef receiver,OperationId operation);
        Result<RewardEntryChanges> SetBattleRewardEntries(EditToken edit, Revision expected, RewardEntryChanges proposed);
        Result<RewardWeights> SetCardWeights(EditToken edit, Revision expected, RewardWeights proposed);
        /// <summary>Add a provider-owned row in an EntriesReady child step. Local IDs are isolated by provider.</summary>
        Result<StepId> AppendReward(IStagingContext stage, string localId, RewardEntrySpec item);
        /// <summary>Appends the host game's unmodified random card choice. Its original button, eligible pool, and exit conversion are retained.</summary>
        Result<StepId> AppendNativeCardChoice(IStagingContext stage,string localId);
        Result<StepId> ClaimReward(IStagingContext stage, RewardClaim claim);
        Result<StepId> RefreshChoice(IStagingContext stage, ChoiceRefresh refresh);
        Result<StepId> AbandonChoice(IStagingContext stage, RewardTarget target);
    }
}
