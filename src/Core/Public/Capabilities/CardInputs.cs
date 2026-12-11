using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Capabilities;

/// <summary>操作提交状态和领域结果分别检查。等待中的入手、延迟出牌等按原 Operation 继续查询。</summary>
public sealed class CardSubmission<T>
{
    public Receipt Receipt { get; }
    public Result<T> Outcome { get; }
    internal CardSubmission(Receipt receipt,Result<T> outcome) { Receipt=receipt; Outcome=outcome; }
}

/// <summary>冒险实物按原容器顺序列出。位置仅供展示，缺失或重复的原生实例号不能用作唯一写入目标。</summary>
public sealed class AdventureCard
{
    public string NativeId { get; }
    public string? InstanceId { get; }
    public string? Enchantment { get; }
    internal AdventureCard(string nativeId,string? instanceId,string? enchantment)
    { NativeId=nativeId; InstanceId=instanceId; Enchantment=enchantment; }
}

public sealed class AdventureDeckSnapshot
{
    public ScopeRef Adventure { get; }
    public OwnerRef Owner { get; }
    public IReadOnlyList<AdventureCard> Equipped { get; }
    public IReadOnlyList<AdventureCard> Reserve { get; }
    public bool IdentitiesComplete { get; }
    internal AdventureDeckSnapshot(ScopeRef adventure,OwnerRef owner,AdventureCard[] equipped,AdventureCard[] reserve,bool complete)
    {
        Adventure=adventure; Owner=owner; Equipped=Array.AsReadOnly(equipped);
        Reserve=Array.AsReadOnly(reserve); IdentitiesComplete=complete;
    }
}

/// <summary>原生操作返回后能观察到的位置。未知去向保留空值。重洗不返回隐藏牌序。</summary>
public sealed class CardMovement
{
    public OperationId Operation { get; }
    public string? InstanceId { get; }
    public CardZone? Source { get; }
    public CardZone? ObservedZone { get; }
    public Revision Revision { get; }
    internal CardMovement(OperationId operation,string? instance,CardZone? source,CardZone? observed,Revision revision)
    { Operation=operation; InstanceId=instance; Source=source; ObservedZone=observed; Revision=revision; }
}

/// <summary>当前战斗手牌上限的相对变化。由宿主属性处理上下界，已有手牌不因缩容被自动弃置。</summary>
public readonly struct HandCapacityChange
{
    public Revision Expected { get; }
    public int Delta { get; }
    public HandCapacityChange(Revision expected,int delta){Expected=expected;Delta=delta;}
}

public readonly struct HandCapacityReceipt
{
    public OperationId Operation { get; }
    public int Before { get; }
    public int RequestedDelta { get; }
    public int Actual { get; }
    public Revision Revision { get; }
    internal HandCapacityReceipt(OperationId operation,int before,int delta,int actual,Revision revision)
    {Operation=operation;Before=before;RequestedDelta=delta;Actual=actual;Revision=revision;}
}

public readonly struct CardRefInput
{
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public string InstanceId { get; }
    public CardRefInput(ScopeRef battle, OwnerRef owner, string instanceId)
    { Battle=battle; Owner=owner; InstanceId=instanceId; }
}

public readonly struct CardTagInput
{
    public CardRefInput Card { get; }
    public string Tag { get; }
    public CardTagInput(CardRefInput card, string tag)
    { Card=card; Tag=tag; }
}

public readonly struct CardPriceInput
{
    public CardRefInput Card { get; }
    public string? Intent { get; }
    public CardPriceInput(CardRefInput card, string? intent=null)
    { Card=card; Intent=intent; }
}

public readonly struct LegalPlaysInput
{
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public string? Intent { get; }
    public LegalPlaysInput(ScopeRef battle, OwnerRef owner, string? intent=null)
    { Battle=battle; Owner=owner; Intent=intent; }
}

public readonly struct CardDefinitionInput
{
    public ScopeRef Scope { get; }
    public string NativeId { get; }
    public CardDefinitionInput(ScopeRef scope, string nativeId)
    { Scope=scope; NativeId=nativeId; }
}

public readonly struct CardReceiptInput
{
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public OperationId Operation { get; }
    public CardReceiptInput(ScopeRef battle, OwnerRef owner, OperationId operation)
    { Battle=battle; Owner=owner; Operation=operation; }
}

