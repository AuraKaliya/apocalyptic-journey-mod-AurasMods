using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Records;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Tactics;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;
using Newtonsoft.Json.Linq;

namespace Aura.Combat.Tests;

internal static class BattleRuleChecks
{
    private static void Check(bool ok,string message)
    {if(!ok)throw new InvalidOperationException(message);}
    private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);
    private sealed class Source:ISimulationSource
    {
        internal string Script="";
        internal string Follow="";
        internal bool Trigger;
        internal int NextUses=1,Extra;
        internal int? SeatCap;
        internal Func<string,int>? StatusLimit;
        internal int FoeHp=60;
        internal SimulationTarget Target=SimulationTarget.Self;
        public Result<SimulationCapture> Read(ScopeRef battle,OwnerRef owner,object issuer)
        {
            var units=new[]{
                new VisibleUnit("me","本人",VisibleSide.LocalPlayer,18,60,4,true),
                new VisibleUnit("partner","队友",VisibleSide.Ally,17,70,3,true),
                new VisibleUnit("a","敌人甲",VisibleSide.Enemy,FoeHp,60,0,true),
                new VisibleUnit("b","敌人乙",VisibleSide.Enemy,50,60,2,true),
                new VisibleUnit("dead","离场",VisibleSide.Enemy,0,60,0,false)};
            var cards=new[]{new VisibleHandCard("first","card","第一张",1,1,true,Target),
                new VisibleHandCard("second","second","后续",2,1,false,SimulationTarget.Selected){RecheckEnergy=true},
                new VisibleHandCard("denied","denied","不可使用",2,1,false,SimulationTarget.Selected)};
            var empty=new Dictionary<string,float>();
            var factors=units.ToDictionary(x=>x.InstanceId,x=>new UnitRule(x.Side!=VisibleSide.Enemy,empty,empty,null,
                x.InstanceId=="me"&&Trigger?new[]{new AttackCompletion("extra",2,true)}:null));
            var work=new BlueprintBattleFacts(3,true,1,1,new[]{"b","a"},new[]{"me","partner"},dotIgnoresShield:true);
            var rules=new BattleRules(issuer,0,0,1,cards.ToDictionary(c=>c.InstanceId,c=>
                CardRule.Read(c.InstanceId=="first"?Script:Follow,c.Target,false,NextUses+(c.InstanceId=="second"?Extra:0),null,statusLimit:StatusLimit)
                    .Subsequent(1+(c.InstanceId=="second"?Extra:0))),factors,NextUses,work,SeatCap);
            return Result<SimulationCapture>.Success(new SimulationCapture("me",true,1,5,4,cards,units,rules));
        }
    }

    internal static void Run(string root)
    {
        var corpus=JArray.Parse(File.ReadAllText(Path.Combine(root,"Corpus.json")));
        var statuses=corpus.Where(c=>c.Value<string>("Kind")=="Buff").ToDictionary(c=>c.Value<string>("Key")!);
        int Limit(string key)=>statuses.TryGetValue(key,out var row)&&int.TryParse(row.Value<string>("Limit"),out int cap)?cap:0;
        string Label(string id)=>statuses.TryGetValue(id,out var row)?row.Value<string>("Name")!:"";
        foreach(var group in corpus.GroupBy(x=>(x.Value<string>("Key")!.StartsWith("Terrias_",StringComparison.Ordinal)?"Terrias ":"Game ")+x.Value<string>("Kind")))
        {
            int covered=0;
            foreach(var row in group)
            {
                var text=VisibleKnowledge.Plain(row.Value<string>("Description"),Label);
                Check(!text.Contains("{")&&!text.Contains("}")&&!text.Contains("Terrias_")&&!text.Contains("buff_")
                    &&!text.Contains("<")&&text.Length<=600,"Invalid knowledge entry "+row.Value<string>("Key"));
                if(!string.IsNullOrWhiteSpace(row.Value<string>("Name"))&&text.Length>0)covered++;
            }
            Console.WriteLine($"{group.Key} descriptions {covered}/{group.Count()}");
            Check(covered==group.Count()&&covered>40,"Incomplete table "+group.Key);
        }
        var values=VisibleKnowledge.Numbers(k=>k switch{"DesVal1"=>"<color=white>7</color>","DesVal2"=>"user-secret","DesVal3"=>"2*3",_=>null});
        Check(VisibleKnowledge.Plain("{0} {1} {2} {buff_burn} {Unknown}",Label,values)=="7 牌面数值 2*3 【灼烧】 相关效果",
            "Numeric slot ordering or disclosure of a private value.");
        var originals=corpus.Where(c=>(string?)c["Kind"]=="Card"&&!(c.Value<string>("Key")??"").StartsWith("Terrias_",StringComparison.Ordinal)).ToArray();
        string Read(string key)=>originals.First(c=>c.Value<string>("Key")==key).Value<string>("Script")??throw new InvalidOperationException(key);
        var timer=statuses["buff_timelock"].Value<string>("Applied")!;
        Check(StatusMath.DeferredQueue("buff_timelock",Limit("buff_timelock"),timer)&&
            !StatusMath.DeferredQueue("buff_timelock",999,timer+"Apply();")&&
            !StatusMath.DeferredQueue("other",999,timer),"Unknown status escaped the native effect boundary.");
        foreach(var entry in new[]{("careercard_1",1),("timekeeper_18",2)})
            Check(Aura.Core.Combat.Cards.NativeCombatCards.RetrievalLimit(entry.Item1,Read(entry.Item1))==entry.Item2&&
                Aura.Core.Combat.Cards.NativeCombatCards.IsRetrieval(Read(entry.Item1)),"Native retrieval signature changed "+entry.Item1);
        var programs=originals.Select(c=>c.Value<string>("Script")).Where(s=>!string.IsNullOrWhiteSpace(s))
            .Select(script=>CardRule.Read(script!,SimulationTarget.Self,false,1,null,statusLimit:Limit)).ToArray();
        int complete=programs.Count(r=>r.Gap==null),direct=programs.Count(r=>r.Gap!=null&&r.Forecast!=null);
        Console.WriteLine($"Native table rows {originals.Length}, nonempty scripts {programs.Length}, fully parsed bodies {complete}, direct-only bodies {direct}");
        Check(complete>=35&&direct>0,"Unexpected loss of verified script coverage.");
        Check(programs.Length>300,"Missing native corpus.");
        var scopes=new ScopeCatalog("battle-program",5,Console.WriteLine);
        var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"example");
        var access=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var source=new Source{StatusLimit=Limit};
        var simulation=new SimulationService(scopes,source);
        var api=simulation.Bind(access);
        BattleSnapshot Capture(string script,SimulationTarget target=SimulationTarget.Self)
        {
            source.Script=script;source.Target=target;
            return Ok(api.CaptureBattle(battle,scopes.LocalPlayer));
        }
        static VisibleUnit Unit(BattleSnapshot state,string id)=>state.Units.Single(u=>u.InstanceId==id);
        SimulationStep Play(string script,SimulationTarget target=SimulationTarget.Self)
        {
            var initial=Capture(script,target);
            var handle=Ok(api.CreateSimulation(initial));
            var step=Ok(api.StepSimulation(handle,Ok(api.ListCandidates(handle)).First(),Array.Empty<string>()));
            Ok(api.CloseSimulation(handle));
            Check(step.FirstGap==null,step.FirstGap?.Reason??"");
            return step;
        }
        source.Trigger=true;
        var all=Play(Read("card_4")).Snapshot;
        Check(Unit(all,"a").Health==52&&Unit(all,"b").Health==44&&Unit(all,"partner").Health==17,
            "Group damage or AttackDone fired per hit instead of once per call.");
        source.Trigger=false;
        var ignite=Play(Read("burningcard_1")).Snapshot;
        Check(StatusMath.Level(Unit(ignite,"a"),"buff_burn")==2&&StatusMath.Level(Unit(ignite,"b"),"buff_burn")==2&&
            Unit(ignite,"a").Health==56,"Multi-target burn did not precede damage.");
        var multiple=Play(Read("card_15"),SimulationTarget.Selected);
        Check(Unit(multiple.Snapshot,"a").Health==42&&multiple.Snapshot.DiscardCount==5,"Six attacks consumed more than one card.");
        TacticalPlanner Plan(string script,SimulationTarget target,int depth=3)
        {
            var state=Capture(script,target);
            var frame=new TacticalFrame{State=state};
            var planner=new TacticalPlanner(frame,Array.Empty<TacticalRule>());
            planner.Plan(new[]{new AutoCandidate("first",AutoActionKind.PlayCard,"card",1)},depth);
            return planner;
        }
        foreach(string combo in new[]{"healcard_6","shadowcard_15"})
        {
            var mixed=Plan(Read(combo),SimulationTarget.Selected);
            Check(mixed.Choices.Count==2&&mixed.Choices.All(m=>m.Amount(TacticalEffect.Attack)==10&&
                m.Amount(combo=="healcard_6"?TacticalEffect.Heal:TacticalEffect.Shield)==10),"Wrong mixed recipient "+combo);
        }
        Check(Plan(Read("card_15"),SimulationTarget.Selected).Choices.First().Amount(TacticalEffect.Attack)==18,"Multi-hit base amount.");
        Check(!Plan("SetStatus(\"Self\");ChangePower(\"1\");",SimulationTarget.Self).Choices.Single().Has(TacticalEffect.Attack),
            "Energy-only card classified as an attack.");
        var random=Plan(Read("timekeeper_9"),SimulationTarget.RandomEnemy);
        Check(random.Forecasts.Single().Contains("8 条路径")&&random.Choices.Single().Score==
            Plan(Read("timekeeper_9"),SimulationTarget.RandomEnemy,0).Choices.Single().Score,"Random alternatives must not earn guaranteed damage.");
        Check(random.PrivateTrials.All(x=>!x.Contains("敌人甲")&&!x.Contains("队友")),"Private identities in trials.");
        Check(!Plan(Read("card_4"),SimulationTarget.Self).PrivateTrials.First().Contains("→"),"Implicit self target for group attack.");
        foreach(string key in new[]{"elementscard_7","elementscard_8"})
            Check(TacticalPlanner.SelectedPurpose(CardRule.Read(Read(key),SimulationTarget.Selected,false,1,null,statusLimit:Limit).Effects,
                id=>CareerBuffPolarity.Negative)==AutoTargetUse.Offence,"Missing mixed status risk "+key);
        var parallel=Capture(Read("card_1"),SimulationTarget.Selected);
        var original=(BattleRules)parallel.Boundary;
        var cards=new[]{parallel.Hand[0],new VisibleHandCard("second","card","第一张",1,1,true,SimulationTarget.Selected)};
        var duplicate=new BattleRules(simulation,0,0,1,new Dictionary<string,CardRule>{
            {"first",original.Cards["first"]},{"second",CardRule.Read(Read("card_1"),SimulationTarget.Selected,false,1,"有附魔")}},original.Units);
        var distinct=new TacticalFrame{State=new BattleSnapshot(battle,scopes.LocalPlayer,parallel.Revision,"me",true,1,0,0,cards,parallel.Units,duplicate)};
        var guarded=new TacticalPlanner(distinct,new[]{new TacticalRule{Name="禁止护盾",Subject=TacticalSubject.Shield,Weight=TacticalWeight.Forbid}});
        guarded.Plan(cards.Select(c=>new AutoCandidate(c.InstanceId,AutoActionKind.PlayCard,c.DefinitionId,1)),1);
        Check(guarded.Choices.Count==2&&guarded.Choices.All(m=>m.Action.Id=="first")&&guarded.Blocked.Count==2,
            "An enchanted instance inherited another copy's known effects.");
        Check(TacticalPlanner.SelectedPurpose(CardRule.Read(Read("burningcard_3"),SimulationTarget.Selected,false,1,null).Effects,
            id=>CareerBuffPolarity.Negative)==AutoTargetUse.Offence,"Burning an ally.");
        Check(TacticalPlanner.SelectedPurpose(CardRule.Read(Read("nocard_9"),SimulationTarget.Selected,false,1,null).Effects,
            id=>CareerBuffPolarity.Positive)==AutoTargetUse.Support,"Reviving an enemy.");
        var delayed=CardRule.Read(Read("timekeeper_11"),SimulationTarget.Self,false,1,CardRule.Deferred);
        Check(delayed.Gap==CardRule.Deferred&&delayed.Forecast==null,"Instant card showed delayed energy immediately.");
        var bleed=Capture(Read("blood_1"));
        var stop=Ok(api.ExploreBattle(bleed,3,32)).Single().Result;
        Check(stop.FirstGap!=null&&ReferenceEquals(stop.Snapshot,bleed)&&stop.Estimate?.Changes.Count(x=>x.Field=="Buff/buff_bleeding"&&x.After==8)==2,
            "Unverified passive advanced a branch or lost its visible estimate.");
        Check(Plan(Read("blood_1"),SimulationTarget.Self).PrivateTrials.Single().Contains("牌面估算"),"Missing estimate label.");
        Check(Unit(Play(Read("card_10"),SimulationTarget.Selected).Snapshot,"a").Health==54,"Frozen max health expression.");
        var team=Play("SetStatus(\"AllFriendsExSelf\");ChangeDefence(\"4\");SetStatus(\"Self\");ChangeHp(\"-2\");").Snapshot;
        Check(Unit(team,"partner").Shield==7&&Unit(team,"me").Shield==4&&Unit(team,"me").Health==16,"Excluding self or DOT shield handling.");
        var restored=Play(Read("Crowdfundingcard_48")).Snapshot;
        Check(restored.Power==1&&Unit(restored,"me").Health==28,"Healing and power must follow payment.");
        source.Follow="SetStatus(\"Target\");Damage(\"10\");";
        var pair=Capture("SetStatus(\"AllTarget\");AddBuff(DataId.buff_vulnerability,\"2\");SetStatus(\"Self\");ChangePower(\"4\");");
        var branches=Ok(api.ExploreBattle(pair,2,12));
        var parent=branches.Single(b=>b.Depth==1);
        Check(parent.Result.Snapshot.Power==4&&parent.Result.Snapshot.Hand.Single(c=>c.InstanceId=="second").Usable&&
            !parent.Result.Snapshot.Hand.Single(c=>c.InstanceId=="denied").Usable,"Recovery opened a forbidden card or used the wrong cap.");
        Check(branches.Count==3&&Unit(branches.Single(x=>x.Depth==2&&x.TargetInstance=="a").Result.Snapshot,"a").Health==48,
            "A status did not carry forward to the next damage calculation.");
        Check(Unit(pair,"a").Health==60&&Unit(pair,"a").Buffs.Count==0&&pair.Power==1,"A forecast mutated the original.");
        BattleSnapshot Restore(BattleSnapshot value)=>RecordedSimulation.Restore(RecordedSimulation.Save(value),scopes.LocalPlayer.Id,simulation);
        var archived=Ok(api.ExploreBattle(Restore(pair),2,12));
        Check(archived.Count==branches.Count&&archived.Zip(branches,(x,y)=>Ok(api.CompareStep(x.Result.Snapshot,y.Result.Snapshot)).Count==0).All(x=>x),
            "Group, status or fee eligibility changed after recording.");
        Check(Ok(api.ExploreBattle(Restore(bleed),1,1)).Single().Result.Estimate?.Changes.Count==2,"Estimate missing from record.");
        var corrupt=RecordedSimulation.Save(pair);
        corrupt["cards"]!["first"]!["effects"]![0]!["divisor"]=0;
        bool rejected=false;
        try{RecordedSimulation.Restore(corrupt,scopes.LocalPlayer.Id,simulation);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"Invalid archived divisor accepted.");
        source.NextUses=2;source.Extra=1;source.SeatCap=3;
        var twice=Restore(Capture("SetStatus(\"Self\");ChangePower(\"4\");SetStatus(\"AllTarget\");Damage(\"5\");"));
        var repeated=Ok(api.ExploreBattle(twice,2,12)).Single(x=>x.Depth==2&&x.TargetInstance=="a").Result.Snapshot;
        Check(Unit(repeated,"a").Health==30&&Unit(repeated,"b").Health==42&&repeated.Power==2&&
            ((BattleRules)repeated.Boundary).WorkUseCount==1,"UseCount must reset once, retain per-card bonus and respect seat cap.");
        source.NextUses=1;source.Extra=0;source.SeatCap=null;
        source.Follow=Read("universalcard_12");
        var sequence=Ok(api.CreateSimulation(Capture("SetStatus(\"Self\");ChangePower(\"2\");")));
        Ok(api.StepSimulation(sequence,Ok(api.ListCandidates(sequence)).Single(),Array.Empty<string>()));
        var choice=Ok(api.ListCandidates(sequence)).First();
        var branch2=Ok(api.ExploreOutcomes(sequence,choice,8)).Items.First();
        Check(branch2.Step.Index==2&&Ok(api.StepSimulation(sequence,choice,branch2.Targets)).Index==2,"Wrong random branch step number.");
        Ok(api.CloseSimulation(sequence));
        var capped=Play("SetStatus(\"Self\");AddBuff(DataId.buff_keenedge,\"2\");AddBuff(DataId.buff_keenedge,\"1\");SetStatus(\"AllTarget\");Damage(\"5\");AddBuff(DataId.buff_burn,\"500\");").Snapshot;
        Check(StatusMath.Level(Unit(capped,"a"),"buff_burn")==49&&Unit(capped,"a").Health==52,"Stack cap or additive modifier.");
        foreach(var example in new[]{("universalcard_12",2,1),("timekeeper_9",8,3)})
        {
            var initial=Capture(Read(example.Item1),SimulationTarget.RandomEnemy);
            var session=Ok(api.CreateSimulation(initial));
            var move=Ok(api.ListCandidates(session)).Single();
            var outcomes=Ok(api.ExploreOutcomes(session,move,16));
            Check(outcomes.Items.Count==example.Item2&&!outcomes.Truncated&&outcomes.Items.All(item=>item.Targets.Count==example.Item3&&
                item.Step.FirstGap==null&&item.Step.UsedRandomInputs.SequenceEqual(item.Targets)),"Random selector lifetime "+example.Item1);
            Check(Ok(api.ExploreOutcomes(session,move,1)).Truncated&&!api.ExploreOutcomes(session,move,33).IsSuccess,"Scenario budget.");
            var gap=Ok(api.StepSimulation(session,move,Array.Empty<string>()));
            Check(gap.FirstGap?.Operation=="RandomTarget"&&ReferenceEquals(gap.Snapshot,initial),"Exploration advanced live session.");
            var actual=Ok(api.StepSimulation(session,move,outcomes.Items[0].Targets));
            Check(Ok(api.CompareStep(actual.Snapshot,outcomes.Items[0].Step.Snapshot)).Count==0&&
                !api.ExploreOutcomes(session,move,2).IsSuccess,"Scenario replay diverged or accepted an expired candidate.");
            Ok(api.CloseSimulation(session));
        }
        foreach(string code in new[]{"SetStatus(\"Self\");ChangeDefence(\"4\");DrawCount(\"2\");",
            "SetStatus(\"Target\");AddBuff(DataId.buff_newmoon,\"1\");","for(int i=0;i<99;i++)Damage(\"1\");",
            "Damage(\"1\");Unknown();","while(true){Damage(\"1\");}"})
        {
            var initial=Capture(code);
            var incomplete=Ok(api.ExploreBattle(initial,3,48)).Single();
            Check(incomplete.Result.FirstGap!=null&&ReferenceEquals(incomplete.Result.Snapshot,initial)&&incomplete.Result.Changes.Count==0&&
                (code.Contains("buff_newmoon")||incomplete.Result.Estimate==null),
                "Partial script was committed.");
        }
        source.FoeHp=3;
        var defeat=Capture(Read("card_4"));
        var lethal=Ok(api.ExploreBattle(defeat,3,48)).Single().Result;
        Check(lethal.FirstGap?.Operation=="Death"&&ReferenceEquals(lethal.Snapshot,defeat),"Incomplete group death was committed.");
        access.Close();simulation.Close();scopes.Close(battle);
    }
}
