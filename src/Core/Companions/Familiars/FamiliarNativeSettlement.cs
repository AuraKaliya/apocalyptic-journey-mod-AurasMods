using System;
using Aura.Core.Api.Hosting;
using Witch.Core;
using HarmonyLib;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private static readonly System.Reflection.FieldInfo NativeFightUnit=AccessTools.Field(typeof(FightManager),"fightUnit")
        ??throw new MissingFieldException(typeof(FightManager).Name,"fightUnit");
    private void AttachFamiliarSettlement()
    {
        ModHookRegistry.AddBefore("Fight_Win.Init",RememberFamiliarEnding);
        ModHookRegistry.AddBefore("Fight_Escape.Init",RememberFamiliarEnding);
        ModHookRegistry.AddBefore("Fight_Win.ResetStates",SettleFamiliarEnding);
        ModHookRegistry.AddBefore("Fight_Escape.ResetStates",SettleFamiliarEnding);
    }
    private static bool FindFamiliarEnding(ModHookContext context,out FamiliarSelectionService service,out FamiliarFight fight)
    {
        service=current!;fight=null!;
        return service!=null&&service.battleCards.Current is ScopeRef scope&&service.familiarFights.TryGetValue(scope,out fight!)&&
            service.CurrentBattle(fight)&&context.Target is FightUnit;
    }
    private static void RememberFamiliarEnding(ModHookContext context)
    {
        if(FindFamiliarEnding(context,out _,out var battle)&&ReferenceEquals(NativeFightUnit.GetValue(battle.Original),context.Target)&&
            (context.Target is Fight_Win&&battle.Original.fightType==FightType.Win||context.Target is Fight_Escape&&battle.Original.fightType==FightType.Escape))
        {
            battle.Ending=(FightUnit)context.Target;
            foreach(var owner in battle.Party)
            {
                if(owner.Body==null&&battle.Original.statuses.TryGetValue(owner.Member,out var actor)&&actor.InstanceId==owner.Member)
                    owner.Body=actor;
            }
        }
    }
    private static void SettleFamiliarEnding(ModHookContext context)
    {
        if(!FindFamiliarEnding(context,out var service,out var battle)||!ReferenceEquals(battle.Ending,context.Target))return;
        if(battle.Original.fightType!=FightType.None&&!ReferenceEquals(NativeFightUnit.GetValue(battle.Original),context.Target))return;
        foreach(var owner in battle.Party)
        foreach(var rule in owner.AtOpening)
        {
            if(rule.Rule.SettlementPercent==0&&rule.Rule.SettlementFlat==0)continue;
            try
            {
                var original=service.benefits.CaptureBenefitBody(battle.Scope,owner.Member,rule.Key);
                if(original==null||owner.Body==null||!ReferenceEquals(owner.Body,original.Body)||
                    service.Stored(battle.Save,owner.Member) is not Selection choice||choice.Operation!=owner.Choice||choice.Partner!=owner.Partner)continue;
                service.benefits.SealMaximumGrowth(original,owner.Choice,rule.Signature,rule.Rule.SettlementPercent,rule.Rule.SettlementFlat);
            }
            catch(Exception e){service.Report(owner.Member,"settlement "+rule.Key+" "+e.GetBaseException().Message);}
        }
    }
}