public readonly struct CardCommand<T>
{
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public string Intent { get; }
    public T Request { get; }
    public CardCommand(ScopeRef battle, OwnerRef owner, string intent, T request)
    { Battle=battle; Owner=owner; Intent=intent; Request=request; }
}

public readonly struct CardStage<T>
{
    public IStagingContext Stage { get; }
    public OwnerRef Owner { get; }
    public T Request { get; }
    public CardStage(IStagingContext stage, OwnerRef owner, T request)
    { Stage=stage; Owner=owner; Request=request; }
}

public readonly struct HandPlan
{
    public Revision Expected { get; }
    public HandEntryRequest Entry { get; }
    public OverflowPolicy Overflow { get; }
    public HandPlan(Revision expected, HandEntryRequest entry, OverflowPolicy overflow)
    { Expected=expected; Entry=entry; Overflow=overflow; }
}

public readonly struct HandPreviewInput
{
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public HandEntryRequest Entry { get; }
    public OverflowPolicy Overflow { get; }
    public HandPreviewInput(ScopeRef battle, OwnerRef owner, HandEntryRequest entry, OverflowPolicy overflow)
    { Battle=battle; Owner=owner; Entry=entry; Overflow=overflow; }
}

public readonly struct ReplacementDecision
{
    public int Line { get; }
    public OperationId Original { get; }
    public string? DisplacedInstance { get; }
    public ReplacementDecision(OperationId original, int line, string? displacedInstance)
    { Original=original; Line=line; DisplacedInstance=displacedInstance; }
}

public readonly struct CostUpdate
{
    public Revision Expected { get; }
    public CostModifierSpec Modifier { get; }
    public CostUpdate(Revision expected, CostModifierSpec modifier)
    { Expected=expected; Modifier=modifier; }
}

public readonly struct CostRemoval
{
    public Revision Expected { get; }
    public string LocalId { get; }
    public CostRemoval(Revision expected, string localId)
    { Expected=expected; LocalId=localId; }
}

public readonly struct CardCopyInput
{
    public Revision Expected { get; }
    public string InstanceId { get; }
    public CardZone Destination { get; }
    public CardCopyOptions Options { get; }
    public CardCopyInput(Revision expected, string instanceId, CardZone destination, CardCopyOptions options)
    { Expected=expected; InstanceId=instanceId; Destination=destination; Options=options; }
}

public readonly struct CardTransformInput
{
    public Revision Expected { get; }
    public string InstanceId { get; }
    public string NativeId { get; }
    public CardTransformInput(Revision expected, string instanceId, string nativeId)
    { Expected=expected; InstanceId=instanceId; NativeId=nativeId; }
}

public readonly struct CardMoveInput
{
    public Revision Expected { get; }
    public string InstanceId { get; }
    public CardZone Source { get; }
    public CardMoveInput(Revision expected, string instanceId, CardZone source)
    { Expected=expected; InstanceId=instanceId; Source=source; }
}

public readonly struct OverflowRegistration
{
    public ScopeRef Scope { get; }
    public string LocalId { get; }
    public string SemanticVersion { get; }
    public Func<HandEntryPreview,Result<OverflowPolicy>> Resolve { get; }
    public OverflowRegistration(ScopeRef scope, string localId, string semanticVersion, Func<HandEntryPreview,Result<OverflowPolicy>> resolve)
    { Scope=scope; LocalId=localId; SemanticVersion=semanticVersion; Resolve=resolve; }
}

public readonly struct CardObserver<T>
{
    public HookDeclaration Declaration { get; }
    public Func<FactContext<T>,Result<StepPlan>> Append { get; }
    public CardObserver(HookDeclaration declaration, Func<FactContext<T>,Result<StepPlan>> append)
    { Declaration=declaration; Append=append; }
}

public readonly struct CardEdit<T,TChange>
{
    public HookDeclaration Declaration { get; }
    public Func<TransformContext<T>,Result<TChange>> Transform { get; }
    public CardEdit(HookDeclaration declaration, Func<TransformContext<T>,Result<TChange>> transform)
    { Declaration=declaration; Transform=transform; }
}

public readonly struct AdventureDeckInput
{
    public ScopeRef Adventure { get; }
    public OwnerRef Owner { get; }
    public AdventureDeckInput(ScopeRef adventure, OwnerRef owner)
    { Adventure=adventure; Owner=owner; }
}
