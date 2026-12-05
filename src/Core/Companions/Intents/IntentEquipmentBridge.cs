using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static bool NegativeSetStatus(string? type)=>type!=null&&(type.Equals("negative",StringComparison.OrdinalIgnoreCase)||
        type.Contains("负面")||type.Contains("璐熼潰"));
    private SetIntentModifiers FreezeSetPlan(Actor actor,IntentDeck deck,DeclaredIntent intent,List<IntentPortion> portions,int acceptedCost)
    {
        if(actor.Data.SetActions.Length==0)return new SetIntentModifiers{Cost=acceptedCost};
        var owner=SetOwnerValues(actor,deck.Turn);
        var context=new SetIntentContext{Type=intent.Type,Cost=acceptedCost,Energy=deck.Magic,Cooldown=intent.Cooldown,
            Health=owner?.Health??0,MaximumHealth=owner?.Maximum??0,Shield=owner?.Shield??0,HolderConfirmed=owner!=null,
            EquippedTypes=actor.Data.TrainedActions.Where(deck.ById.ContainsKey).Select(key=>deck.ById[key].Definition.Type).Distinct(StringComparer.Ordinal).Count(),
            Damage=portions.Any(p=>p.Kind.StartsWith("damage.",StringComparison.Ordinal)),
            Heal=portions.Any(p=>p.Kind.StartsWith("heal.",StringComparison.Ordinal)),
            Block=portions.Any(p=>p.Kind.StartsWith("block.",StringComparison.Ordinal)),
            DebuffedTarget=portions.SelectMany(p=>IntentBodies(actor,p)).Distinct().Any(b=>b.GetBuffs().Any(status=>
                status?.buffConfig is {} effect&&effect.Level>0&&NegativeSetStatus(effect.Type)))};
        var result=PlanSetEffects(actor.Data,context);bool first=true;
        foreach(var step in portions)
        {
            bool buff=step.Kind=="buff.apply";
            string? type=buff?GameConfigManager.Instance?.GetOne(DataType.Buff,step.Buff)?.GetValueOrDefault("Type"):null;
            step.Value=result.EffectValue(step.Kind,buff?step.Layers:step.Value,NegativeSetStatus(type),first);
            if(buff){step.Layers=step.Value;first=false;}
        }
        return result;
    }
    private static void BeginSetPlanning(Actor actor,IntentDeck deck)=>actor.Data.SetTurn=deck.Turn;
}
