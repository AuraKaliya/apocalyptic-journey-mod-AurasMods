using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Careers;
using Witch.Core;

namespace Aura.Core.Combat.Tactics;

internal sealed class SkillReading
{
    internal readonly string Name,Text,Gate;
    internal readonly bool Targeted,SearchDraw;
    internal int? Power;
    internal string[]? PlayerIds;
    internal int Recovery,Draw,BaseDamage;
    internal TacticalEffect? Effect;
    internal SkillReading Block(string reason)=>new(Name,Text,reason,Targeted,SearchDraw){Power=Power};
    internal SkillReading(string name,string text,string gate,bool targeted,bool searchDraw)
    {Name=name;Text=text;Gate=gate;Targeted=targeted;SearchDraw=searchDraw;}
}

internal sealed partial class TacticalService
{
    // Only observe the local skill bar. A cooldown entry may outlive the career or the visible slot.
    internal Action<TacticalFrame>? ReadSkillBar;
    internal static void CaptureSkills(TacticalFrame frame,CareerRuleService careers)
    {
        var role=RoleTable.Instance;
        if(role==null||role.Id!=frame.State.ActorUnitId||role.SkillTime==null)return;
        foreach(var item in CareerRuleService.CurrentSkills(frame.State.ActorUnitId))
        {
            var data=item.dataConfig.data;
            if(!data.TryGetValue("Id",out var id)||string.IsNullOrWhiteSpace(id)||frame.Skills.ContainsKey(id))continue;
            string name=data.Localize("Name");
            if(string.IsNullOrWhiteSpace(name))continue;
            string Resolve(string key)=>GameConfigManager.Instance.AllowedRow(DataType.Buff,key)?.Localize("Name")??"";
            var vars=item.Vars;
            var numbers=VisibleKnowledge.Numbers(k=>vars.TryGetValue(k,out var v)?v:"");
            string text=data.ContainsKey("Description")?VisibleKnowledge.Plain(data.Localize("Description"),Resolve,numbers):"";
            bool known=role.SkillTime.TryGetValue(id,out int wait);
            string unavailable=!known?"冷却尚未同步":!vars.TryGetValue("BaseScript",out _)?"技能尚未就绪":"";
            if(vars.TryGetValue("IdolPopularityBaseCost",out var price)&&vars.TryGetValue("IdolPopularityCostStep",out var increment)&&
               (item.scriptExecutor is not ScriptExecutor executor||!executor.CanAffordIdolPopularity(price,increment,false)))
                unavailable="人气不足或尚未同步";
            // Reviewed 27595138. The native search returns immediately when there are no draw cards.
            data.TryGetValue("UseScript",out var body);
            bool search=id=="careercard_1"&&body!=null&&body.Contains("PackToDeckAction(")&&body.Contains("GetCardFromDeck(");
            if(body!=null&&body.Contains("CardTopCheck()")&&item.scriptExecutor is ScriptExecutor live&&live.CardTopCheck())
                unavailable="手牌已满";
            if(id is "careercard_9" or "careercard_29"&&frame.State.DrawCount<=0&&body?.Contains("DeckCard.Count")==true)
                unavailable="抽牌堆为空";
            if(careers.AwaitingSkill(frame.State.Battle,id))unavailable="等待本次技能结算";
            var skill=AddSkill(frame,id,name,text,known?wait:0,unavailable,
                vars.TryGetValue("BaseScript",out var mode)&&mode!="CommonCardItem",search);
            if(skill.Gate==""&&body!=null)
            {
                if(id=="careercard_28")
                    skill.PlayerIds=FightManager.Instance.statuses.Values
                        .Where(u=>u!=null&&u.fatherObject is FightPlayer or OtherPlayer)
                        .Select(u=>u.InstanceId).ToArray();
                int sin=0;
                if(id is "careercard_26" or "careercard_27")
                    int.TryParse(role.SpecialVarMap?.GetValueOrDefault("Sin","0"),out sin);
                frame.Skills[id]=NativeGate(frame,id,skill,body,sin,id=="careercard_26"?ScriptExecutor.PlayerInfo.TempStrength:0);
            }
        }
    }
    // Constraints from the visible 27595138 career scripts. No selection, random draw or script execution.
    internal static SkillReading NativeGate(TacticalFrame frame,string id,SkillReading skill,string script,int sin,int strength)
    {
        var state=frame.State;
        var foes=state.Units.Where(u=>u.Active&&u.Side==VisibleSide.Enemy);
        if(skill.Gate!="")return skill;
        if(state.Hand.Count==0&&(id is "careercard_4" or "careercard_12" or "careercard_13" or
            "careercard_21" or "careercard_24" or "careercard_25"))return skill.Block("没有可操作的手牌");
        switch(id)
        {
            case "careercard_11" when script.Contains("totalBleeding"):
                if(!foes.Any()||!state.Units.Any(u=>u.Active&&TacticalFrame.Level(u,"buff_bleeding")>0))
                    return skill.Block("当前没有可利用的流血伤害");
                skill.Effect=TacticalEffect.AllEnemies|TacticalEffect.Attack;skill.Power=0;
                break;
            case "careercard_19" when script.Contains("ChangePower(\"-2\")"):
                skill.Power=2;
                if(state.Power<2)return skill.Block("需要 2 点魔能");
                break;
            case "careercard_20" when script.Contains("buff_flow"):
                if(TacticalFrame.Level(frame.Actor,"buff_flow")<10)return skill.Block("心流不足 10 层，消耗后无法获得行动牌");
                break;
            case "careercard_22" when script.Contains("TrySpendIdolPopularity")&&script.Contains("ChangePower(\"2\")")&&script.Contains("DrawCount(\"3\")"):
                // The affordability check on the native executor has already passed.
                skill.Power=0;skill.Recovery=2;skill.Draw=3;skill.Effect=TacticalEffect.AllySupport;
                break;
            case "careercard_26" when script.Contains("threshold"):
                long limit=(long)Math.Max(0,sin)*Math.Max(0,strength)/4;
                if(!foes.Any(u=>u.Health<limit))return skill.Block("没有敌人低于即死门槛 "+limit);
                skill.Effect=TacticalEffect.AllEnemies|TacticalEffect.Attack;skill.Power=0;
                break;
            case "careercard_27" when script.Contains("ChangePower((-power)")&&script.Contains("Sin"):
                skill.Power=state.Power;
                if(state.Power<=0||sin<=0||!foes.Any())return skill.Block("需要魔能、罪业和存活的敌人");
                skill.Effect=TacticalEffect.AllEnemies|TacticalEffect.Attack;
                // Only the reviewed 27595138 UseScript is modeled. A replacement can change the multiplier or the target group.
                if(Aura.Foundation.Storage.AtomicFileStore.Key(script.Replace("\r","").Trim())==
                    "e679770b58a6337311c244cd06d841b0b0c7039b747f6986ffc5f43f16e3d4ed")skill.BaseDamage=sin;
                break;
        }
        return skill;
    }
    internal static SkillReading AddSkill(TacticalFrame frame,string id,string name,string text,int wait,string blocked="",bool targeted=false,bool search=false)
    {
        string gate=blocked!=""?blocked:wait>0?"冷却 "+wait+" 回合":search&&frame.State.DrawCount<=0?"抽牌堆为空":"";
        frame.Clock[id]=wait;
        var slot=new SkillReading(name,text,gate,targeted,search);
        if(search){slot.Power=0;slot.Effect=TacticalEffect.None;}
        return frame.Skills[id]=slot;
    }
    internal static void SkillActions(TacticalFrame f,List<AutoCandidate> actions)
    {
        foreach(var pair in f.Skills.ToArray())
        {
            var entry=pair.Value;
            string id="skill/"+pair.Key;
            if(entry.Gate!="")continue;
            // This verified search acts only on the owner's hand. Unclassified skills still fail closed
            // when a mandatory constraint requires proof about collateral effects.
            if(entry.Effect.HasValue&&!f.Facts.ContainsKey(pair.Key))
                f.Facts[pair.Key]=new TacticalKnowledge(pair.Key,entry.Name,entry.Text,entry.Effect.Value);
            if(f.Facts.TryGetValue(pair.Key,out var fact))
            {
                if(fact.Minimum>0&&TacticalFrame.Level(f.Actor,fact.Resource)<fact.Minimum)
                {
                    f.Skills[pair.Key]=entry.Block("资源不足，至少需要 "+fact.Minimum+" 层");
                    continue;
                }
                if(fact.Effects.HasFlag(TacticalEffect.SelectEnemy))
                {
                    var targets=f.State.Units.Where(u=>u.Active&&u.Side==VisibleSide.Enemy&&u.SelectableByCard==true).Select(u=>u.InstanceId).ToArray();
                    if(targets.Length==0)
                    {
                        f.Skills[pair.Key]=new SkillReading(entry.Name,entry.Text,"没有可选敌人",true,false);
                        continue;
                    }
                    f.SkillTargets[id]=targets;
                }
            }
            if(entry.Targeted&&!f.SkillTargets.ContainsKey(id))
            {
                var targets=f.State.Units.Where(u=>u.Active&&u.SelectableByCard==true&&
                    (pair.Key switch
                    {
                        "careercard_28"=>entry.PlayerIds?.Contains(u.InstanceId)==true,
                        "careercard_5"=>u.Side is VisibleSide.LocalPlayer or VisibleSide.Ally,
                        "careercard_6"=>u.Side==VisibleSide.Enemy,_=>true
                    })).Select(u=>u.InstanceId).ToArray();
                if(targets.Length==0){f.Skills[pair.Key]=entry.Block("没有已确认的合法目标");continue;}
                f.SkillTargets[id]=targets;
            }
            actions.Add(new AutoCandidate(id,AutoActionKind.UseSkill,pair.Key,entry.Power??0));
        }
    }
}

