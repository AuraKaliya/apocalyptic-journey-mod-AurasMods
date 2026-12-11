using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Careers;
using Aura.Core.Combat.Effects;
using Newtonsoft.Json;

namespace Aura.Stage06.Tests;

public static partial class CombatEffectsContractChecks
{
    private static void OwnerStackDeliveryChecks(TestHost host,CombatEffectsService service,ICombatEffectsApi api,
        ScopeRef scope,Dictionary<string,CombatUnitRef> units)
    {
        var request=new CombatEffectRequest(CombatEffectKind.AddBuff,units["hero"],units["other"],"original-card",3,"buff_test");
        var next=new CombatEffectRequest(CombatEffectKind.AddBuff,units["hero"],units["hero"],"original-card",1,"buff_test");
        int orders=0;
        CareerRuleService.RankOrder? issued=null;
        CareerRuleService.RankOrderResult? received=null;
        host.DeliverOwnerBuff=(r,c)=>
        {
            orders++;
            var order=new CareerRuleService.RankOrder{Id="original-grant",Buff=r.Type,Player="B",Room="room",Seat="battle-seat",
                Members=5,Birth=2,Amount=r.Amount,StackPeriod=30,Action=c.Result.Operation.Value,EventStep=c.Result.Step.Value};
            issued=JsonConvert.DeserializeObject<CareerRuleService.RankOrder>(JsonConvert.SerializeObject(order))!;
            c.OwnerStack=()=>received==null||!CareerRuleService.ValidStackReply(order,received)?null:
                received.Outcome=="Applied"?new OwnerStackReceipt(received.Before,received.After,received.StackAmount):new OwnerStackReceipt(received.Outcome);
        };
        var pending=Take(api.Submit(scope,"owner-grant",new[]{request,next}));
        var replay=Take(api.Submit(scope,"owner-grant",new[]{request,next}));
        Check(!pending.Complete&&!replay.Complete&&pending.Operation.Equals(replay.Operation)&&orders==1&&
            Take(api.GetActionReceipt(scope,pending.Operation)).Segments.Count==0&&host.Hero.Buffs.Count==0,"submission alone applied an owner buff or advanced the sequence");
        var cmd=issued!;
        received=new CareerRuleService.RankOrderResult{Id=cmd.Id,Action=cmd.Action,EventStep=cmd.EventStep,Player=cmd.Player,Room=cmd.Room,
            Seat=cmd.Seat,Birth=cmd.Birth,Members=cmd.Members,Outcome="Applied",Before=29,After=2};
        Check(!CareerRuleService.ConfirmOwnerStack(cmd,received,null)&&!CareerRuleService.ValidStackReply(cmd,received),
            "absolute synchronized values were accepted without the registered owner's actual callback");
        var gain=new CareerStackGain(29,3,30);
        Check(CareerRuleService.ConfirmOwnerStack(cmd,received,gain)&&gain.Cycles==1&&gain.Remainder==2,"owner's unbounded gain failed to wrap");
        received=JsonConvert.DeserializeObject<CareerRuleService.RankOrderResult>(JsonConvert.SerializeObject(received))!;
        received.Birth++;service.FlushFacts();
        Check(!Take(api.GetActionReceipt(scope,pending.Operation)).Complete&&orders==1,"a replacement body advanced the original");
        received.Birth=cmd.Birth;received.EventStep="other-step";service.FlushFacts();
        Check(!Take(api.GetActionReceipt(scope,pending.Operation)).Complete,"another effect's result settled this grant");
        received.EventStep=cmd.EventStep;service.FlushFacts();service.FlushFacts();
        var completed=Take(api.GetActionReceipt(scope,pending.Operation));
        var proof=completed.Segments.First();
        Check(completed.Complete&&completed.Segments.Count==2&&proof.BuffBefore==29&&proof.BuffAfter==2&&proof.Applied==3&&
            proof.Outcome==CombatOutcome.Applied&&host.Other.Buffs.Count==0&&host.Hero.Buffs["buff_test"]==1&&orders==1,
            "the owner result lost its actual counts, rewrote its mirror or advanced the later segment twice");
        received=null;
        var uncertain=Take(api.Submit(scope,"uncertain-owner",new[]{request}));
        cmd=issued!;
        received=new CareerRuleService.RankOrderResult{Id=cmd.Id,Action=cmd.Action,EventStep=cmd.EventStep,Player=cmd.Player,Room=cmd.Room,
            Seat=cmd.Seat,Members=cmd.Members,Birth=cmd.Birth,Outcome="NeedsReconciliation"};
        service.FlushFacts();
        var stopped=Take(api.GetActionReceipt(scope,uncertain.Operation));
        Check(!stopped.Complete&&stopped.Segments.Single().Outcome==CombatOutcome.Uncertain&&orders==2,"an unverified side effect was silently committed or repeated");
        long now=0;
        service.StackClock=()=>now;
        received=null;
        var silent=Take(api.Submit(scope,"silent-owner",new[]{request,next}));
        cmd=issued!;
        now=31*System.Diagnostics.Stopwatch.Frequency;service.FlushFacts();
        var expired=Take(api.GetActionReceipt(scope,silent.Operation));
        Check(!expired.Complete&&expired.Segments.Single().Outcome==CombatOutcome.Uncertain&&host.Hero.Buffs["buff_test"]==1,
            "missing owner receipt held the action indefinitely or advanced a dependent segment");
        Take(api.Submit(scope,"silent-owner",new[]{request,next}));
        received=new CareerRuleService.RankOrderResult{Id=cmd.Id,Action=cmd.Action,EventStep=cmd.EventStep,Player=cmd.Player,Room=cmd.Room,
            Seat=cmd.Seat,Members=cmd.Members,Birth=cmd.Birth,Outcome="Applied",Before=29,After=2};
        Check(CareerRuleService.ConfirmOwnerStack(cmd,received,new CareerStackGain(29,3,30)),"late owner evidence invalid");
        now+=2*System.Diagnostics.Stopwatch.Frequency;service.FlushFacts();service.FlushFacts();
        var late=Take(api.GetActionReceipt(scope,silent.Operation));
        Check(!late.Complete&&late.Segments.Single().Outcome==CombatOutcome.Applied&&late.Segments[0].BuffAfter==2&&
            orders==3&&host.Hero.Buffs["buff_test"]==1,"late proof duplicated the native grant, its continuation, or an omitted later segment");
        service.StackClock=System.Diagnostics.Stopwatch.GetTimestamp;
        host.DeliverOwnerBuff=null;
        host.Hero.Buffs.Clear();
    }
}
