using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Simulation;

internal sealed partial class IsolatedBattle
{
    private SimulationEstimate? Estimate(CardRule actual,VisibleHandCard played,string? selected)
    {
        if(actual.Forecast is not {} preview||actual.Repeats is <1 or >64)return null;
        // Only report direct deltas. Do not expose this working snapshot or project it into another action.
        var turn=new ActionEffects(State,played.DefinitionId,0,true);
        var rule=new CardRule("",true,actual.Repeats,preview.Effects,null);
        try
        {
            if(turn.Run(rule,selected,Array.Empty<string>(),new List<string>())!=null)return null;
            return new SimulationEstimate(preview.Source,preview.Note,Compare(State,turn.Result(rule,null)));
        }
        catch(OverflowException){return null;}
    }
    // Never publish a partial action. A failed operation drops this entire private working set.
    private sealed class ActionEffects
    {
        private readonly BattleSnapshot origin;
        private readonly BattleRules rules;
        private readonly string source,self;
        private readonly Dictionary<string,VisibleUnit> units;
        private readonly Dictionary<string,UnitRule> factors;
        private readonly string[] enemies,friends;
        private int energy;
        private int operations;

        internal ActionEffects(BattleSnapshot snapshot,string definition,int debit,bool directOnly=false)
        {
            origin=snapshot;rules=(BattleRules)snapshot.Boundary;self=snapshot.ActorUnitId;source=definition;
            units=snapshot.Units.ToDictionary(u=>u.InstanceId,StringComparer.Ordinal);
            factors=rules.Units.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
            if(directOnly)
                foreach(var p in rules.Units)factors[p.Key]=new UnitRule(p.Value.Player,p.Value.Values,p.Value.Filters,null,shieldKnown:p.Value.ShieldKnown);
            energy=checked(snapshot.Power-debit);
            string[] Group(IEnumerable<string>? ids,bool hostile)=>(ids??snapshot.Units.Select(u=>u.InstanceId))
                .Where(id=>units.TryGetValue(id,out var u)&&u.Active&&(u.Side==VisibleSide.Enemy)==hostile)
                .Distinct(StringComparer.Ordinal).ToArray();
            enemies=Group(rules.Work?.Enemies,true);
            friends=Group(rules.Work?.Friends,false);
        }

        private IEnumerable<string> Many(SimGroup group)=>group switch
        {
            SimGroup.Enemies=>enemies,SimGroup.Allies=>friends,
            SimGroup.OtherAllies=>friends.Where(id=>id!=self),
            SimGroup.Others=>enemies.Concat(friends.Where(id=>id!=self)),
            _=>enemies.Concat(friends)
        };

        internal SimulationGap? Run(CardRule rule,string? selected,IReadOnlyList<string> supplied,List<string> used)
        {
            if(!factors.TryGetValue(self,out var actor)||!units.TryGetValue(self,out var owner)||!owner.Active)
                return new SimulationGap("Actor","行动者已离场。");
            if(actor.Gap!=null)return new SimulationGap(self,actor.Gap);
            if(energy<0)return new SimulationGap("Power","魔能不足。");
            for(int repeat=0;repeat<rule.Repeats;repeat++)
            {
                var selections=new Dictionary<int,string>();
                foreach(var effect in rule.Effects)
                {
                    if(effect.Group==SimGroup.One)
                    {
                        string? id=effect.Target==SimulationTarget.Self?self:selected;
                        if(effect.Target==SimulationTarget.RandomEnemy&&!selections.TryGetValue(effect.Selection,out id))
                        {
                            if(used.Count>=supplied.Count)return new SimulationGap("RandomTarget","需要已观察到的随机目标。");
                            id=supplied[used.Count];
                            if(!enemies.Contains(id,StringComparer.Ordinal))return new SimulationGap("RandomTarget","随机目标不在可见候选范围内。");
                            used.Add(id);selections.Add(effect.Selection,id);
                        }
                        if(id==null)return new SimulationGap("Target","需要明确的目标。");
                        var failed=Apply(effect,id,selected);
                        if(failed!=null)return failed;
                    }
                    else
                    {
                        foreach(var id in Many(effect.Group))
                        {
                            var failed=Apply(effect,id,selected);
                            if(failed!=null)return failed;
                        }
                    }
                    // The native Damage call fires AttackDone once after its entire object list.
                    if(effect.Kind!=SimEffectKind.Damage)continue;
                    foreach(var reaction in factors[self].AfterAttack)
                    {
                        int amount=RoundNative(reaction.Amount*factors[self].Get("TruePercentDamage",1));
                        foreach(var foe in enemies)
                        {
                            if(++operations>2048)return new SimulationGap("Budget","连锁反应超出试算上限。");
                            var gap=ApplyHit(foe,reaction.Source,"True",amount,reaction.IgnoreShield,units,factors);
                            if(gap!=null)return gap;
                        }
                    }
                }
            }
            return null;
        }

