using System;
using Terrias.Dll.Application;
using System.Collections;
using System.Reflection;
using AuraGameData.Shared.GameApi;
using AuraRole.Shared;
using AuraShared.Core;
using Witch.Mod;
using Terrias.Dll.Features.Director;
using Terrias.Dll.Features;
using Terrias.Dll.GameApi;
using Terrias.Dll.Hooks;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using Terrias.Dll.Network;
using UiTransitionGuardShared;

namespace Terrias.Dll;

public static class Entry
{
    public static AuraSharedInitializationReport Initialization { get; } = new();
    [ModInitialize]
    public static void Initialize(ModConfig modConfig)
    {
        AuraNetworkIdentityRuntime.RegisterProtocolProvider("Terrias", "0.6.0");
        AuraRpcAdmission.RegisterAssembly(typeof(Entry).Assembly.GetName().Name!);
        Initialization.Reset();
        RunStep("XLua assembly registration", RegisterLuaVisibleAssembly);
        RunStep("shared core", () => AuraSharedRuntime.Initialize(modConfig, "Terrias"));
        RunStep("shared game data", RegisterSharedGameData);
        RunStep("shared feature defaults", RegisterSharedFeatureDefaults);
        RunStep("rpc authority", () => TerriasRpcAuthorityRuntime.Initialize(modConfig));
        RunStep("Olimya goldenization network", OlimyaNetworkAdapter.Initialize, "shared core", "rpc authority");
        RunStep("semantic status ownership", () =>
            TerriasStatusOwnershipPolicy.ConfigureSemanticOwnerResolver(statusId =>
                CompanionOwnershipService.Find(statusId)?.SemanticOwnerPlayerId));
        RunStep("gameplay service bindings", () =>
        {
            BuffApi.ConfigureClassification(TerriasBuffClassificationPolicy.IsExcludedFromPositiveEffects);
            MasqueradeBattleDeckApi.CardTransformed = Hooks.Visual.MasqueradeCardVisuals.OnTransformed;
            BuffApi.ConfigureEmberPersistence((status, level, source) => EmberAdventureStateService.CommitLocal(status, level, source));
            ProjectionLifecycle.Configure(new Application.ProjectionLifecycleOwner());
            Application.ProjectionSummonService.ConfigureTransport(new Network.ProjectionNetworkAdapter());
            RuntimeHooks.ConfigureCardStateReset(Scripting.CardScripts.ResetFightState);
            CardApi.ConfigureNativeDrawAcknowledgement((card, source) => TerriasCardInvalidationService.Acknowledge(card, TerriasCardDirtyFields.TagIndex, source));
            PolymorphUiApi.Configure(Hooks.Ui.PolymorphRoleSelectionWindow.Open, Hooks.Ui.PolymorphRoleSelectionWindow.Close);
            ProjectionUiApi.Configure(self => Hooks.Ui.PolymorphRoleSelectionWindow.Open(self, Hooks.Ui.PolymorphRoleSelectionRequest.Projection(self)), Hooks.Ui.PolymorphRoleSelectionWindow.Close);
            WunaVisualApi.Configure(WunaOrbitFireRuntime.AttachFromExecutor);
        });
        RunStep("endless sea application network", EndlessSeaNetworkAdapter.Initialize, "shared core", "rpc authority");
        RunStep("endless sea state projection", EndlessSeaStateProjectionRuntime.Initialize);
        RunStep("localization catalog", () => TerriasTextCatalog.Load(modConfig, () => TerriasLanguageApi.CurrentLocale));
        RunStep("role registry", () => AuraRoleRegistryRuntime.RegisterManifest(modConfig, "Terrias"));
        RunStep("visual registry", () => VisualRegistry.Load(modConfig));
        RunStep("spirit artifact registry", () => SpiritArtifactRegistry.Load(modConfig));
        RunStep("director runtime", () => TerriasDirectorRuntime.Initialize(modConfig));
        RunStep("endless abyss config", () => EndlessAbyssConfigStore.Load(modConfig));
        RunStep("dimension shop config", () => DimensionShopConfigStore.Load(modConfig));
        RunStep("endless abyss evolution traits", () => EndlessAbyssEvolutionTraitRegistry.Load(modConfig));
        RunStep("card use effect runtime", () => Hooks.Visual.TerriasCardUseFxRuntime.Initialize(modConfig));
        RunStep("journey runtime", () => SolarMemoryJourneyApi.Initialize(modConfig));
        RunStep("mode runtime", () => TerriasModeApi.Initialize(modConfig));
        RunStep("ui transition guard", () => UiTransitionGuardRuntime.Initialize(modConfig, "Terrias"));
        RunStep("performance runtime", () => TerriasFrameScheduler.Initialize(modConfig));
        RunStep("replay companion state and presentation", TerriasSpiritReplayVisibleStateProvider.Initialize);
        RunStep("gameplay hooks", () => RuntimeHooks.Initialize(modConfig), "shared core", "shared game data", "rpc authority", "performance runtime", "gameplay service bindings");
        RunStep("special tags", () => SpecialTagRuntime.Initialize(modConfig));
        TerriasLog.Info("Terrias initialization: " + Initialization.Summary);
        foreach (var step in Initialization.Steps)
            if (step.State == AuraInitializationState.Blocked) TerriasLog.Warn("Initialization blocked: " + step.Name + "; requires=" + step.Detail);
    }

