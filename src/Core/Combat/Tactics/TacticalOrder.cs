using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalPlanner
{
    // Compare the two orders only among already legal moves. No credit for unknown, mixed or adverse effects.
    private void OrderPreparations()
    {
        if(Frame.State.Boundary is not BattleRules rules||!Frame.State.Hand.Any(h=>h.Usable&&h.ChargedPower==0))return;
        var cards=rules.Cards;
        var plays=Choices.Where(m=>m.Action.Kind==AutoActionKind.PlayCard).ToArray();
        bool LosingBonus(CardRule card)=>card.Repeats>card.LaterRepeats;
        if(plays.Any(m=>LosingBonus(cards[m.Action.Id])))return;
        bool NormalAttack(TacticalMove m)
        {
            var card=cards[m.Action.Id];
            var effects=card.Gap==null?card.Effects:card.Forecast?.Effects;
            return effects!=null&&effects.Any(e=>e.Kind==SimEffectKind.Damage&&
                (e.Group==SimGroup.Enemies||e.Group==SimGroup.One&&e.Target==SimulationTarget.Selected&&m.Target?.Side==VisibleSide.Enemy));
        }
        var attack=plays.Where(NormalAttack).OrderByDescending(m=>m.Score).FirstOrDefault();
        if(attack==null||attack.PotentialKill||attack.DeathBoundary)return;
        var hand=Frame.State.Hand.ToDictionary(h=>h.InstanceId);
        bool Safe(TacticalMove move)
        {
            var id=move.Action.Id;var card=cards[id];
            if(move==attack||move.Action.Cost!=0||hand[id].ChargedPower!=0||move.Action.LastEffectSkipped||
               move.PotentialKill||move.DeathBoundary||move.Priority<0||Frame.Enchanted.Contains(id)||
               card.RemovedOnUse||card.Retain||card.Repeats<=0||
               (move.Fact!=null&&(move.Fact.Effects&(TacticalEffect.IgniteAllies|TacticalEffect.MayBurnAllies|
                  TacticalEffect.BurnOne|TacticalEffect.DiscardOne|TacticalEffect.SelfDamageWithoutStatus))!=0))return false;
            if(Frame.Tags.TryGetValue(id,out var tags)&&tags.Any(t=>t is "Instant" or "Burnout" or "Fragmented" or "Recycle"))return false;
            if(move.Observed==null&&move.Estimate==null)return false;
            var effects=card.Gap==null?card.Effects:card.Forecast?.Effects;
            if(effects==null||effects.Length==0)return false;
            foreach(var e in effects)
            {
                if(e.Amount<0)return false;
                bool friendly=e.Group is SimGroup.Allies or SimGroup.OtherAllies||
                    e.Group==SimGroup.One&&(e.Target==SimulationTarget.Self||e.Target==SimulationTarget.Selected&&move.Target is {Side:not VisibleSide.Enemy});
                bool hostile=e.Group==SimGroup.Enemies||e.Group==SimGroup.One&&e.Target==SimulationTarget.Selected&&move.Target?.Side==VisibleSide.Enemy;
                switch(e.Kind)
                {
                    case SimEffectKind.Heal or SimEffectKind.Shield when friendly:break;
                    case SimEffectKind.Power when friendly:break;
                    case SimEffectKind.Stack when friendly&&e.Status is "buff_elements" or "buff_extraordinary" or "buff_keenedge" or "buff_impregnable" or "buff_resilient" or "buff_evergreen":break;
                    case SimEffectKind.Stack when hostile&&e.Status is "buff_vulnerability" or "buff_weak" or "buff_degrade" or "buff_toxin" or "buff_burn":break;
                    case SimEffectKind.TrueDamage or SimEffectKind.Dot when hostile:break;
                    case SimEffectKind.Damage when hostile&&attack.Action.Cost>0:break;
                    default:return false;
                }
            }
            var delta=move.Observed??move.Estimate!;
            return !delta.Any(d=>!d.IsText&&d.Field is "Health" or "Power" or "Shield"&&d.After<d.Before&&
                Frame.State.Units.Any(u=>u.InstanceId==d.ObjectId&&u.Side!=VisibleSide.Enemy));
        }
        foreach(var preparatory in plays.Where(Safe))
        {
            var changes=preparatory.Observed??preparatory.Estimate!;
            int After(string status)=>changes.FirstOrDefault(d=>d.ObjectId==Frame.State.ActorUnitId&&d.Field=="Buff/"+status)?.After
                ??StatusMath.Level(Frame.Actor,status);
            int elements=After("buff_elements");
            if(elements<=0)continue;
            var actual=preparatory.Observed;
            int stacks=actual==null?StatusMath.ElementsGain(elements,After("buff_extraordinary")):
                Math.Min(2*Math.Min(elements,9999),After("buff_extraordinary")-StatusMath.Level(Frame.Actor,"buff_extraordinary"));
            if(stacks<=0)continue;
            string condition=actual==null?"若正常结算，":"";
            preparatory.Reasons.Insert(0,$"{condition}这张牌不耗魔能，元素会在出牌后提供 {stacks} 层超凡，再打【{attack.ActionTitle}】可利用增伤");
            // Preserve strong preferences and emergencies. The comparison only changes the order of a viable pair.
            if(attack.Score>preparatory.Score+85||attack.Priority>20)continue;
            preparatory.Score=Math.Max(preparatory.Score,attack.Score+1);
        }
    }
}