        private SimulationGap? Apply(SimEffect effect,string id,string? selected)
        {
            if(++operations>2048)return new SimulationGap("Budget","动作超出试算上限。");
            if(!units.TryGetValue(id,out var target)||!target.Active||!factors.TryGetValue(id,out var defence))
                return new SimulationGap("Target","目标不可用。");
            if(defence.Gap!=null)return new SimulationGap(id,defence.Gap);
            var actor=factors[self];var holder=units[self];
            int value=effect.Amount;
            if(effect.Scale==SimScale.Stacks)
            {
                if(effect.FromTarget)
                {
                    if(selected==null||!units.TryGetValue(selected,out holder)||!holder.Active)
                        return new SimulationGap("Target","缺少状态来源。");
                }
                value=checked(value+(StatusMath.Level(holder,effect.SourceStatus)+StatusMath.Level(holder,effect.SecondStatus))/effect.Divisor);
            }
            if(effect.Scale==SimScale.MaxHealth)value=holder.MaxHealth/effect.Divisor;
            if(effect.Scale==SimScale.MissingHealth)value=(holder.MaxHealth-holder.Health)/effect.Divisor;
            switch(effect.Kind)
            {
                case SimEffectKind.Damage:
                    int hit=RoundNative((value*actor.Get("PercentDamage",1)+actor.Get("DefaultDamage",0))*
                        (actor.Player?1f+rules.Strength*.03f:1f));
                    return ApplyHit(id,source,"Normal",hit,false,units,factors);
                case SimEffectKind.TrueDamage:
                    if(rules.Work?.TrueIgnoresShield is not bool bypass)return new SimulationGap("TrueDamage","缺少真实伤害的护盾规则。");
                    return ApplyHit(id,source,"True",RoundNative(value*actor.Get("TruePercentDamage",1)),bypass,units,factors);
                case SimEffectKind.Dot:
                    if(rules.Work?.DotIgnoresShield is not bool dot)return new SimulationGap("Dot","缺少持续伤害的护盾规则。");
                    return ApplyHit(id,source,"Dot",value,dot,units,factors);
                case SimEffectKind.Shield:
                    if(!defence.ShieldKnown)return new SimulationGap("Shield","目标的护盾需要原生结算。");
                    int gain=defence.Player?RoundNative(value*actor.Get("DefendPercent",1)*(1f+rules.Perceive*.04f)*
                        (actor.Player?rules.FriendlyShieldFactor:1f)):checked((int)(value*defence.Get("DefendPercent",1)));
                    units[id]=target.With(target.Health,checked(target.Shield+gain));
                    return null;
                case SimEffectKind.Heal:
                    if(defence.Player&&rules.Work==null||defence.Get("ConversionRate",0)!=0)
                        return new SimulationGap("Heal","需要宿主的治疗倍率或溢出转换。");
                    int heal=checked((int)(value*defence.Get("HealMultiplier",1)));
                    if(defence.Player)heal=checked((int)Math.Round(heal*rules.Work!.PlayerHeal,MidpointRounding.ToEven));
                    units[id]=target.With((int)Math.Min(target.MaxHealth,(long)target.Health+heal),target.Shield);
                    return null;
                case SimEffectKind.Power:case SimEffectKind.SetPower:
                    if(id!=self)return new SimulationGap("Power","队友魔能不属于当前视角。");
                    energy=Math.Clamp(effect.Kind==SimEffectKind.Power?checked(energy+value):value,0,rules.SeatPowerCap??int.MaxValue);
                    return null;
                case SimEffectKind.Stack:case SimEffectKind.Clear:
                    if(!StatusMath.Known(effect.Status)&&effect.Limit<=0)return new SimulationGap("Status","缺少状态层数上限。");
                    StatusMath.Apply(units,factors,id,effect.Status,value,effect.Kind==SimEffectKind.Clear,effect.Limit);
                    return null;
                default:return new SimulationGap("Effect","未覆盖的动作类型。");
            }
        }

        internal void AfterPlay()
        {
            int gain=StatusMath.ElementsGain(units[self]);
            if(gain>0)StatusMath.Apply(units,factors,self,"buff_extraordinary",gain,false);
        }

        internal BattleSnapshot Result(CardRule rule,VisibleHandCard? played)
        {
            var hand=origin.Hand.Where(h=>played==null||rule.Retain||h.InstanceId!=played.InstanceId).Select(h=>h.WithPower(energy));
            int discarded=played!=null&&!rule.Retain&&!rule.RemovedOnUse?1:0;
            return new BattleSnapshot(origin.Battle,origin.Player,origin.Revision,self,origin.CanPlay,energy,
                origin.DrawCount,checked(origin.DiscardCount+discarded),hand,origin.Units.Select(u=>units[u.InstanceId]),
                rules.Advance(factors,played!=null?self:null));
        }
    }
}