    private static void RunStep(string name, Action action, params string[] dependencies)
    {
        if (dependencies.Length == 0 && name != "shared core" && name != "XLua assembly registration") dependencies = new[] { "shared core" };
        Initialization.Run(name, action, (step, ex) => TerriasLog.Error("Initialization step failed: " + step, ex), dependencies);
    }

    private static void RegisterSharedFeatureDefaults()
    {
        TerriasPerformanceSettings.RegisterFeatureDefaults();
        AuraFeatureSwitchRuntime.RegisterFeature(TerriasIds.ModId, "Battle.StartTraitBuffs", defaultEnabled: true, "Terrias default");
        AuraFeatureSwitchRuntime.RegisterFeature(TerriasIds.ModId, "Battle.OpeningDirector", defaultEnabled: true, "Terrias default");
        AuraFeatureSwitchRuntime.RegisterFeature(TerriasIds.ModId, "SolarMemory", defaultEnabled: true, "Terrias default");
    }

    private static void RegisterSharedGameData()
    {
        var result = AuraGameDataHostApi.RegisterNativeOwnershipV5("Terrias", "Terrias_");
        if (!result.Success)
        {
            throw new InvalidOperationException("Terrias v5 game-data ownership registration failed: " + result.Message);
        }
    }

    private static void RegisterLuaVisibleAssembly()
    {
        var assembly = typeof(Entry).Assembly;
        var assemblyName = assembly.GetName().Name;
        var luaEnv = ScriptExecutor.luaEnv;
        if (luaEnv == null)
        {
            TerriasLog.Warn("Unable to register C# script assembly for XLua: LuaEnv is null");
            return;
        }

        try
        {
            var translator = luaEnv.GetType()
                .GetField("translator", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(luaEnv);
            var assemblies = translator?.GetType()
                .GetField("assemblies", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(translator) as IList;

            if (assemblies == null)
            {
                TerriasLog.Warn("Unable to register C# script assembly for XLua: translator assembly list missing");
                return;
            }

            var alreadyRegistered = false;
            foreach (var item in assemblies)
            {
                if (item is Assembly existing && existing.FullName == assembly.FullName)
                {
                    alreadyRegistered = true;
                    break;
                }
            }

            if (!alreadyRegistered)
            {
                assemblies.Add(assembly);
            }

            luaEnv.DoString(
                "assert(xlua.import_type('Terrias.Dll.Scripting.CardScripts'), 'Terrias CardScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.WunaScripts'), 'Terrias WunaScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.LoneerScripts'), 'Terrias LoneerScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.EventScripts'), 'Terrias EventScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.BossScripts'), 'Terrias BossScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.ProjectionScripts'), 'Terrias ProjectionScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.BuffScripts'), 'Terrias BuffScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.RelicScripts'), 'Terrias RelicScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.FamiliarGrowthScripts'), 'Terrias FamiliarGrowthScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.DuskPartnerScripts'), 'Terrias DuskPartnerScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.StarClayDollScripts'), 'Terrias StarClayDollScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.ElementalScripts'), 'Terrias ElementalScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.ColumbinaScripts'), 'Terrias ColumbinaScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.MoonHomecomingScripts'), 'Terrias MoonHomecomingScripts unavailable');"
                + "assert(xlua.import_type('Terrias.Dll.Scripting.OlimyaScripts'), 'Terrias OlimyaScripts unavailable');",
                "Terrias.RegisterLuaVisibleAssembly");
            TerriasLog.Info("Registered C# script assembly for XLua: " + assemblyName);
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Failed to register C# script assembly for XLua: " + assemblyName, ex);
        }
    }
}
