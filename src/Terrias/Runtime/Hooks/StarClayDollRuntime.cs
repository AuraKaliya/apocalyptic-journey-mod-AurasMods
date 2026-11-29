using TextCatalog = Terrias.Dll.Infrastructure.TerriasTextCatalog;
using System;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Witch.Core;
using Witch.Mod;

namespace Terrias.Dll.Hooks;

public static class StarClayDollRuntime
{
    private const string PartnerLocalId = "star_clay_doll";
    private const string PartnerFullId = "Terrias_terrias_star_clay_doll";
    private const string BlessingLocalId = "star_clay_doll_placeholder";
    private const string BlessingFullId = "Terrias_terrias_star_clay_doll_placeholder";

    public static void Initialize(ModConfig modConfig)
    {
        RegisterAfter(modConfig, "GameEntryUI.CheckCareer", CleanupPlaceholderBlessing);
        TerriasBattleLifecycleRouter.Register("StarClayDoll", new TerriasBattleLifecycleSubscription
        {
            BattleOpening = GrantTraitOnFightStart
        });
        TerriasStatusLifecycleRouter.Register("StarClayDoll", new TerriasStatusLifecycleSubscription
        {
            AfterHit = ProtectAfterHit
        });
    }

    private static void RegisterAfter(ModConfig config, string target, Action<ModHookContext> action)
    {
        TerriasHookRegistry.After(config, target, action, "StarClayDoll");
    }

    private static void CleanupPlaceholderBlessing(ModHookContext context)
    {
        try
        {
            PartnerApi.RemovePlaceholderBlessing(BlessingLocalId, BlessingFullId);
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Star Clay Doll placeholder blessing cleanup failed", ex);
        }
    }

    private static void GrantTraitOnFightStart(ModHookContext context)
    {
        try
        {
            PartnerApi.RemovePlaceholderBlessing(BlessingLocalId, BlessingFullId);
            var status = FightPlayer.Instance?.Status;
            if (status == null || !PartnerApi.IsCurrentPartner(PartnerLocalId, PartnerFullId))
            {
                return;
            }

            if (status.GetBuff(TerriasIds.StarClayDollTrait) == null)
            {
                status.AddBuff(TerriasIds.StarClayDollTrait, 1);
                TerriasLog.Info("Granted Star Clay Doll trait: owner=" + status.InstanceId);
            }
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Star Clay Doll fight start trait grant failed", ex);
        }
    }

    private static void ProtectAfterHit(ModHookContext context)
    {
        try
        {
            if (context.Target is IStatusManager status)
            {
                TryProtect(status);
            }
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Star Clay Doll body protection failed", ex);
        }
    }

    private static void TryProtect(IStatusManager status)
    {
        if (status.CurHp > 0
            || BuffApi.Level(status, TerriasIds.StarClayBody) <= 0
            || !string.Equals(status.fatherObject?.GetType().Name, "FightPlayer", StringComparison.Ordinal))
        {
            return;
        }

        if (StatusApi.HasNativeResurrectionAvailable(status))
        {
            TerriasLog.Info("Star Clay Doll protection yielded to native resurrection: owner=" + status.InstanceId);
            return;
        }

        BuffApi.SetExactLevel(status, TerriasIds.StarClayBody, BuffApi.Level(status, TerriasIds.StarClayBody) - 1);
        var nextMax = Math.Max(1, status.MaxHp / 2);
        if (StatusApi.TryStarClayResurrection(status, nextMax))
        {
            PlayerApi.ShowCaption(TextCatalog.Text("星泥傀身替你承受了这次失败。"));
        }
    }
}