internal sealed partial class TacticalPlanner
{
    // Preserve card ranking while keeping skills discoverable when many target variants crowd the list.
    internal IEnumerable<TacticalMove> Alternatives(RouteStep? primary=null)
    {
        var rest=(primary==null?Choices.Skip(1):Choices.Where(x=>!primary.Matches(x))).ToList();
        var skill=rest.FirstOrDefault(m=>m.Action.Kind==AutoActionKind.UseSkill);
        if(skill!=null&&rest.IndexOf(skill)>1){rest.Remove(skill);rest.Insert(1,skill);}
        return rest;
    }
    internal string Advice(TacticalMove first)
    {
        string reply=Describe(first,true);
        if(first.Action.Kind==AutoActionKind.UseSkill||Frame.Skills.Count==0)return reply;
        var skill=Choices.FirstOrDefault(m=>m.Action.Kind==AutoActionKind.UseSkill&&!m.NoBenefit);
        if(skill==null)return Choices.FirstOrDefault(m=>m.NoBenefit) is {} skipped?
            reply+"\n【"+skipped.ActionTitle+"】按当前试算无法造成伤害。":reply;
        if(!Frame.Skills.TryGetValue(skill.Action.Definition,out var read))return reply;
        string note=read.SearchDraw?"可从抽牌堆选一张牌，选完再看手牌。":
            read.Targeted?"需手动选择目标。":read.Text==""?"可用，请核对当前效果。":TacticalService.Short(read.Text,72);
        string cost=read.Power is >0?"消耗 "+read.Power+" 点魔能，":"";
        if(first.Action.Kind==AutoActionKind.EndTurn)return "结束前可检查技能【"+read.Name+"】"+cost+note+"\n若不使用，再结束行动。";
        return reply+"\n技能【"+read.Name+"】"+cost+note;
    }
}
