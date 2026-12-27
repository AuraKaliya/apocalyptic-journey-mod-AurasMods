using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;

namespace Aura.Combat.Tests;

public static partial class CombatCardContractChecks
{
    private static void PartyReturnChecks(string root)
    {
        var f=new Fixture(Path.Combine(root,"party-draw-return"));
        f.Game.Add("one",CardZone.DrawPile);f.Game.Add("two",CardZone.DrawPile);
        var draw=f.Enter(new HandEntryRequest(HandEntryKind.Draw,count:2),new OverflowPolicy());
        var arrivals=draw.Lines.Select(line=>
        {
            f.Game.Board.Find(line.InstanceId!)!.Zone=CardZone.Hand;
            return f.World.RegisteredHand(line.InstanceId!,"sample")!;
        }).ToArray();
        Assert(draw.Lines.Count==2&&!f.World.HandEntryReturned(f.Battle,draw.Operation),"registering both physical rows released the draw");
        var latest=arrivals[1];
        f.World.Entered(latest.Fact.InstanceId,"sample",latest);
        f.World.Entered(latest.Fact.InstanceId,"sample",latest);
        Assert(!f.World.HandEntryReturned(f.Battle,draw.Operation),"a nested return released the unfinished original");
        f.World.Entered(arrivals[0].Fact.InstanceId,"sample",arrivals[0]);
        Assert(f.World.HandEntryReturned(f.Battle,draw.Operation),"both original creations returned but the next phrase is still blocked");
        var overflow=f.Enter(new HandEntryRequest(HandEntryKind.Draw),new OverflowPolicy());
        Assert(f.World.HandEntryReturned(f.Battle,overflow.Operation),"a checked final draw disposition waited for a nonexistent presentation");

        var seq=new CareerRuleService.PartySequence{View=new CareerRuleService.SequenceView(),
            Draws=new[]{0,2,2,0},Members=new[]{"solo"}};
        seq.Seek(0);
        Assert(!seq.BeginDraw(0)&&seq.BeginDraw(1)&&!seq.BeginDraw(1)&&!seq.BeginDraw(2),"duplicate or out-of-order start accepted");
        seq.Returned(1,"peer");Assert(seq.View.Gate==1,"an unrelated peer completed a single-player draw");
        seq.Returned(1,"solo");Assert(seq.View.Gate==2&&seq.BeginDraw(2),"original single-player receipt failed to release the next draw");
        seq.View.Failure="ended";seq.Returned(2,"solo");Assert(seq.View.Gate==2,"a closed sequence advanced after exit");
        var receipts=new CareerRuleService.SequenceWait();
        long second=System.Diagnostics.Stopwatch.Frequency;
        Assert(receipts.Check(-1,0)==CareerRuleService.WaitDecision.Await&&receipts.Check(-1,5*second)==CareerRuleService.WaitDecision.Refresh&&
            receipts.Check(-1,90*second)==CareerRuleService.WaitDecision.Uncertain,"missing original host admission was treated as success or waited indefinitely");
        Assert(receipts.Check(1,95*second)==CareerRuleService.WaitDecision.Await&&receipts.Check(1,185*second)==CareerRuleService.WaitDecision.Uncertain,
            "an original draw acknowledgement did not get its own bounded reconciliation period");

        CheckTimelockedReturns(root,false);
        CheckTimelockedReturns(root,true);
        CheckTimedGrantRecovery(root);
    }
    private static void CheckTimedGrantRecovery(string root)
    {
        var f=new Fixture(Path.Combine(root,"timelock-grant-recovery"));
        f.Game.Add("held",CardZone.Hand,1,"sample","Instant");
        f.Game.HoldDelay=true;f.Game.NativeAdventure=true;
        f.World.CaptureCompanionSource=(_,_,_,_,_)=>(new string('1',64),true);
        f.World.CaptureCompanionGrant=(_,_,_,step)=>step==1?null:new string('b',64);
        f.Q("held");f.Game.Play("held",null);
        var paid=f.Game.Pending!;
        var slot=NativeCombatCards.BindTimelock(()=>true,()=>
        {
            var previous=f.World.StartEffect(paid);
            f.World.Resolved(paid);f.World.EndEffect(previous);
            paid.PendingEffects--;f.World.Settle(paid);
        },()=>f.World.ReplayTimedGrant(paid,()=>{}),()=>throw new InvalidOperationException());
        slot();
        Assert(paid.CompanionGrants==null,"A missing original role granted a card.");
        slot();
        Assert(paid.PendingEffects==0&&paid.CompanionGrants?.Count==1&&paid.CompanionGrants.ContainsKey(2),
            "An unavailable first role prevented an independent second grant.");
    }
    private static void CheckTimelockedReturns(string root,bool failLast)
    {
        var f=new Fixture(Path.Combine(root,"timelock-returns-"+failLast));
        f.Game.Add("held",CardZone.Hand,1,"sample","Instant");
        f.Game.Add("witness",CardZone.Hand);
        f.Game.HoldDelay=true;f.Game.DelayedUses=2;f.Game.NativeAdventure=true;
        var grantSteps=new List<int>();
        string career=new string('a',64);
        f.World.CaptureCompanionSource=(_,_,_,_,_)=>(new string('1',64),true);
        f.World.CaptureCompanionGrant=(_,_,play,step)=>
        {
            Assert(CombatCardService.CurrentPlayId==play,"Grant escaped its original payment.");
            grantSteps.Add(step);return career;
        };
        var api=f.Reg.BindRules(f.A);
        var events=new List<string>();
        f.World.NativeActionResolved+=(_,_,_,_,_,_,_)=>events.Add("resolved");
        f.World.TargetedEffectResolved+=(_,_,_,_,_)=>events.Add("step");
        var quote=f.Q("held");
        Take(api.Register(new BusinessRule<CombatCardFact>(new HookDeclaration("timelock",f.Battle,"original","1"),
            CombatCardPoints.EnteredHand,e=>
            {
                var action=f.Api.PlayCard(e.Staging,new CardPlayRequest(quote));
                return action.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(action.Error);
            },new RulePolicy(1,consume:RuleConsumption.OnConfirmation,confirmAt:RuleMilestone.Resolved))));
        Take(api.Register(new BusinessRule<CardPlayReceipt>(new HookDeclaration("watchSettlement",f.Battle,"settlement","1"),
            CombatCardPoints.PlaySettled,_=>{events.Add("settled");return Result<Unit>.Success(Unit.Value);})));
        f.World.Entered("witness","sample");
        var paid=f.Game.Pending!;
        var waiting=Take(api.Read(f.Battle)).Single(s=>s.WaitingFor==RuleMilestone.Resolved);
        RuleStatus State()=>Take(api.Read(f.Battle,waiting.Cause.Parent)).Single(s=>s.Rule==waiting.Rule);
        void StillWaiting(string point)
        {
            Assert(!events.Contains("resolved")&&!events.Contains("settled")&&State().WaitingFor==RuleMilestone.Resolved&&
                Take(f.Api.GetPlay(f.Battle,f.Player,paid.Operation)).Settlement==CardSettlement.Pending,point);
        }
        Assert(paid.PendingEffects==2,"fixture did not retain both original native time-lock entries");
        Assert(grantSteps.Count==0&&paid.CompanionGrants==null,"The paid card froze the career before a delayed use.");
        career=new string('b',64);
        var previous=f.World.StartEffect(paid);
        f.World.Resolved(paid);
        f.World.Resolved(paid);f.World.EndEffect(previous);paid.PendingEffects--;f.World.Settle(paid);
        var first=Take(f.Api.GetPublishedPlays(f.Battle)).Single(row=>row.PlayId==paid.Play).CompanionGrants;
        Assert(grantSteps.SequenceEqual(new[]{1})&&first?.Count==1&&first[1]==career,"One delayed return generated duplicate or stale grants.");
        career=new string('c',64);
        StillWaiting("the first native UseScript released the whole card or its rule");
        Assert(events.SequenceEqual(new[]{"step"}),"the first original step should return independently");

        previous=f.World.StartEffect(paid);
        string step=CombatCardService.CurrentEffectStep!;
        // The fixture owns a simulated hand instead of a Unity executor. Bind the first hold at its already observed payment.
        var ctor=typeof(CombatCardService.CardEffectHold).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single();
        object executor=null!; // The same identity token on both calls suffices for this simulated card.
        paid.Continuations[step]=1;
        var outer=(CombatCardService.CardEffectHold)ctor.Invoke(new object[]{f.World,paid,step,2,executor});
        f.World.Resolved(paid);f.World.EndEffect(previous);
        var secondPayment=paid.CompanionGrants;
        Assert(grantSteps.SequenceEqual(new[]{1,2})&&secondPayment?.Count==2&&secondPayment[2]==career&&first!.Count==1&&
            CombatCardService.ValidGrantSteps(secondPayment,new[]{1,2})&&!CombatCardService.ValidGrantSteps(secondPayment,new[]{1})&&
            CombatCardService.PreservesGrants(first,secondPayment,new[]{1})&&!CombatCardService.PreservesGrants(first,secondPayment,new[]{1,2})&&
            !CombatCardService.PreservesGrants(first,new Dictionary<int,string>{{1,career}},new[]{1})&&
            !CombatCardService.PreservesGrants(first,null,new[]{1}),"A successful step lost or rewrote another step's role receipt.");
        var nested=typeof(CombatCardService).GetMethod("HoldOriginalEffect",BindingFlags.Instance|BindingFlags.NonPublic)!;
        CombatCardService.CardEffectHold? inner=null;
        outer.Run(()=>
        {
            Assert(CombatCardService.CurrentEffectStep==step&&CombatCardService.CurrentPlayId==paid.Play,"resumed under another card");
            inner=(CombatCardService.CardEffectHold?)nested.Invoke(f.World,new object[]{f.Battle,f.Player,executor,"sample"});
        });
        Assert(inner!=null&&CombatCardService.CurrentEffectStep==previous.step,"the nested effect escaped its original execution window");
        outer.Return();outer.Return();
        StillWaiting("returning the replay released its nested effect");
        if(failLast)
        {
            paid.PendingEffects--;f.World.Settle(paid);
            StillWaiting("the last native slot released an unfinished managed write");
            inner!.Return("original grant uncertain");inner.Return();f.World.Settle(paid);
            Assert(events.SequenceEqual(new[]{"step"})&&State().Progress==RuleProgress.NeedsReconciliation&&
                Take(f.Api.GetPlay(f.Battle,f.Player,paid.Operation)).Settlement==CardSettlement.NeedsReconciliation,
                "an uncertain final return granted an action reward or confirmed its rule");
        }
        else
        {
            inner!.Return();inner.Return();f.World.Settle(paid);
            StillWaiting("the final managed hold released the card before the last native time-lock slot returned");
            paid.PendingEffects--;f.World.Settle(paid);f.World.Settle(paid);
            Assert(events.SequenceEqual(new[]{"step","step","resolved","settled"})&&State().Consumed==1&&State().Progress==RuleProgress.Committed&&
                Take(f.Api.GetPlay(f.Battle,f.Player,paid.Operation)).Settlement==CardSettlement.Settled,
                "the original action and its resolved rule did not complete exactly once after both clocks");
            int firstSlots=0,replays=0;bool live=true;
            var replay=NativeCombatCards.BindTimelock(()=>live,()=>firstSlots++,
                ()=>f.World.ReplayTimedGrant(paid,()=>replays++),()=>throw new InvalidOperationException("Released a settled original twice."));
            int resolved=events.Count(x=>x=="resolved");
            replay();replay();live=false;replay();
            Assert(firstSlots==1&&replays==1&&paid.PendingEffects==0&&grantSteps.SequenceEqual(new[]{1,2,3})&&
                events.Count(x=>x=="resolved")==resolved&&CombatCardService.CurrentEffectStep==previous.step&&
                Take(f.Api.GetPublishedPlays(f.Battle)).Single(row=>row.PlayId==paid.Play).CompanionGrants?.Count==3,
                "An intentional native repeat failed to grant a separate card or settled twice.");
        }
    }
}
