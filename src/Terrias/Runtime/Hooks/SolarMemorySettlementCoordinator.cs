using System;
using System.Reflection;
using HarmonyLib;
using Terrias.Dll.Infrastructure;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI;

namespace Terrias.Dll.Hooks;

public static class SolarMemorySettlementCoordinator
{
    private const int LegacySolarFinaleMapLevel = 30;
    private const string HookOwner = "SolarMemorySettlement";
    private const string LegacyPatchOwner = "Terrias.SolarMemory.LegacyMapItemSettlement";
    private static bool legacyGuardInstalled;

    public static void Initialize(ModConfig modConfig)
    {
        InstallLegacyMapItemGuard();
        TerriasHookRegistry.Before(
            modConfig,
            "NormalMapManager.ReadyToChangeMap",
            FinishSolarMemoryAfterFinalLayer,
            HookOwner);
    }

    public static void ShowSolarMemorySettlement()
    {
        SolarMemorySettlementPresenter.Show();
    }

    internal static void CompleteSolarMemoryRunForSettlement(string source)
    {
        if (MapManager.Instance?.ModeMapManager is NormalMapManager manager)
        {
            RouteToNativeSettlement(manager, source, 32);
        }

        UIManager.Instance?.CloseUI("FightUI");
        ShowSolarMemorySettlement();
    }

    private static void FinishSolarMemoryAfterFinalLayer(ModHookContext context)
    {
        try
        {
            if (!SolarMemoryModeRuntime.IsSolarMemoryRun()
                || context.Target is not NormalMapManager manager)
            {
                return;
            }

            if (SolarMemoryBossTransitionCoordinator.IsSettlementPending)
            {
                TerriasLog.Info("[SolarMemoryStory] deferred final-layer settlement while story dialogue is pending.");
                return;
            }

            if (manager.Level < TerriasIds.SolarMemoryMaxLayer * 6)
            {
                return;
            }

            RouteToNativeSettlement(manager, "NormalMapManager.ReadyToChangeMap", 32);
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Solar memory settlement failed", ex);
        }
    }

    private static void InstallLegacyMapItemGuard()
    {
        if (legacyGuardInstalled) return;
        var original = typeof(NormalMapManager).GetMethod(nameof(NormalMapManager.MapItemInit), new[] { typeof(Witch.UI.Window.MapSelectUI) })
            ?? throw new MissingMethodException("NormalMapManager.MapItemInit(MapSelectUI)");
        var prefix = typeof(SolarMemorySettlementCoordinator).GetMethod(nameof(AllowMapItemInitialization), BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(nameof(AllowMapItemInitialization));
        new Harmony(LegacyPatchOwner).Patch(original, prefix: new HarmonyMethod(prefix));
        legacyGuardInstalled = true;
    }

    private static bool AllowMapItemInitialization(NormalMapManager __instance)
    {
        try
        {
            if (!SolarMemoryModeRuntime.IsSolarMemoryRun()
                || __instance == null
                || __instance.Level < LegacySolarFinaleMapLevel)
            {
                return true;
            }

            if (SolarMemoryBossTransitionCoordinator.IsSettlementPending)
            {
                TerriasLog.Info("[SolarMemoryStory] deferred legacy terminal settlement while story dialogue is pending.");
                return false;
            }

            RouteToNativeSettlement(
                __instance,
                "NormalMapManager.MapItemInit",
                32);
            ShowSolarMemorySettlement();
            // Native before-hooks cannot cancel the original method. It must
            // not resume and index a three-layer save as a native six-layer map.
            return false;
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Solar memory legacy terminal-level settlement failed", ex);
            return false;
        }
    }

    private static void RouteToNativeSettlement(NormalMapManager manager, string source, int levelForNativeFlow)
    {
        manager.Level = levelForNativeFlow;
        TerriasLog.Info("[SolarMemory] third layer complete from "
            + source
            + "; routing directly to settlement at native level "
            + levelForNativeFlow
            + ".");
    }
}
