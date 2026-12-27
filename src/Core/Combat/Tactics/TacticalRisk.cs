using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalPlanner
{
    // Only parse a displayed attack value, never a number extracted from free-form rules or flavor text.
    internal static int ShownDamage(string amount)
    {
        var numbers=amount.Trim().Split('*','×','x');
        if(numbers.Length is <1 or >2)return 0;
        int hits=1;
        if(numbers.Length==2&&!int.TryParse(numbers[1].Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out hits))return 0;
        return hits is >0 and <=64&&int.TryParse(numbers[0].Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out int hit)
            &&hit>0&&hit<=int.MaxValue/hits?hit*hits:0;
    }

    internal static long Incoming(TacticalFrame frame)=>frame.State.Units.Where(u=>u.Active&&u.Side==VisibleSide.Enemy)
        .Sum(u=>(long)frame.Threats.GetValueOrDefault(u.InstanceId));
    internal string Risk()
    {
        long shown=Incoming(Frame);
        return shown>0?$"指向你的可见攻击约 {shown} 点 · 当前护盾 {Frame.Actor.Shield}，实际伤害待结算":"";
    }

    // Use the battle simulator for skill hits as well. Never advance a hand beyond a native skill.
    private void EvaluateSkill(TacticalMove move,SkillReading skill)
    {
        if(skill.BaseDamage<=0||skill.Power is not (>0 and <=64)||
            Frame.State.Boundary is not BattleRules rules||rules.Work?.HasTransforms==true)return;
        var effects=new[]{new SimEffect(SimEffectKind.SetPower,0,SimulationTarget.Self)}
            .Concat(Enumerable.Repeat(new SimEffect(SimEffectKind.Damage,skill.BaseDamage,
                SimulationTarget.Selected,group:SimGroup.Enemies),skill.Power.Value));
        var rule=new CardRule("",false,1,effects,null);
        try
        {
            var result=new IsolatedBattle(Frame.State).Trigger(move.Action.Definition,rule,Array.Empty<string>());
            if(!result.IsSuccess)return;
            var step=result.Value;
            string cost=$"消耗全部 {skill.Power} 点魔能";
            if(step.FirstGap!=null)
            {
                if(step.FirstGap.Operation!="Death")return;
                move.DeathBoundary=true;move.Score+=TacticalMove.KillBonus;
                move.Reasons.Add(cost+"，群体攻击可能击败敌人，死亡或复活需现场结算");
                return;
            }
            long loss=0;
            foreach(var unit in step.Snapshot.Units.Where(u=>u.Side==VisibleSide.Enemy))
            {
                var before=Frame.State.Units.First(u=>u.InstanceId==unit.InstanceId);
                loss+=(long)before.Health-unit.Health+before.Shield-unit.Shield;
            }
            if(loss<=0){move.NoBenefit=true;move.Score=Math.Min(-1,move.Score-28);move.Reasons.Add(cost+"，当前试算未能伤及敌人");return;}
            move.Estimate=step.Changes;
            move.Score+=(int)Math.Min(36,loss);
            move.Reasons.Add(cost+"，先用其他耗能牌会减少攻击次数");
            move.Preview="技能直接效果估算 · "+ShowChanges(step.Changes);
        }
        catch(OverflowException){move.Gap="技能数值超出试算范围";}
    }

    private void AssessRisk()
    {
        long incoming=Incoming(Frame);
        var self=Frame.Actor;
        foreach(var move in Choices)
        {
            if(move.Action.Kind==AutoActionKind.UseSkill&&Frame.Skills.TryGetValue(move.Action.Definition,out var skill))
                EvaluateSkill(move,skill);
            if(incoming<=self.Shield||move.Observed==null)continue;
            long saved=move.Observed.Where(d=>!d.IsText&&d.ObjectId==self.InstanceId&&d.Field is "Health" or "Shield")
                .Sum(d=>(long)d.After-d.Before);
            if(saved<=0)continue;
            long exposure=incoming-self.Shield;
            bool survives=exposure>=self.Health&&exposure-saved<self.Health;
            move.Score+=survives?42:(int)Math.Min(12,Math.Min(exposure,saved));
            move.Reasons.Add(survives?"按已显示的攻击估算，有机会避免本轮倒下":"可缓解已显示的攻击威胁");
        }
    }
}
