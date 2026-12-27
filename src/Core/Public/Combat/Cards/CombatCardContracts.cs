#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Combat.Cards
{
    public enum CardZone { Generated, DrawPile, QueuedHand, Hand, Resolving, Discard, Removed, Preemptive, BetweenZones }
    public enum PilePosition { Top, Bottom }
    public enum HandEntryKind { Draw, Take, Generate }
    public enum OverflowKind { Native, KeepSource, Reject, RouteTo, ReplaceHandCard, Defer, RemoveFromBattle, Named }
    public enum HandOutcome { Queued, Entered, Kept, Rejected, Routed, Replaced, Waiting, Removed, NotGenerated, Cancelled, NeedsReconciliation }
    public enum CostLifetime { Play, Turn, Battle, Run }
    public enum CostTarget { Threshold, Debit, Both, AlignToThreshold, AlignToDebit }
    public enum CostSelector { All, BattleInstance, AdventureInstance, Definition, Tag }
    public enum CardSettlement { Pending, Settled, Rejected, NeedsReconciliation }
    public enum CardPlayStatus { Rejected, Accepted, Delayed, NeedsReconciliation }
    public enum CardMutationKind { Transform, Copy }
    public sealed class CardMutationReceipt
    {
        public OperationId Operation { get; }
        public CardMutationKind Kind { get; }
        public string SourceInstance { get; }
        public string? ResultInstance { get; }
        public string BeforeDefinition { get; }
        public string AfterDefinition { get; }
        public CardZone SourceZone { get; }
        public CardZone Destination { get; }
        public HandOutcome Outcome { get; }
        public string Reason { get; }
        internal CardMutationReceipt(OperationId op,CardMutationKind kind,string source,string? result,string before,string after,CardZone from,CardZone to,HandOutcome outcome,string reason="")
        {Operation=op;Kind=kind;SourceInstance=source;ResultInstance=result;BeforeDefinition=before;AfterDefinition=after;SourceZone=from;Destination=to;Outcome=outcome;Reason=reason;}
    }

    public sealed class CombatCardView
    {
        public string InstanceId { get; }
        public string BattleCardId => InstanceId;
        /// <summary>Membership of the acting unit's live roster, independent of its current pile.</summary>
        public bool InBattleDeck { get; internal set; }
        public int? CurrentCost { get; internal set; }
        public string? NativeInstanceId { get; }
        public string NativeId { get; }
        public OwnerRef Owner { get; }
        public CardZone Zone { get; }
        public int? Position { get; }
        public IReadOnlyList<string> Tags { get; }
        public CombatCardView(string instanceId,string nativeId,OwnerRef owner,CardZone zone,int? position,IEnumerable<string>? tags=null,string? nativeInstanceId=null)
        { InstanceId=instanceId;NativeInstanceId=nativeInstanceId;NativeId=nativeId;Owner=owner;Zone=zone;Position=position;Tags=Array.AsReadOnly((tags??Array.Empty<string>()).Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray()); }
    }
    public sealed class CardZoneSnapshot
    {
        public ScopeRef Battle { get; }
        public OwnerRef Owner { get; }
        public Revision Revision { get; }
        public int Capacity { get; }
        public int Reserved { get; }
        public string TurnId { get; }
        public IReadOnlyList<CombatCardView> Cards { get; }
        public bool BattleDeckComplete { get; internal set; }=true;
        public IReadOnlyList<CombatCardView> All => Cards;
        public IReadOnlyList<CombatCardView> BattleDeck { get; }
        public IReadOnlyList<CombatCardView> DrawPile { get; }
        public IReadOnlyList<CombatCardView> DiscardPile { get; }
        public IReadOnlyList<CombatCardView> Hand { get; }
        internal CardZoneSnapshot(ScopeRef battle,OwnerRef owner,Revision revision,int capacity,int reserved,string turn,IEnumerable<CombatCardView> cards)
        { Battle=battle; Owner=owner; Revision=revision; Capacity=capacity; Reserved=reserved;TurnId=turn;
          Cards=Array.AsReadOnly(cards.ToArray());
          BattleDeck=Filter(c=>c.InBattleDeck);Hand=Filter(c=>c.Zone==CardZone.Hand);
          DrawPile=Filter(c=>c.Zone==CardZone.DrawPile);DiscardPile=Filter(c=>c.Zone==CardZone.Discard); }
        private IReadOnlyList<CombatCardView> Filter(Func<CombatCardView,bool> match)=>Array.AsReadOnly(Cards.Where(match).ToArray());
    }
    public sealed class OverflowPolicy
    {
        public OverflowKind Kind { get; }
        public CardZone Destination { get; }
        public PilePosition Position { get; }
        public string? DisplacedInstance { get; }
        public int WaitTurns { get; }
        public OverflowPolicy? Fallback { get; }
        public string? NamedProvider { get; }
        public string? NamedId { get; }
        public OverflowPolicy(OverflowKind kind=OverflowKind.Native,CardZone destination=CardZone.DrawPile,PilePosition position=PilePosition.Top,
            string? displacedInstance=null,int waitTurns=1,OverflowPolicy? fallback=null,string? namedProvider=null,string? namedId=null)
        {Kind=kind;Destination=destination;Position=position;DisplacedInstance=displacedInstance;WaitTurns=waitTurns;Fallback=fallback;NamedProvider=namedProvider;NamedId=namedId;}
    }
    public sealed class HandEntryRequest
    {
        public HandEntryKind Kind { get; }
        public string? InstanceId { get; }
        public string? NativeId { get; }
        public CardZone Source { get; }
        public int Count { get; }
        public bool Atomic { get; }
        public HandEntryRequest(HandEntryKind kind,string? instanceId=null,string? nativeId=null,CardZone source=CardZone.DrawPile,int count=1,bool atomic=false)
        {Kind=kind;InstanceId=instanceId;NativeId=nativeId;Source=kind==HandEntryKind.Generate && source==CardZone.DrawPile?CardZone.Generated:source;Count=count;Atomic=atomic;}
    }
    public sealed class HandEntryPreview
    {
        public CardZoneSnapshot Zones { get; }
        public int SlotsAvailable { get; }
        public HandEntryRequest Request { get; }
        public OverflowPolicy Policy { get; }
        internal HandEntryPreview(CardZoneSnapshot zones,int slots,HandEntryRequest request,OverflowPolicy policy)
        {Zones=zones;SlotsAvailable=slots;Request=request;Policy=policy;}
    }
    public sealed class HandEntryLine
    {
        public string? InstanceId { get; }
        public string? NativeId { get; }
        public CardZone Source { get; }
        public CardZone Destination { get; }
        public HandOutcome Outcome { get; }
        public string? DisplacedInstance { get; }
        public string Reason { get; }
        internal HandEntryLine(string? id,string? native,CardZone source,CardZone destination,HandOutcome outcome,string reason="",string? displaced=null)
        {InstanceId=id;NativeId=native;Source=source;Destination=destination;Outcome=outcome;Reason=reason;DisplacedInstance=displaced;}
    }
    public sealed class HandEntryReceipt
    {
        public OperationId Operation { get; }
        public IReadOnlyList<HandEntryLine> Lines { get; }
        internal HandEntryReceipt(OperationId operation,IEnumerable<HandEntryLine> lines){Operation=operation;Lines=Array.AsReadOnly(lines.ToArray());}
    }
    public sealed class CostModifierSpec
    {
        public string LocalId { get; }
        public CostLifetime Lifetime { get; }
        public CostTarget Target { get; }
        public CostSelector Selector { get; }
        public string? Match { get; }
        public string? PlayIntentId { get; }
        public bool NextAcceptedPlay { get; }
        public bool CurrentMatchesOnly { get; }
        public int Add { get; }
        public decimal Multiplier { get; }
        public int? Fixed { get; }
        public int Priority { get; }
        public int? Lower { get; }
        public int? Upper { get; }
        public CostModifierSpec(string localId,CostLifetime lifetime,CostTarget target,CostSelector selector=CostSelector.All,string? match=null,
            int add=0,decimal multiplier=1,int? fixedValue=null,int priority=0,int? lower=null,int? upper=null,string? playIntentId=null,
            bool nextAcceptedPlay=false,bool currentMatchesOnly=false)
        {LocalId=localId;Lifetime=lifetime;Target=target;Selector=selector;Match=match;Add=add;Multiplier=multiplier;Fixed=fixedValue;Priority=priority;
         Lower=lower;Upper=upper;PlayIntentId=playIntentId;NextAcceptedPlay=nextAcceptedPlay;CurrentMatchesOnly=currentMatchesOnly;}
    }
    public sealed class CardCostContribution
    {
        public string Provider { get; }
        public CostModifierSpec Spec { get; }
        public Revision Revision { get; }
        internal CardCostContribution(string provider,CostModifierSpec spec,long revision){Provider=provider;Spec=spec;Revision=new Revision(revision);}
    }
    public sealed class CardCopyOptions
    {
        public OverflowPolicy Overflow { get; }
        /// <summary>Only the requesting provider's named instance-scoped cost rules may be shared with the new card.</summary>
        public IReadOnlyList<string> InheritOwnCostModifiers { get; }
        public CardCopyOptions(OverflowPolicy? overflow=null,IEnumerable<string>? inheritOwnCostModifiers=null)
        {Overflow=overflow??new OverflowPolicy();InheritOwnCostModifiers=Array.AsReadOnly((inheritOwnCostModifiers??Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray());}
    }
    public sealed class CardCostQuote
    {
        public ScopeRef Battle { get; }
        public OwnerRef Owner { get; }
        public string InstanceId { get; }
        public string? IntentId { get; }
        public Revision Revision { get; }
        public int NativeThreshold { get; }
        public int NativeDebit { get; }
        public int Threshold { get; }
        public int Debit { get; }
        public int AvailableEnergy { get; }
        public bool CanPay => AvailableEnergy>=Threshold && AvailableEnergy>=Debit;
        public IReadOnlyList<CardCostContribution> Contributions { get; }
        public IReadOnlyList<string> Conflicts { get; }
        internal CardCostQuote(ScopeRef battle,OwnerRef owner,string id,string? intent,Revision revision,int nativeThreshold,int nativeDebit,
            int threshold,int debit,int energy,IEnumerable<CardCostContribution> changes,IEnumerable<string> conflicts)
        {Battle=battle;Owner=owner;InstanceId=id;IntentId=intent;Revision=revision;NativeThreshold=nativeThreshold;NativeDebit=nativeDebit;
         Threshold=threshold;Debit=debit;AvailableEnergy=energy;Contributions=Array.AsReadOnly(changes.ToArray());Conflicts=Array.AsReadOnly(conflicts.ToArray());}
    }
    public sealed class CostConsumption
    {
        public string Provider { get; }
        public string LocalId { get; }
        public Revision Declaration { get; }
        public string BattleCardId { get; }
        public string PlayId { get; }
        public bool NeedsReconciliation { get; }
        internal CostConsumption(string provider,string localId,long revision,string card,string play,bool pending)
        {Provider=provider;LocalId=localId;Declaration=new Revision(revision);BattleCardId=card;PlayId=play;NeedsReconciliation=pending;}
    }
    public sealed class CardPlayRequest
    {
        public CardCostQuote Quote { get; }
        public string? TargetInstance { get; }
        /// <summary>A transform may propose one play-scoped formula contribution under its own provider identity.</summary>
        public CostModifierSpec? CostChange { get; }
        public CardPlayRequest(CardCostQuote quote,string? targetInstance=null):this(quote,targetInstance,null){}
        public CardPlayRequest(CardCostQuote quote,string? targetInstance,CostModifierSpec? costChange)
        {Quote=quote;TargetInstance=targetInstance;CostChange=costChange;}
    }
    public sealed class LegalCardAction
    {
        public CombatCardView Card { get; }
        public CardCostQuote Cost { get; }
        public bool CanPlay { get; }
        internal bool EligibleIgnoringEnergy { get; set; }
        public bool NeedsTarget { get; }
        public string Reason { get; }
        public IReadOnlyList<string> VisibleTargets { get; }
        internal LegalCardAction(CombatCardView card,CardCostQuote cost,bool allowed,bool targeted,string reason,IEnumerable<string> targets)
        { Card=card;Cost=cost;CanPlay=allowed;NeedsTarget=targeted;Reason=reason;VisibleTargets=Array.AsReadOnly(targets.ToArray()); }
    }
    public sealed class CardPlayReceipt
    {
        public OperationId Operation { get; }
        public string PlayId { get; }
        public string InstanceId { get; }
        public CardPlayStatus Status { get; }
        public CardSettlement Settlement { get; internal set; }
        public int EnergyBefore { get; }
        public int EnergyAfter { get; }
        public int ActualDebit { get; }
        public IReadOnlyList<string> EffectSteps { get; }
        public string Reason { get; }
        internal CardPlayReceipt(OperationId op,string play,string card,CardPlayStatus status,int before,int after,int debit,IEnumerable<string> steps,string reason)
        {Operation=op;PlayId=play;InstanceId=card;Status=status;EnergyBefore=before;EnergyAfter=after;ActualDebit=debit;EffectSteps=Array.AsReadOnly(steps.ToArray());Reason=reason;}
    }
    public sealed class CombatCardFact
    {
        public ScopeRef Battle { get; }
        public OwnerRef Owner { get; }
        public string InstanceId { get; }
        public string NativeId { get; }
        public string ActionId { get; }
        public CardZone Zone { get; }
        /// <summary>Frozen at the observed window. Missing evidence is distinct from a known empty tag set.</summary>
        public IReadOnlyList<string> Tags { get; }
        public bool TagsKnown { get; }
        public Revision Revision { get; }
        public OperationId? OriginOperation { get; }
        internal CombatCardFact(ScopeRef battle,OwnerRef owner,string card,string definition,string action,CardZone zone,
            IEnumerable<string>? tags=null,Revision revision=default,OperationId? origin=null)
        {
            Battle=battle;Owner=owner;InstanceId=card;NativeId=definition;ActionId=action;Zone=zone;
            TagsKnown=tags!=null;Tags=Array.AsReadOnly((tags??Array.Empty<string>()).ToArray());
            Revision=revision;OriginOperation=origin;
        }
    }
    /// <summary>The host publishes only an accepted card's public definition and settlement counts. Private hand and pile identities stay with the owning player.</summary>
    public sealed class PublicCardPlay
    {
        internal string VisualAction {get;set;}=string.Empty;
        internal string VisualBirth {get;set;}=string.Empty;
        public OwnerRef Player { get; }
        public string PlayId { get; }
        public string Definition { get; }
        public int Paid { get; }
        public int ExecutedEffects { get; }
        public bool Delayed { get; }
        public string? TargetInstance { get; }
        public string? TargetGeneration { get; }
        internal bool OriginalHandCondition { get; }
        internal bool NativeAdventure { get; }
        public IReadOnlyList<int> SuccessfulEffectSteps { get; }
        internal IReadOnlyList<string> WalletSources { get; }
        internal IReadOnlyList<string> CheckedOutcomes {get; set;}=Array.Empty<string>();
        internal int CheckedStep {get;set;}
        internal IReadOnlyList<string> ProgressionSources { get; }
        internal string? OriginalFormTarget { get; }
        internal IReadOnlyList<string> CaptureSources {get;}
        internal int CaptureStep {get;}
        internal string? CompanionSource {get;}
        internal int CompanionStep {get;}
        internal IReadOnlyDictionary<int,string>? CompanionGrants {get;set;}
        internal PublicCardPlay(OwnerRef player,string play,string definition,int debit,int effects,bool delayed,string? targetInstance=null,string? targetGeneration=null,bool originalHandCondition=false,bool nativeAdventure=false,int[]? successful=null,string[]? walletSources=null,string[]? progressionSources=null,string? companionSource=null,int companionStep=0,string[]? captureSources=null,int captureStep=0,string? originalFormTarget=null)
        {Player=player;PlayId=play;Definition=definition;Paid=debit;ExecutedEffects=effects;Delayed=delayed;TargetInstance=targetInstance;TargetGeneration=targetGeneration;OriginalHandCondition=originalHandCondition;NativeAdventure=nativeAdventure;
            SuccessfulEffectSteps=Array.AsReadOnly((successful??Array.Empty<int>()).ToArray());WalletSources=Array.AsReadOnly((walletSources??Array.Empty<string>()).ToArray());
            ProgressionSources=Array.AsReadOnly((progressionSources??Array.Empty<string>()).ToArray());CompanionSource=companionSource;CompanionStep=companionStep;
            CaptureSources=Array.AsReadOnly((captureSources??Array.Empty<string>()).ToArray());CaptureStep=captureStep;OriginalFormTarget=originalFormTarget;}
    }
    public static class CombatCardPoints
    {
        public static readonly TransformPoint<HandEntryPreview,OverflowPolicy> DrawInput=new TransformPoint<HandEntryPreview,OverflowPolicy>("Combat.DrawInput");
        public static readonly TransformPoint<CardPlayRequest,CardPlayRequest> PlayInput=new TransformPoint<CardPlayRequest,CardPlayRequest>("Combat.CardPlayInput");
        public static readonly AppendPoint<CombatCardFact> HandRegistered=new AppendPoint<CombatCardFact>("Combat.HandRegistered");
        public static readonly AppendPoint<HandEntryReceipt> HandEntryResolved=new AppendPoint<HandEntryReceipt>("Combat.HandEntryResolved");
        public static readonly AppendPoint<CardPlayReceipt> PaymentConfirmed=new AppendPoint<CardPlayReceipt>("Combat.PaymentConfirmed");
        public static readonly AppendPoint<CardPlayReceipt> PlaySettled=new AppendPoint<CardPlayReceipt>("Combat.CardPlaySettled");
        public static readonly AppendPoint<CombatCardFact> EnteredHand=new AppendPoint<CombatCardFact>("Combat.CardEnteredHand");
        public static readonly AppendPoint<CardPlayReceipt> Played=new AppendPoint<CardPlayReceipt>("Combat.CardPlayed");
        public static readonly AppendPoint<CombatCardFact> EffectStarted=new AppendPoint<CombatCardFact>("Combat.CardEffectStarted");
        public static readonly AppendPoint<CombatCardFact> EffectResolved=new AppendPoint<CombatCardFact>("Combat.CardEffectResolved");
        internal static readonly TransformPoint<HandEntryPreview,OverflowPolicy> Overflow=new TransformPoint<HandEntryPreview,OverflowPolicy>("Combat.NamedOverflow");
        static CombatCardPoints()
        {
            void Fact(RegistrationPoint point,string evidence,WindowTiming timing=WindowTiming.AfterStage) =>
                point.Window=new BusinessWindow(point.Id,timing,true,evidence,"依赖先行，独立步骤按优先级和稳定身份排序。等待仅阻塞相关续步。");
            DrawInput.Window=new BusinessWindow(DrawInput.Id,WindowTiming.BeforeConsume,false,"容量与来源已读取，可变换溢出策略。","多个不同有效方案冲突时保留原方案。");
            PlayInput.Window=new BusinessWindow(PlayInput.Id,WindowTiming.BeforeConsume,false,"已报价，尚未消费本次输入。","重定向冲突保留原目标，费用按报价机制合并。");
            Fact(HandRegistered,"原件已登记，在已确认的原生布局入口前。缺少该接点时不补发。");
            Fact(EnteredHand,"原生建牌返回后，提供本次登记的快照。其他监听可能已移动原件。");
            Fact(HandEntryResolved,"受管入手各行已确定去向，需分别检查结果。",WindowTiming.AfterOperation);
            Fact(PaymentConfirmed,"TryUse 返回且已观察到本次扣付，含零费。");
            Fact(EffectStarted,"一次已接入效果开始。");
            Fact(EffectResolved,"一次已接入效果返回。");
            Fact(Played,"出牌回执已提交，延迟效果可能仍在等待。",WindowTiming.AfterOperation);
            Fact(PlaySettled,"本次已登记的直接效果已返回，不等待未来回合的派生状态。",WindowTiming.AfterOperation);
        }
        internal static RegistrationPoint[] All => new RegistrationPoint[]{DrawInput,PlayInput,HandRegistered,HandEntryResolved,PaymentConfirmed,PlaySettled,EnteredHand,Played,EffectStarted,EffectResolved,Overflow};
    }
    public interface ICombatCardApi
    {
        Result<CardZoneSnapshot> GetCardZones(ScopeRef battle,OwnerRef owner);
        Result<CardCostQuote> GetCardCostQuote(ScopeRef battle,OwnerRef owner,string instanceId,string? intentId=null);
        Result<IReadOnlyList<LegalCardAction>> GetLegalCardActions(ScopeRef battle,OwnerRef owner,string? intentId=null);
        Result<IReadOnlyList<CardCostContribution>> GetCostModifiers(ScopeRef battle,OwnerRef owner);
        Result<IReadOnlyList<CostConsumption>> GetCostConsumption(ScopeRef battle,OwnerRef owner);
        Result<StepId> ApplyCardCostModifier(IStagingContext stage,OwnerRef owner,CostModifierSpec spec);
        Result<StepId> UpdateCardCostModifier(IStagingContext stage,OwnerRef owner,Revision expected,CostModifierSpec spec);
        Result<StepId> RemoveCardCostModifier(IStagingContext stage,OwnerRef owner,string localId,Revision expected);
        Result<HandEntryPreview> PreviewHandEntry(ScopeRef battle,OwnerRef owner,HandEntryRequest request,OverflowPolicy policy);
        Result<StepId> RequestHandEntry(IStagingContext stage,OwnerRef owner,Revision expected,HandEntryRequest request,OverflowPolicy policy);
        Result<HandEntryReceipt> GetHandEntry(ScopeRef battle,OwnerRef owner,OperationId operation);
        Result<StepId> ResolveHandReplacement(IStagingContext stage,OwnerRef owner,OperationId operation,string? displacedInstance);
        Result<RegistrationHandle> RegisterOverflowPolicy(ScopeRef scope,string localId,string semanticVersion,Func<HandEntryPreview,Result<OverflowPolicy>> resolve);
        Result<StepId> PlayCard(IStagingContext stage,CardPlayRequest request);
        Result<CardPlayReceipt> GetPlay(ScopeRef battle,OwnerRef owner,OperationId operation);
        Result<IReadOnlyList<PublicCardPlay>> GetPublishedPlays(ScopeRef battle);
        Result<StepId> TransformCard(IStagingContext stage,OwnerRef owner,Revision expected,string instanceId,string nativeId);
        Result<StepId> CopyCard(IStagingContext stage,OwnerRef owner,Revision expected,string instanceId,CardZone destination);
        Result<StepId> CopyCard(IStagingContext stage,OwnerRef owner,Revision expected,string instanceId,CardZone destination,OverflowPolicy policy);
        Result<StepId> CopyCard(IStagingContext stage,OwnerRef owner,Revision expected,string instanceId,CardZone destination,CardCopyOptions options);
        Result<CardMutationReceipt> GetCardMutation(ScopeRef battle,OwnerRef owner,OperationId operation);
    }
}
