using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Tactics;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;
using Newtonsoft.Json.Linq;

namespace Aura.Combat.Tests;

internal static partial class TacticalChecks
{
    private sealed class TurnSource:ISimulationSource
    {
        internal bool Played,Reverse,Offering,Unknown;
        internal int Energy=2;
        public Result<SimulationCapture> Read(ScopeRef battle,OwnerRef owner,object issuer)
        {
            var units=new[]{
                new VisibleUnit("a","本人真名",VisibleSide.LocalPlayer,41,70,0,true),
                new VisibleUnit("z","同名目标",VisibleSide.Enemy,32,45,0,true)};
            var hand=new List<VisibleHandCard>{
                new("charge",Offering?"Terrias_OfferingTest":"wake","潮声",0,0,true,SimulationTarget.Self),
                new("hit","wave","潮声",2,2,Played&&Energy>=2,SimulationTarget.Selected,legalTargets:new[]{"z"}){RecheckEnergy=true},
                new("sleep","wave","潮声",2,2,false,SimulationTarget.Selected,Unknown?"Unknown":null,legalTargets:new[]{"z"})};
            if(Played)hand.RemoveAt(0);
            if(Reverse)hand.Reverse();
            var empty=new Dictionary<string,float>();
            var rules=new BattleRules(issuer,0,0,1,hand.ToDictionary(c=>c.InstanceId,c=>CardRule.Read(
                c.InstanceId=="charge"?"SetStatus(\"Self\");ChangePower(\"2\");":"Damage(\"5\");",c.Target,false,1,null)),
                units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u.Side!=VisibleSide.Enemy,empty,empty,null)));
            return Result<SimulationCapture>.Success(new SimulationCapture("a",true,Played?Energy:0,7,Played?4:3,hand,units,rules));
        }
    }

    private static void WideTurn(BattleSnapshot sample)
    {
        var opponents=Enumerable.Range(1,4).Select(i=>new VisibleUnit("enemy"+i,"同名敌人",VisibleSide.Enemy,80,80,i,true,
            selectableByCard:true)).ToArray();
        var units=opponents.Prepend(sample.Units.First(u=>u.InstanceId==sample.ActorUnitId)).ToArray();
        var targets=opponents.Select(o=>o.InstanceId).ToArray();
        var hand=Enumerable.Range(1,10).Select(i=>new VisibleHandCard("card"+i,"strike","同名手牌",1,1,true,SimulationTarget.Selected,
            legalTargets:targets)).ToArray();
        var empty=new Dictionary<string,float>();
        var rules=new BattleRules(new object(),0,0,1,hand.ToDictionary(c=>c.InstanceId,c=>CardRule.Read("Damage(\"4\");",c.Target,false,1,null)),
            units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u.Side==VisibleSide.LocalPlayer,empty,empty,null)));
        var state=new BattleSnapshot(sample.Battle,sample.Player,sample.Revision,sample.ActorUnitId,true,6,8,0,hand,units,rules);
        var planner=new TacticalPlanner(new TacticalFrame{State=state},Array.Empty<TacticalRule>());
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        planner.Plan(hand.Select(c=>new AutoCandidate(c.InstanceId,AutoActionKind.PlayCard,c.DefinitionId,c.ChargedPower)),1);
        var first=planner.FirstLine();
        double instant=elapsed.Elapsed.TotalMilliseconds;
        var line=planner.Search(CancellationToken.None);
        double full=elapsed.Elapsed.TotalMilliseconds;
        var choices=planner.ListOptions(line,"",new object());
        Require(choices.Length==40&&choices.Select(c=>c.Title).Distinct().Count()==40&&choices.Count(c=>c.Current)==1&&
            line.Length is >0 and <=6&&line[0].Matches(first[0].Move)&&state.Hand.Count==10&&state.Power==6,
            "a wide board lost choices, changed the displayed step or consumed real resources");
        Console.WriteLine($"Local search (10 cards, 4 targets) first {instant:F2} ms, {line.Length} steps {full:F2} ms");
    }

    private static void GuidanceChecks(string root)
    {
        var scopes=new ScopeCatalog("turn",5,Console.WriteLine);
        var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"state");
        var owner=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var source=new TurnSource();
        var sim=new SimulationService(scopes,source);
        int requests=0;
        using var service=new TacticalService(root,scopes,sim,()=>{requests++;return null;});
        var api=service.Bind(owner);
        var config=Ok(api.Load());
        Require(config.Guidance==AdvisorMode.Manual,"New profiles silently enabled paid analysis.");
        Require(!config.EnablePilot&&!config.PilotWholeBattle&&!config.PilotEndTurn&&config.Trace==DecisionTrace.Off,
            "Pilot, auto-end or tracing enabled by default.");
        config.Advisor=true;config.Chatter=TacticalChatter.Passive;
        Ok(api.Apply(config));
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        var read=Ok(api.Inspect(battle));
        double immediate=elapsed.Elapsed.TotalMilliseconds;
        Require(SpinWait.SpinUntil(()=>{service.Tick();read=Ok(api.Inspect(battle));return read.Route.Length==2;},3000),
            "No free multi-step plan from the actual API.");
        Console.WriteLine($"Local turn test (three cards) first {immediate:F2} ms, two steps {elapsed.Elapsed.TotalMilliseconds:F2} ms");
        var state=Ok(sim.Bind(owner).CaptureBattle(battle,scopes.LocalPlayer));
        WideTurn(state);
        var frame=new TacticalFrame{State=state};
        var planner=new TacticalPlanner(frame,Array.Empty<TacticalRule>());
        planner.Plan(new[]{new AutoCandidate("charge",AutoActionKind.PlayCard,"wake"),new AutoCandidate("end",AutoActionKind.EndTurn,"")},1);
        Require(planner.More("H1",0).Contains("H2@U2")&&!planner.More("H1",0).Contains("H3@U2")&&
            planner.FollowPrefix("H1,H2@U2",out var path,out var after)&&path.Length==2&&after.State.Power==0&&
            after.State.Units.Last().Health==27&&state.Units.Last().Health==32,"Energy gain, targets or isolation failed.");
        Require(planner.FollowPrefix("H1,END",out var ending,out _)&&ending.Length==2&&
            ending[1].Move.Action.Kind==AutoActionKind.EndTurn,"End of turn lost after a legal payment.");
        Require(planner.FollowPrefix("END",out var replaced,out _)&&
            planner.Alternatives(replaced[0]).Single().Action.Id=="charge","The alternatives discarded the local favorite after the selected move changed.");
        foreach(string bad in new[]{"H2@U2","H1,H1","H1,H2@U1","H1,H3@U2","END,H1","H1,H2","H1,H2@U2,H2@U2"})
            Require(!planner.FollowPrefix(bad,out _,out _),"Illegal sequence "+bad);
        DecisionChecks(root,planner);
        Require(!api.SetPilot(battle,read.StateKey,read.PlanVersion,true).IsSuccess&&!Ok(api.Inspect(battle)).Piloting&&
            !api.SetPreference(battle,read.StateKey,read.PlanVersion,"伪造").IsSuccess&&
            !api.ReportProblem(battle,read.StateKey,read.PlanVersion+1,AdviceIssue.Intent,"").IsSuccess,
            "Off-state pilot, fabricated intent or stale feedback accepted.");
        var book=new KnowledgeDirectory(Array.Empty<KnowledgeVolume>(),Array.Empty<string>());
        Investigation Inquiry(bool enabled)=>new(book,planner,Array.Empty<string>(),Array.Empty<string>(),"",Array.Empty<string>(),"",20,enabled);
        var ledger=new AgentChannel.UsageLedger();
        var cancelled=new AgentChannel.UsageLedger.Request(ledger);
        var active=new AgentChannel.UsageLedger.Request(ledger);
        active.Sent(1);cancelled.Sent(1);active.Report(1,22);active.Sent(2);cancelled.Report(1,12);
        Require(ledger.Read()==(3,1,34L),"partial and late usage crossed requests");
        var stalled=Inquiry(true);
        for(int i=0;i<4;i++)stalled.Read("recommend_plan",JObject.FromObject(new{route="H"+(999-i),strategy="试探",marks=""}));
        Require(stalled.FinalOnly&&stalled.Proposal==null&&stalled.Read("battle_read",JObject.FromObject(new{section="hand",page=0})).Contains("上限"),
            "rejected plans did not terminate an unproductive investigation");
        var strategy=Inquiry(true);
        strategy.Read("recommend_plan",JObject.FromObject(new{route="",strategy="观察下一次攻击再决定",marks=""}));
        Require(strategy.FinalOnly&&strategy.Proposal is {Path.Length:0},"a model strategy required tactical execution");
        var reader=Inquiry(true);
        var request=JObject.FromObject(new{route="H1,H2@U2",strategy="留意回能",marks="focus:U2,keep:H3"});
        var blocked=Inquiry(false);
        blocked.Read("recommend_plan",request);
        Require(blocked.Proposal==null&&!PlanProposal.TryRead(planner,"H1","保留","keep:H1",out _)&&
            !PlanProposal.TryRead(planner,"H1","保留","risk:U8",out _),"Unbound proposal or contradictory mark accepted.");
        reader.Read("recommend_plan",request);
        Require(reader.Proposal is {Path.Length:2,Marks.Length:2}&&
            !reader.Read("battle_read",JObject.FromObject(new{section="units",page=0})).Contains("本人真名"),"Advice leaked unit identity or ignored a legal plan.");
        var history=new BattleNotes();
        history.Identify(frame);
        var oldTarget=BattleBrief.Unit(frame,"z");
        var expanded=new TacticalFrame{State=new BattleSnapshot(battle,state.Player,state.Revision,state.ActorUnitId,true,0,7,3,state.Hand,
            state.Units.Append(new VisibleUnit("m","同名目标",VisibleSide.Enemy,40,40,0,true)),state.Boundary)};
        history.Identify(expanded);
        Require(BattleBrief.Unit(expanded,"z")==oldTarget&&BattleBrief.Unit(expanded,"m")!=oldTarget,"Alias collision across board changes.");
        CardPlayReceipt Deferred(CardSettlement settlement)=>new(default,"later","charge",CardPlayStatus.Delayed,
            0,0,0,Array.Empty<string>(),""){Settlement=settlement};
        Require(history.Play(Deferred(CardSettlement.Pending),"潮声","")&&!history.Pending&&
            history.Play(Deferred(CardSettlement.Settled),"潮声","")&&!history.Play(Deferred(CardSettlement.Settled),"潮声",""),
            "A deferred hit froze current actions or was counted twice.");
        for(int i=0;i<550;i++)history.Enter("wake","潮声");
        history.Freeze(frame);
        Require(frame.Brief.Events.Length==512&&frame.Brief.Read("history",0).Contains("截断")&&
            !reader.Read("battle_read",JObject.FromObject(new{section="history",page=0})).Contains("潮声"),"Observation overflow or live mutable tools.");
        Require(read.Route[0].HandInstance=="charge"&&read.Route[1].HandInstance=="hit"&&read.Route[1].RemainingPower==0&&requests==0,
            "No free multi-step plan from the actual API.");
        int notifications=0;
        using(var listen=Ok(api.Observe(()=>notifications++)))
        {
            service.Tick();int initial=notifications;
            Thread.Sleep(165);service.Tick();Thread.Sleep(165);service.Tick();
            Require(notifications<=initial+1,"Idle battle rebuilt the conversation every tick.");
        }
        var alternate=read.Candidates.Single(c=>!c.Current);
        Ok(api.ComparePlan(battle,read.StateKey,read.PlanVersion,alternate));
        Require(SpinWait.SpinUntil(()=>{service.Tick();return Ok(api.Inspect(battle)).Comparison!=null;},3000),"comparison failed");
        var outcome=Ok(api.Inspect(battle));
        Require(outcome.Comparison!.Alternative.Contains("结束")&&outcome.Route[0].HandInstance=="charge"&&requests==0,
            "A preview changed the plan or started a paid request.");
        Ok(api.ForecastPlan(battle,read.StateKey,read.PlanVersion));
        Require(Ok(api.Inspect(battle)).Conversation.Last().Basis.Contains("2．"),"forecast discarded the actual route");
        var brush=(IBattleMarks)api;
        var mark=new BattleMark(BattleAnchor.Hand,"hit",BattleInk.Focus);
        using var old=Ok(brush.Mark(battle,read.StateKey,new[]{mark}));
        using var newer=Ok(brush.Mark(battle,read.StateKey,new[]{new BattleMark(BattleAnchor.Unit,"z",BattleInk.Focus)}));
        old.Dispose();
        Require(!brush.Mark(battle,read.StateKey,new[]{new BattleMark(BattleAnchor.Hand,"sleep",BattleInk.Next,1)}).IsSuccess,
            "A caller supplied its own illegal next action.");
        source.Reverse=true;
        Require(!api.PreferPlan(battle,read.StateKey,read.PlanVersion,outcome.Comparison!).IsSuccess&&
            !api.ForecastPlan(battle,read.StateKey,read.PlanVersion).IsSuccess,"a comparison survived a hand reorder");
        Require(!brush.Mark(battle,read.StateKey,new[]{mark}).IsSuccess,"A stale hand remained paintable.");
        CardPlayReceipt Receipt(CardSettlement status)=>new(default,"play","charge",CardPlayStatus.Accepted,0,0,0,new[]{"first","second"},""){Settlement=status};
        service.ObservePlay(battle,scopes.LocalPlayer,Receipt(CardSettlement.Pending),"wake",null);
        source.Played=true;
        var waiting=Ok(api.Inspect(battle));
        Require(waiting.Route.Length==0&&waiting.Candidates.Length==0&&waiting.Alternatives.Length==0&&
            api.Ask(battle,"下一步？").Error.Code==CoreErrorCode.Conflict,"An in-flight zero-cost action advanced the plan.");
        Ok(api.ConsultLocal(battle,waiting.StateKey,TacticalQuery.Reference,Array.FindIndex(waiting.References,r=>r.HandInstance=="hit")));
        Require(!Ok(api.Inspect(battle)).Conversation.Last().Text.Contains("可以")&&requests==0,"reference suggested a move before settlement");
        service.ObservePlay(battle,scopes.LocalPlayer,Receipt(CardSettlement.Settled),"wake",null);
        elapsed.Restart();
        var next=Ok(api.Inspect(battle));
        Console.WriteLine($"Local turn test continuation {elapsed.Elapsed.TotalMilliseconds:F2} ms, requests {requests}");
        Require(next.Route.First().HandInstance=="hit"&&next.Performance.Contains("沿用计划 1")&&
            next.Recent.Any(x=>x.Contains("2 段")),"Receipt and matching read-back did not advance exactly once.");
        int sin=1;
        service.ReadSkillBar=f=>
        {
            var skill=TacticalService.AddSkill(f,"careercard_27","黑龙啸","消耗全部",0);
            skill.Effect=TacticalEffect.Attack|TacticalEffect.AllEnemies;
            skill.Power=f.State.Power;skill.BaseDamage=sin;
        };
        var before=Ok(api.Inspect(battle));
        sin=60;
        var afterGain=Ok(api.Inspect(battle));
        Require(before.Route.First().HandInstance=="hit"&&afterGain.Route.First().Action.Contains("黑龙啸")&&
            before.PlanVersion!=afterGain.PlanVersion,"a newly decisive skill failed to replace a previously legal attack");
        service.ReadSkillBar=null;
        source.Energy=0;
        var changed=Ok(api.Inspect(battle));
        Require(changed.Route.All(x=>x.HandInstance!="hit")&&changed.StateKey!=next.StateKey,"A price or power change kept an illegal suggestion.");
        source.Unknown=true;
        var unknown=Ok(api.Inspect(battle));
        Require(unknown.Route.Length==0&&unknown.Candidates.Length==0&&unknown.Hint.Contains("未核实")&&
            unknown.References.Any(r=>r.HandInstance=="sleep"&&r.Description.Contains("未核实")),"unknown eligibility forced the end of a turn");
        source.Unknown=false;
        source.Energy=2;Ok(api.Inspect(battle));
        service.ObservePlay(battle,scopes.LocalPlayer,Receipt(CardSettlement.Pending),"wake",null);
        var off=Ok(api.Load());off.Advisor=false;Ok(api.Apply(off));
        service.ObservePlay(battle,scopes.LocalPlayer,Receipt(CardSettlement.Settled),"wake",null);
        var on=Ok(api.Load());on.Advisor=true;Ok(api.Apply(on));
        Require(Ok(api.Inspect(battle)).Route.Length>0,"Re-enabling after a delayed settlement left a permanent payment lock.");
        Ok(api.SetMute(battle,true));
        Require(!brush.Mark(battle,changed.StateKey,new[]{mark}).IsSuccess,"A muted advisor painted a hint.");
        Ok(api.SetMute(battle,false));
        var provider=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        service.Knowledge.Owns=(id,key,career)=>id=="Terrias"&&!career&&key=="Terrias_OfferingTest";
        Ok(service.Knowledge.Bind(provider).Register("1",new[]{
            new TacticalKnowledge("Terrias_OfferingTest","献礼","焚毁手牌",TacticalEffect.BurnOne)}));
        source.Offering=true;source.Reverse=false;source.Played=false;
        var offering=Ok(api.Inspect(battle));
        Require(offering.Route.First().Condition.Contains("焚毁")&&offering.Route[0].Condition.Contains("费"),"No follow-up in the plan.");
        var paid=new CardPlayReceipt(default,"offer-step","charge",CardPlayStatus.Accepted,0,0,0,Array.Empty<string>(),"");
        service.ObservePlay(battle,scopes.LocalPlayer,paid,"Terrias_OfferingTest",null);
        Require(service.HandSuggestion(battle,"different","charge")==null&&service.HandSuggestion(battle,"offer-step","changed")==null,
            "An unrelated selection acquired the paid play's suggestion.");
        var suggested=service.HandSuggestion(battle,"offer-step","charge");
        paid.Settlement=CardSettlement.Settled;
        service.ObservePlay(battle,scopes.LocalPlayer,paid,"Terrias_OfferingTest",null);
        var offered=new[]{"hit","sleep"}.Select(x=>new CombatCardView(x,"wave",scopes.LocalPlayer,CardZone.Hand,0)).ToArray();
        Require(suggested!=null&&offered.Count(suggested)==1&&
            !suggested(new CombatCardView("hit","different",scopes.LocalPlayer,CardZone.Hand,0)),
            "Deferred selection lost the single eligible physical card.");
        Ok(api.SetMute(battle,true));Require(!offered.Any(suggested!),"Choice survived a paused advisor.");
        provider.Close();owner.Close();sim.Close();
    }
}
