using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Data.Save;
using HarmonyLib;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private const string RescuePatch="Aura.Core.Familiar.OriginalRescue";
    private Harmony? rescueHooks;
    private readonly HashSet<StatusManager> rescuing=new();

    private void AttachFamiliarRescue()
    {
        var h=new Harmony(RescuePatch);
        var target=AccessTools.Method(typeof(StatusManager),"TryResurrectFromRebirthBuff",Type.EmptyTypes)
            ??throw new MissingMethodException(typeof(StatusManager).Name,"TryResurrectFromRebirthBuff");
        h.Patch(target,postfix:new HarmonyMethod(typeof(FamiliarSelectionService),nameof(AfterNativeRescue)));
        rescueHooks=h;
    }
    private void DetachFamiliarRescue(){rescueHooks?.UnpatchAll(RescuePatch);rescuing.Clear();}

    private static void AfterNativeRescue(StatusManager __instance,ref bool __result)
    {
        if(__result||__instance==null||__instance.isResurrecting||__instance.state!=IStatusManager.State.Dead||__instance.CurHp>0||
            current is not FamiliarSelectionService service||service.battleCards.Current is not ScopeRef scope||!service.scopes.IsLive(scope)||
            FightManager.Instance is not FightManager fight||fight.IsFake||!ReferenceEquals(__instance,FightPlayer.Instance?.Status)||
            RoleTable.Instance is not RoleTable role||role.Id!=__instance.InstanceId||!fight.statuses.TryGetValue(role.Id,out var body)||
            !ReferenceEquals(__instance,body)||!service.rescuing.Add(body))return;
        try
        {
            // A final blessing can also grant this physical status. Its present holder owns the stack.
            foreach(var grant in service.battleRules.Values.Where(x=>x.Rule.RescueStatus!=null).OrderBy(x=>x.Key,StringComparer.Ordinal).ToArray())
            {
                string buff=grant.Rule.RescueStatus!;
                var held=body.GetBuff(buff);int count=held?.buffConfig?.Level??0;
                if(count<=0)continue;
                int maximum=Math.Max(1,body.MaxHp/grant.Rule.MaximumDivisor);
                if(count==1)body.RemoveBuff(buff);else body.AddBuff(buff,-1);
                if((body.GetBuff(buff)?.buffConfig?.Level??0)!=count-1)throw new InvalidOperationException("The original rescue stack could not be consumed.");
                body.MaxHp=maximum;
                body.Resurrection(100);
                __result=body.state!=IStatusManager.State.Dead&&body.CurHp>0;
                if(!__result||body.MaxHp!=maximum||role.maxSan!=maximum)throw new InvalidOperationException("The original body did not finish resurrection.");
                GameSaveManager.UpdateRoles(role);
                Diag.For(service.log, "familiar.original-rescue")?.Write(
                    ("player", role.Id), ("scope", scope.InstanceId), ("source", buff),
                    ("maximum", maximum));
                break;
            }
        }
        catch(Exception ex)
        {
            __result=body.state!=IStatusManager.State.Dead&&body.CurHp>0;
            service.Report(role.Id,"rescue "+ex.GetBaseException().Message);
        }
        finally{service.rescuing.Remove(body);}
    }
}
