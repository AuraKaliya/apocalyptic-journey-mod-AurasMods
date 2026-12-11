using System;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Cards;

internal sealed partial class NativeCombatCards
{
    internal CardItem? BlueprintHand(string physical)=>ControlById(physical);
    internal CardZone MoveBlueprintHand(string physical,CardItem hand,DataConfig data,bool burn)
    {
        if(!ReferenceEquals(ControlById(physical),hand)||!ReferenceEquals(hand.dataConfig,data)||Read(world.Player).Find(physical)?.Zone!=CardZone.Hand)
            throw new InvalidOperationException("原手牌控件或卡区已变化。");
        if(burn)
        {
            if(!BurnEncounterHand(physical,data,true))throw new InvalidOperationException("焚毁后未核到该物理牌的最终去向。");
        }
        else hand.InternalThrow();
        var actual=Read(world.Player).Find(physical);
        if(actual==null||actual.Zone==CardZone.Hand)throw new InvalidOperationException("本次原生移区的实际终点不明确。");
        return actual.Zone;
    }
    private sealed class DelayedBlueprint
    {
        internal readonly CombatCardService.PlayAttempt Paid;
        internal readonly IScriptExecutor Script;
        internal bool Taken;
        internal DelayedBlueprint(CombatCardService.PlayAttempt paid, IScriptExecutor script) { Paid=paid; Script=script; }
    }
    private DelayedBlueprint? originalDelayed;
    internal bool IsBlueprintUse(CardItem? item,IScriptExecutor script)
    {
        var current=CombatCardService.CurrentPlayId;
        if(current==null||CombatCardService.CurrentEffectStep==null)return false;
        if (originalDelayed is { Taken:false } late && late.Paid.Play==current && late.Paid.Paid &&
            ReferenceEquals(late.Script,script))
        { late.Taken=true; return true; }
        return item!=null && Active(item)?.Play is {Paid:true} original && original.Play==current &&
            ReferenceEquals(item.scriptExecutor,script) && original.Cost.InstanceId==ControlId(item);
    }
    private void BlueprintDelay(CombatCardService.PlayAttempt paid,IScriptExecutor script,Action action)
    {
        var previous=originalDelayed;
        originalDelayed=new DelayedBlueprint(paid,script);
        try { action(); } finally { originalDelayed=previous; }
    }
}

internal sealed partial class CombatCardService
{
    internal bool AcceptedBlueprintStep(ScopeRef scope,string player,string card,string play,int step)
    {
        var owner=new OwnerRef(OwnerKind.Player,player);
        return publicRows.TryGetValue((scope,Identity(owner,play)),out var original)&&original.Definition==card&&
            original.SuccessfulEffectSteps.Contains(step);
    }
    internal OperationId TakeBlueprintCard(ScopeRef scope,string activation,int step,string card,CardZone source)
    {
        var battle=Context(host,scope,Player);
        if(!battle.IsSuccess)throw new InvalidOperationException(battle.Error.Message);
        var board=Read(battle.Value);
        if(board.Find(card)?.Zone!=source)throw new InvalidOperationException("原物理卡已离开选定牌区。");
        var request=new HandEntryRequest(HandEntryKind.Take,card,source:source);
        var operation=new OperationId("work/"+activation+"/"+step);
        var policy=Effective(battle.Value,board,operation,request,new OverflowPolicy());
        if(!policy.IsSuccess)throw new InvalidOperationException(policy.Error.Message);
        if(board.Vacancies==0 && NeedsIssuer(policy.Value))
            throw new InvalidOperationException("蓝图入手需要明确的替换目标。");
        var applied=ExecuteLine(battle.Value,board,operation,0,request,policy.Value);
        battle.Value.Entries[operation]=new HandEntryReceipt(operation,new[]{applied});
        Diag.For(Log, "work.card-entry")?.Write(
            ("operation", operation), ("card", card), ("from", source),
            ("result", applied.Outcome), ("destination", applied.Destination));
        if(applied.Outcome is HandOutcome.Rejected or HandOutcome.Cancelled or HandOutcome.NeedsReconciliation)
            throw new InvalidOperationException(applied.Reason);
        return operation;
    }
    internal HandEntryLine BlueprintArrival(ScopeRef scope,OperationId operation,string card)
    {
        var battle=Context(host,scope,Player);
        if(!battle.IsSuccess)throw new InvalidOperationException(battle.Error.Message);
        if(!battle.Value.Entries.TryGetValue(operation,out var receipt)||receipt.Lines.Count!=1||receipt.Lines[0].InstanceId!=card)
            throw new InvalidOperationException("该操作的原实牌移区回执不可核。");
        return receipt.Lines[0];
    }
    internal void ReleaseBlueprintWait(ScopeRef scope,OperationId operation,string card)
    {
        if(!battles.TryGetValue(scope,out var b)||!b.Entries.TryGetValue(operation,out var receipt)||receipt.Lines.Count!=1)return;
        var row=receipt.Lines[0];
        if(row.InstanceId!=card||row.Outcome!=HandOutcome.Waiting)return;
        b.Waiting.RemoveAll(w=>w.Operation.Equals(operation)&&w.Line==0);
        ReplaceLine(b,operation,0,new HandEntryLine(card,row.NativeId,row.Source,row.Source,HandOutcome.Cancelled,"原蓝图执行阶段已结束。"));
    }
}
