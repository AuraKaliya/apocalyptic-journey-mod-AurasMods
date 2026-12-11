using System;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Api.Capabilities;

public enum CardSignalKind { DrawScriptInvoked, UseScriptInvoked, DropScriptInvoked, CostPaid, PlayAccepted, ZoneChanged }

/// <summary>只读本地事实。脚本进入不保证成功，早期建牌可能只有定义身份。扣费为本次已观察到的能量差。
/// ZoneChanged 比较相邻观察，空位置表示该次未见，不能推断焚毁。序号仅在本场观察范围内有效。</summary>
public sealed class CardSignal
{
    public CardSignalKind Kind { get; }
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public long Sequence { get; }
    public string? InstanceId { get; }
    public string NativeId { get; }
    public string? PlayId { get; }
    public int? Debit { get; }
    public CardZone? Previous { get; }
    public CardZone? Current { get; }
    internal CardSignal(CardSignalKind kind,ScopeRef battle,OwnerRef owner,long sequence,string? instance,string definition,
        string? play=null,int? debit=null,CardZone? previous=null,CardZone? current=null)
    { Kind=kind; Battle=battle; Owner=owner; Sequence=sequence; InstanceId=instance; NativeId=definition;
      PlayId=play; Debit=debit; Previous=previous; Current=current; }
}

public readonly struct CardWatch
{
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public Action<CardSignal> Receive { get; }
    public CardWatch(ScopeRef battle,OwnerRef owner,Action<CardSignal> receive)
    { Battle=battle; Owner=owner; Receive=receive; }
}
