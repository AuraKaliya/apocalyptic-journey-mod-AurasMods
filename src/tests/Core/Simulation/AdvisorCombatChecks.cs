using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Tactics;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;

namespace Aura.Combat.Tests;

internal static partial class TacticalChecks
{
    private static void SkillChecks(string path)
    {
        var scopes=new ScopeCatalog("skill-test",4,Console.WriteLine);
        var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"practice");
        var session=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var sim=new SimulationService(scopes,new Source());
        using var service=new TacticalService(path,scopes,sim,()=>null);
        int clock=0;
        service.ReadSkillBar=f=>
        {
            TacticalService.AddSkill(f,"test-search","取舍","从抽牌堆中选一张牌",clock,search:true);
            TacticalService.AddSkill(f,"test-other","投石","选一名敌人",0,"资源不足",true);
        };
        var api=service.Bind(session);var options=Ok(api.Load());options.Advisor=true;Ok(api.Apply(options));
        var first=Ok(api.Inspect(battle));
        Require(first.Hint.Contains("取舍")&&first.Alternatives.Any(x=>x.Contains("取舍"))&&
            !first.Hint.Contains("投石")&&first.Preview.Contains("资源不足"),"Ready and blocked skills mixed in advice. "+first.Hint);
        clock=2;
        var later=Ok(api.Inspect(battle));
        Require(later.StateKey!=first.StateKey&&!later.Hint.Contains("取舍")&&later.Preview.Contains("冷却 2 回合")&&
            later.Alternatives.All(x=>!x.Contains("取舍")),"Stale skill after a cooldown change.");
        service.ReadSkillBar=null;
        var changed=Ok(api.Inspect(battle));
        Require(changed.StateKey!=later.StateKey&&!changed.Preview.Contains("技能 · 取舍"),"Old form skill survived a bar change.");
        sim.Close();session.Close();
    }

    private static void ResourceDecisions(BattleSnapshot sample)
    {
        Require(TacticalPlanner.ShownDamage(" 4 × 3 ")==12&&TacticalPlanner.ShownDamage("3-8")==0&&
            TacticalPlanner.ShownDamage("4 + 2")==0&&TacticalPlanner.ShownDamage("2147483647*2")==0,"unknown enemy intent arithmetic");
        const string dragon="careercard_27";
        TacticalPlanner Compare(int sin,int hp=20,int attack=0,bool immune=false,int power=1,int foes=1,bool mixed=false)
        {
            var units=new[]{new VisibleUnit("p","本人",VisibleSide.LocalPlayer,6,10,0,true)}
                .Concat(Enumerable.Range(0,foes).Select(i=>new VisibleUnit(i==0?"foe":"foe"+i,"敌人",VisibleSide.Enemy,hp,80,0,true))).ToArray();
            var defence=new VisibleHandCard("guard","block","防御",1,1,true,SimulationTarget.Self);
            var empty=new Dictionary<string,float>();
            var cards=new Dictionary<string,CardRule>{{"guard",CardRule.Read("ChangeDefence(\"5\");",SimulationTarget.Self,false,1,null)}};
            var boundary=new BattleRules(new object(),0,0,1,cards,units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(
                u.Side==VisibleSide.LocalPlayer,empty,immune&&u.Side==VisibleSide.Enemy&&(!mixed||u.InstanceId!="foe1")?new Dictionary<string,float>{{"Normal",100}}:empty,null)));
            var state=new BattleSnapshot(sample.Battle,sample.Player,sample.Revision,"p",true,power,0,0,foes==1?new[]{defence}:Array.Empty<VisibleHandCard>(),units,boundary);
            var frame=new TacticalFrame{State=state};
            if(attack>0)frame.Threats["foe"]=attack;
            var skill=TacticalService.AddSkill(frame,dragon,"黑龙啸","按罪业造成多次伤害",0);
            frame.Skills[dragon]=TacticalService.NativeGate(frame,dragon,skill,
                "Sin; ChangePower((-power).ToString()); for(int i = 0; i < power; i++) Damage(damage.ToString());",sin,0);
            Require(skill.BaseDamage==0,"a modified script inherited a native damage formula");
            // Isolate the verified mechanical inputs from the native content gate above.
            skill.BaseDamage=sin;
            var actions=new List<AutoCandidate>{new("end",AutoActionKind.EndTurn,"")};
            if(foes==1)actions.Add(new AutoCandidate("guard",AutoActionKind.PlayCard,"block",1));
            TacticalService.SkillActions(frame,actions);
            var planner=new TacticalPlanner(frame,Array.Empty<TacticalRule>());
            planner.Plan(actions,1);return planner;
        }
        Require(Compare(22,immune:true,foes:2).Choices[0].Action.Kind==AutoActionKind.EndTurn&&
            Compare(22,immune:true,foes:3).Choices[0].Action.Kind==AutoActionKind.EndTurn&&
            Compare(22,immune:true,foes:3,mixed:true).Choices[0].Action.Definition==dragon,
            "a crowd of immune targets raised a zero-benefit skill above ending the turn");
        var none=Compare(22,immune:true,foes:3);
        Require(none.Advice(none.Choices.First()).Contains("无法造成伤害"),"a zero-damage skill still displaced end-turn advice");
        none.Choices.RemoveAll(m=>m.Action.Kind==AutoActionKind.EndTurn);
        Require(none.FirstLine().Length==0,"a zero-benefit skill was promoted when ending was unavailable");
        var lethal=Compare(22);
        Require(lethal.Choices[0].Action.Definition==dragon&&lethal.Choices[0].DeathBoundary&&lethal.FirstLine()[0].After==null,
            "spending the last energy on a shield hid a lethal skill, or a death triggered invented follow-ups");
        var hits=Compare(4,power:2);
        var useful=hits.Choices.Single(c=>c.Action.Definition==dragon);
        Require(useful.Estimate?.Any(d=>d.Field=="Health"&&d.Before-d.After==8)==true&&hits.Price(useful)=="2",
            "multiple skill hits must use the simulator and every available energy point");
        var shield=Compare(1,attack:8);
        Require(shield.Choices[0].Action.Id=="guard"&&shield.Risk().Contains("8")&&shield.Choices[0].Reasons.Any(s=>s.Contains("避免")),
            "survivable visible threat not recognized");
        Require(Compare(22,immune:true).Choices[0].Action.Id=="guard"&&Compare(0).Choices.All(c=>c.Action.Kind!=AutoActionKind.UseSkill)&&
            Compare(1).Risk()=="","immunity, missing resource or invisible intent ignored");
    }

    private static void AdvisorCombatChecks(BattleSnapshot sample)
    {
        ResourceDecisions(sample);
        const string protection="ChangeDefence(\"1\");";
        TacticalPlanner Run(int elements,string free=protection,int life=160,bool keep=false,int repeats=1,int cap=0,bool target=false)
        {
            var statuses=new List<VisibleBuff>();
            if(elements>0)statuses.Add(new VisibleBuff("buff_elements",elements));
            if(cap>0)statuses.Add(new VisibleBuff("buff_extraordinary",cap));
            var units=new[]{new VisibleUnit("p","本人",VisibleSide.LocalPlayer,70,70,30,true,statuses),
                new VisibleUnit("target","木桩",VisibleSide.Enemy,life,160,0,true)};
            var hand=new[]{new VisibleHandCard("paid","hit","流星",1,1,true,SimulationTarget.Selected,legalTargets:new[]{"target"}),
                new VisibleHandCard("prep","free","临风",0,0,true,target?SimulationTarget.Selected:SimulationTarget.Self,legalTargets:target?new[]{"target"}:null)};
            var empty=new Dictionary<string,float>();
            var cards=new Dictionary<string,CardRule>{
                ["paid"]=CardRule.Read("Damage(\"40\");",SimulationTarget.Selected,false,1,null),
                ["prep"]=CardRule.Read(free,hand[1].Target,keep,repeats,null)};
            var rules=new BattleRules(new object(),0,0,1,cards,units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u.Side!=VisibleSide.Enemy,empty,empty,null)));
            var state=new BattleSnapshot(sample.Battle,sample.Player,sample.Revision,"p",true,1,0,0,hand,units,rules);
            var frame=new TacticalFrame{State=state};frame.Labels["buff_extraordinary"]="超凡";
            var plan=new TacticalPlanner(frame,Array.Empty<TacticalRule>());
            plan.Plan(hand.Select(h=>new AutoCandidate(h.InstanceId,AutoActionKind.PlayCard,h.DefinitionId,h.ChargedPower)),1);
            return plan;
        }
        var plain=Run(0);var combo=Run(5);
        Require(plain.Choices.First().Action.Id=="paid"&&combo.Choices.First().Action.Id=="prep"&&
            combo.Advice(combo.Choices[0]).Contains("元素")&&combo.Advice(combo.Choices[0]).Contains("流星"),
            "Order did not change with a safe free preparation. "+string.Join(" / ",combo.Choices.Select(m=>m.Score+" "+combo.Describe(m))));
        foreach(var risk in new[]{Run(5,life:22),Run(5,keep:true),Run(5,"Damage(\"10\");"),Run(5,"Unknown(\"8\");"),Run(5,cap:99999)})
            Require(!risk.Choices.Any(m=>m.Rationale.Any(t=>t.Contains("元素"))),"Unsafe or needless preparation. "+risk.Describe(risk.Choices[0]));
        var ignite=Run(0,"SetStatus(\"Self\");AddBuff(DataId.buff_elements,\"2\");SetStatus(\"Target\");AddBuff(DataId.buff_burn,\"2\");",target:true);
        Require(ignite.Choices[0].Action.Id=="prep"&&ignite.Advice(ignite.Choices[0]).Contains("4 层超凡"),
            "Newly applied elements did not trigger on this play. "+string.Join(" / ",ignite.Choices.Select(m=>ignite.Describe(m))));
        var battle=new IsolatedBattle(Run(5,repeats:2).Frame.State);
        void Play(string id)
        {
            var step=Ok(battle.Step(battle.Candidates().First(c=>c.CardInstance==id),Array.Empty<string>()));
            Require(step.FirstGap==null,"Known combination failed.");
        }
        var initial=battle.State;
        Play("prep");
        Require(StatusMath.Level(battle.State.Units[0],"buff_extraordinary")==10&&battle.State.Units[0].Shield==32,
            "ActionAfter repeated for each effect or effect did not repeat.");
        Play("paid");
        Require(battle.State.Units[1].Health==116&&StatusMath.Level(battle.State.Units[0],"buff_extraordinary")==20&&
            initial.Units[1].Health==160&&initial.Units[0].Buffs.Count==1,"Wrong timing or source snapshot mutated.");
        var triggered=new IsolatedBattle(initial);
        Ok(triggered.Trigger("passive",((BattleRules)initial.Boundary).Cards["prep"],Array.Empty<string>()));
        Require(StatusMath.Level(triggered.State.Units[0],"buff_extraordinary")==0,"A non-card trigger counted as play.");
        var f=new TacticalFrame{State=initial};
        SkillReading Gate(string key,string script,int energy,int sin=0)
        {
            var frame=new TacticalFrame{State=new BattleSnapshot(initial.Battle,initial.Player,initial.Revision,"p",true,energy,
                0,0,Array.Empty<VisibleHandCard>(),initial.Units,initial.Boundary)};
            return TacticalService.NativeGate(frame,key,new SkillReading("技能","", "",false,false),script,sin,0);
        }
        const string barrier="ChangePower(\"-2\");";
        const string dragon="var damage=Sin; ChangePower((-power).ToString());";
        Require(Gate("careercard_19",barrier,1).Gate!=""&&Gate("careercard_19",barrier,2) is {Gate:"",Power:2}&&
            Gate("careercard_21","",1).Gate!=""&&Gate("careercard_27",dragon,2).Gate!=""&&
            Gate("careercard_27",dragon,0,2).Gate!=""&&Gate("careercard_27",dragon,3,2) is {Gate:"",Power:3},
            "Native resource, empty-hand or all-energy gates were treated as free actions.");
        var recipients=new[]{"p","peer","companion"}.Select(id=>new VisibleUnit(id,id,
            id=="p"?VisibleSide.LocalPlayer:VisibleSide.Ally,5,5,0,true,selectableByCard:true));
        var grant=new TacticalFrame{State=new BattleSnapshot(initial.Battle,initial.Player,initial.Revision,"p",true,0,0,0,
            Array.Empty<VisibleHandCard>(),recipients,initial.Boundary)};
        TacticalService.AddSkill(grant,"careercard_28","魔女契约","",0,targeted:true).PlayerIds=new[]{"p","peer"};
        var legal=new List<AutoCandidate>();TacticalService.SkillActions(grant,legal);
        var aim=new TacticalPlanner(grant,Array.Empty<TacticalRule>());aim.Plan(legal,0);
        Require(aim.Choices.Select(m=>m.Target?.InstanceId).SequenceEqual(new[]{"p","peer"}),
            "A companion was offered a player contract or the ally was lost.");
        var refresh=Gate("careercard_22","TrySpendIdolPopularity();ChangePower(\"2\");DrawCount(\"3\");",0);
        f.Skills["supply"]=refresh;
        var recovery=new TacticalPlanner(f,Array.Empty<TacticalRule>());
        recovery.Plan(new[]{new AutoCandidate("skill/supply",AutoActionKind.UseSkill,"supply"),new AutoCandidate("end",AutoActionKind.EndTurn,"")},1);
        Require(recovery.Choices[0].Action.Kind==AutoActionKind.UseSkill&&recovery.Describe(recovery.Choices[0]).Contains("恢复 2"),
            "A verified refill lost to ending the turn.");
        TacticalService.AddSkill(f,"draw","选牌","",0,search:true);
        Require(f.Skills["draw"].Gate=="抽牌堆为空","Empty pile search marked effective.");
    }
}
