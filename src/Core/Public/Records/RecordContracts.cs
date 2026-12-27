using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Api.Records
{
    public enum RecordEventKind
    {
        AdventureOpened, AdventureResumed, AdventureClosed, BattleOpened, RoundOpened,
        EffectSettled, UnitRetired, BattleClosed, MapAdvanced, RandomDraw, CoverageGap, MediaCue, CardPaid, ActionSettled, CardEffectProgress,
        AttributionResolved, BattleResult
    }

    public enum RecordGapKind { State, RoundStart, Attribution, Random, Rules, Audio, Visual, Storage, Recording }
    public enum ContributionGroup { Player, Executor, Source, DamageType, Round, Battle }
    public enum RecordObservationKind { PersonalDraw, ReplicaEffect, MediaCue, CardRejected, PhysicalCardPlay, AdventureJournal = 6, BattlePresentation, Decision, RecordingPolicy, CompanionChange, ShieldClaim, CardSelection, Retention, RecordingGap, BattleMember, BattleEnemy }
    /// <summary>Capture tier of a battle. Basic keeps results and contributions; Detailed adds personal journey, orders, actions and checkpoints; Complete adds scenes, sound and a restorable replay.</summary>
    public enum RecordDetailLevel { Basic, Detailed, Complete }
    /// <summary>Effective local capture policy plus the retention counts this profile currently observes.</summary>
    public sealed class RecordRetentionInfo
    {
        public bool Enabled { get; internal set; }
        public RecordDetailLevel Detail { get; internal set; }
        public int MaxAdventures { get; internal set; }
        public int MaxReplays { get; internal set; }
        public int Adventures { get; internal set; }
        public int CompleteReplays { get; internal set; }
        public int FavoriteAdventures { get; internal set; }
        public int FavoriteBattles { get; internal set; }
        internal RecordRetentionInfo() { }
    }

    /// <summary>A local perspective of one adventure, including its separate battle instances across saves.</summary>
    public sealed class RecordInfo
    {
        public string Id { get; internal set; } = "";
        public string AdventureId { get; internal set; } = "";
        public string Name { get; internal set; } = "";
        public string Perspective { get; internal set; } = "";
        public string Mode {get;internal set;}="";
        public string Role {get;internal set;}="";
        public string GameBuild { get; internal set; } = "";
        public string CoreVersion { get; internal set; } = "";
        public string RulesVersion { get; internal set; } = "";
        public long ContentRevision { get; internal set; }
        public long LastSequence { get; internal set; }
        public bool Sealed { get; internal set; }
        public bool Readable { get; internal set; } = true;
        public string StatusReason { get; internal set; } = "";
        public string UpdatedUtc { get; internal set; } = "";
        /// <summary>The whole adventure record is marked by the local player.</summary>
        public bool Favorite { get; internal set; }
        /// <summary>The record itself or at least one of its battles is marked.</summary>
        public bool HasFavorites { get; internal set; }
        /// <summary>An active in-memory DPT view that is not part of the persisted history.</summary>
        public bool Temporary { get; internal set; }
        /// <summary>Present only for a live battle read. Neither identity is a display label.</summary>
        public string CurrentBattle {get;internal set;}="";
        public string CurrentRound {get;internal set;}="";
        internal RecordInfo() { }
    }

    public sealed class RecordedUnit
    {
        public string Id { get; internal set; } = "";
        public long Generation { get; internal set; }
        public string Name { get; internal set; } = "";
        public CombatTeam Team { get; internal set; }
        public int Health { get; internal set; }
        public int MaximumHealth { get; internal set; }
        public int Shield { get; internal set; }
        public bool Dead { get; internal set; }
        public IReadOnlyList<RecordedBuff> Buffs { get; internal set; } = Array.Empty<RecordedBuff>();
        internal RecordedUnit() { }
    }
    public sealed class RecordedBuff
    {
        public string Id { get; internal set; } = "";
        public int Level { get; internal set; }
        internal RecordedBuff() { }
    }

    /// <summary>Sequence orders authoritative facts. RoundId is captured at the original input and can precede the currently open round.</summary>
    public sealed class RecordFact
    {
        public long Sequence { get; internal set; }
        public long PresentationMilliseconds { get; internal set; }
        public string RecordedUtc { get; internal set; } = "";
        public string Resources { get; internal set; } = "";
        public RecordEventKind Kind { get; internal set; }
        public string AdventureId { get; internal set; } = "";
        public string BattleId { get; internal set; } = "";
        public string? RoundId { get; internal set; }
        public int? HostRoundRevision { get; internal set; }
        public IReadOnlyList<string> Party { get; internal set; }=Array.Empty<string>();
        public bool Opening { get; internal set; }
        public string OperationId { get; internal set; } = "";
        public string? ActionId { get; internal set; }
        public string StepId { get; internal set; } = "";
        public string? ParentStepId { get; internal set; }
        public string Source { get; internal set; } = "";
        public string Trigger { get; internal set; } = "";
        public string ExecutorId { get; internal set; } = "";
        public long? ExecutorGeneration { get; internal set; }
        public CombatTeam ExecutorTeam { get; internal set; }
        public CombatTeam OriginalTeam { get; internal set; }
        public string? OwnerId { get; internal set; }
        public string? ControllerId { get; internal set; }
        public string? CompanionId { get; internal set; }
        /// <summary>Original settlement attributed by this later, independently verified receipt.</summary>
        public long? AttributionSourceSequence { get; internal set; }
        public CombatTeam? TargetEffectiveTeam { get; internal set; }
        public string? TargetId { get; internal set; }
        public int? Paid { get; internal set; }
        public bool? CardDelayed { get; internal set; }
        public int? ResolvedSegments { get; internal set; }
        public RecordedUnit? Before { get; internal set; }
        public RecordedUnit? After { get; internal set; }
        public CombatEffectKind? Effect { get; internal set; }
        public CombatOutcome? Outcome { get; internal set; }
        public CombatEvidence Evidence { get; internal set; }
        public string ActualType { get; internal set; } = "";
        public int? Requested { get; internal set; }
        public int? ReceivedInput { get; internal set; }
        public int? Filtered { get; internal set; }
        public int? Applied { get; internal set; }
        public int HealthLost { get; internal set; }
        public int ShieldAbsorbed { get; internal set; }
        public int Overkill { get; internal set; }
        public int Limited { get; internal set; }
        public int EffectiveHeal { get; internal set; }
        public int Overheal { get; internal set; }
        public int ShieldGained { get; internal set; }
        public int BuffBefore { get; internal set; }
        public int BuffAfter { get; internal set; }
        public int BuffDelta { get; internal set; }
        public string? BuffId { get; internal set; }
        public bool? FinalDefeat { get; internal set; }
        public string Detail { get; internal set; } = "";
        public RecordGapKind? Gap { get; internal set; }
        public int? RandomValue { get; internal set; }
        public RecordedDraw? Draw { get; internal set; }
        internal RecordFact() { }
    }
    public sealed class RecordedResource
    {
        public string Key { get; internal set; } = "";
        public string Version { get; internal set; } = "";
        public string Sha256 { get; internal set; } = "";
        public string Kind { get; internal set; } = "";
        internal RecordedResource() { }
    }
    public sealed class RecordResources
    {
        public string Digest { get; internal set; } = "";
        public long Revision { get; internal set; }
        public IReadOnlyList<RecordedResource> Entries { get; internal set; }=Array.Empty<RecordedResource>();
        public IReadOnlyList<string> Unavailable { get; internal set; }=Array.Empty<string>();
        internal RecordResources() { }
    }

    /// <summary>The bounded sample was observed when this stream committed. Pool identifiers are returned only within their original audience.</summary>
    public sealed class RecordedDraw
    {
        public string Stream { get; internal set; } = "";
        public ulong CursorBefore { get; internal set; }
        public ulong CursorAfter { get; internal set; }
        public int ChargedUses { get; internal set; }
        public IReadOnlyList<ulong> Samples { get; internal set; }=Array.Empty<ulong>();
        public IReadOnlyList<string> Selected { get; internal set; }=Array.Empty<string>();
        public string Reason { get; internal set; } = "";
        internal RecordedDraw() { }
    }
    /// <summary>A private local observation anchored after the last authority sequence known at observation time.</summary>
    public sealed class RecordObservation
    {
        public string? SelectedDefinitions {get;internal set;}
        public string? OriginalOwner {get;internal set;}
        public string? Controller {get;internal set;}
        public string? Executor {get;internal set;}
        public AdventureJournalEntry? Journey {get;internal set;}
        public string? CardInstance { get; internal set; }
        public string? PlayId { get; internal set; }
        public string Id { get; internal set; } = "";
        public RecordObservationKind Kind { get; internal set; }
        public string AdventureId { get; internal set; } = "";
        public string BattleId { get; internal set; } = "";
        public string Player { get; internal set; } = "";
        public string OperationId { get; internal set; } = "";
        public string StepId { get; internal set; } = "";
        public long AfterSequence { get; internal set; }
        public long PresentationMilliseconds { get; internal set; }
        public string ObservedUtc { get; internal set; } = "";
        public string Target { get; internal set; } = "";
        public string Source { get; internal set; } = "";
        public string Detail { get; internal set; } = "";
        public int? HealthAfter { get; internal set; }
        public int? ShieldAfter { get; internal set; }
        public RecordedDraw? Draw { get; internal set; }
        public RecordedMediaCue? Media { get; internal set; }
        internal RecordObservation() { }
    }
    /// <summary>Local Unity audio actually submitted for playback. Source volume is measured before the output mixer.</summary>
    public sealed class RecordedMediaCue
    {
        public string ResourceKey { get; internal set; } = "";
        public string Resolver { get; internal set; } = "";
        public string? Sha256 { get; internal set; }
        public string? DigestKind { get; internal set; }
        public string? Version { get; internal set; }
        public string Kind { get; internal set; } = "";
        public string Channel { get; internal set; } = "";
        public double SourceOffsetSeconds { get; internal set; }
        public double DurationSeconds { get; internal set; }
        public float Volume { get; internal set; }
        public float Pitch { get; internal set; } = 1;
        public bool Loop { get; internal set; }
        public int ClipIndex { get; internal set; } = -1;
        public int Samples { get; internal set; }
        public int Channels { get; internal set; }
        public int Frequency { get; internal set; }
        public bool Resolvable { get; internal set; }
        public string Reason { get; internal set; } = "";
        internal RecordedMediaCue() { }
    }

    /// <summary>The public battlefield and the archive owner's visible simulation are captured separately. Missing observations have explicit gaps.</summary>
    public sealed class RecordCheckpoint
    {
        public string RecordId { get; }
        public string BattleId { get; }
        public long Sequence { get; }
        public long PresentationMilliseconds { get; }
        public string Digest { get; }
        public IReadOnlyList<RecordedUnit> Units { get; }
        public BattleSnapshot? Simulation { get; }
        public IReadOnlyList<RecordGapKind> Gaps { get; }
        internal RecordCheckpoint(string recordId,string battle,long sequence,long milliseconds,string digest,
            IReadOnlyList<RecordedUnit> units,BattleSnapshot? simulation,IReadOnlyList<RecordGapKind> gaps)
        {RecordId=recordId;BattleId=battle;Sequence=sequence;PresentationMilliseconds=milliseconds;Digest=digest;Units=units;Simulation=simulation;Gaps=gaps;}
    }

    public sealed class RecordGap
    {
        public long FromSequence { get; internal set; }
        public long ThroughSequence { get; internal set; }
        public long? NextCheckpoint { get; internal set; }
        public RecordGapKind Kind { get; internal set; }
        public string Reason { get; internal set; } = "";
        public bool AffectsRoundCount { get; internal set; }
        internal RecordGap() { }
    }

    public sealed class RecordCoverage
    {
        public IReadOnlyList<long> Checkpoints { get; }
        public IReadOnlyList<RecordGap> Gaps { get; }
        internal RecordCoverage(IReadOnlyList<long> checkpoints,IReadOnlyList<RecordGap> gaps){Checkpoints=checkpoints;Gaps=gaps;}
    }

    /// <summary>Null selects all battles or rounds. Inclusive sequence bounds select original settlement sequences.
    /// The denominator counts witnessed team round openings inside the interval. Damage from an earlier opening is
    /// reported with an unknown DPT for the partial interval. RoundId uses the original action's team round.
    /// Team selects which side's outgoing damage is summarized; the default keeps the player team's DPT.</summary>
    public sealed class ContributionRange
    {
        public string? BattleId { get; }
        public string? RoundId { get; }
        public long FromSequence { get; }
        public long ThroughSequence { get; }
        public CombatTeam Team { get; }
        public ContributionRange(string? battleId=null,string? roundId=null,long fromSequence=1,long throughSequence=long.MaxValue,CombatTeam team=CombatTeam.Players)
        {BattleId=battleId;RoundId=roundId;FromSequence=fromSequence;ThroughSequence=throughSequence;Team=team;}
    }

    public sealed class ContributionRow
    {
        public string Id { get; }
        public long HealthLost { get; }
        public long ShieldAbsorbed { get; }
        public int StartedRounds { get; }
        public double? HealthDpt { get; }
        public double? ShieldDpt { get; }
        public double? OutputDpt { get; }
        public long? HighestHit {get;}
        public IReadOnlyList<long> Sequences { get; }
        internal ContributionRow(string id,long health,long shield,int rounds,bool denominatorKnown,IReadOnlyList<long> sequences,long? highestHit=null)
        {Id=id;HealthLost=health;ShieldAbsorbed=shield;StartedRounds=rounds;Sequences=sequences;HighestHit=highestHit;
         if(rounds>0&&denominatorKnown){HealthDpt=(double)health/rounds;ShieldDpt=(double)shield/rounds;OutputDpt=((double)health+shield)/rounds;}}
    }

    public sealed class ContributionSummary
    {
        public ContributionRow Team { get; }
        public ContributionRow Opening { get; }
        public ContributionRow Unattributed { get; }
        public ContributionRow Unverified { get; }
        public IReadOnlyList<ContributionRow> Rows { get; }
        public IReadOnlyList<RecordGap> Gaps { get; }
        internal ContributionSummary(ContributionRow team,ContributionRow opening,ContributionRow unattributed,
            ContributionRow unverified,IReadOnlyList<ContributionRow> rows,IReadOnlyList<RecordGap> gaps)
        {Team=team;Opening=opening;Unattributed=unattributed;Unverified=unverified;Rows=rows;Gaps=gaps;}
    }

    public interface IBattleInteractionHistory
    {
        Result<IReadOnlyList<RecordObservation>> ReadBattleInteractions(string recordId,string battleId,long throughSequence);
    }
    /// <summary>Coalesced live changes for a currently visible reader. No historical replay on subscription.</summary>
    public interface IRecordActivityApi
    {
        Result<IDisposable> ObserveActivity(ScopeRef scope,OwnerRef owner,bool includeJourney,Action changed);
        /// <summary>Live totals with statistical gaps only. Use GetCoverage for replay and media diagnostics.</summary>
        Result<ContributionSummary> ReadScore(string recordId,ContributionRange range,ContributionGroup group=ContributionGroup.Player);
    }
    public interface IRecordApi
    {
        Result<IReadOnlyList<RecordInfo>> ListRecords();
        /// <summary>Read the record for the current adventure or battle without creating, sealing or pruning anything.</summary>
        Result<RecordInfo> ReadCurrentRecord(ScopeRef scope,OwnerRef perspective);
        /// <summary>With personal recording disabled, only facts from the first new round of this battle
        /// are readable. Stopping or leaving revokes the temporary ID and its event subscriptions.
        /// A repeated start while active returns the same handle. Personal recording takes precedence.</summary>
        Result<RecordInfo> BeginTemporaryDpt(ScopeRef battle,OwnerRef perspective);
        Result<Unit> EndTemporaryDpt(ScopeRef battle,OwnerRef perspective);
        Result<RecordRetentionInfo> ReadRetention();
        Result<RecordInfo> SetRecordFavorite(string recordId,bool favorite);
        Result<RecordInfo> SetBattleFavorite(string recordId,string battleId,bool favorite);
        /// <summary>Delete one sealed or inactive record. Favorites stay protected unless deleteFavorites is explicitly true.</summary>
        Result<Unit> DeleteRecord(string recordId,bool deleteFavorites=false);
        /// <summary>Apply the current profile's retention limits now. Favorites, in-progress records and pending seals are protected.</summary>
        Result<Unit> EnforceRetention();
        Result<RecordInfo> SealRecording(string recordId);
        Result<IReadOnlyList<RecordFact>> QueryRecords(string recordId,long afterSequence,int limit=128);
        Result<IReadOnlyList<RecordObservation>> GetLocalObservations(string recordId,long fromSequence,long throughSequence);
        Result<RecordCheckpoint> CaptureSnapshot(ScopeRef battle,OwnerRef perspective);
        Result<RecordCheckpoint> GetCheckpoint(string recordId,long atOrBeforeSequence);
        Result<RecordCoverage> GetCoverage(string recordId);
        Result<RecordResources> GetResources(string recordId,long sequence);
        Result<ContributionSummary> QueryContributions(string recordId,ContributionRange range,ContributionGroup group=ContributionGroup.Player);
        Result<IDisposable> SubscribeEvents(string recordId,long afterSequence,Action<RecordFact> listener);
    }
}
