using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using AuraShared.Core;
using AuraOnline.Shared;
using AuraSkin.Shared;
using AuraSkin.Shared.Mechanics;
using AuraSkin.Shared.Models;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Modules;
using Network.Command;
using Witch.Mod;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.Skin;

public static class AuraToolsSkinRuntime
{
    private const string OfficialCareerId = "career_1";
    private const string LegacyOfficialSummerSkinId = "SkinExp.career_1.summer_cool";
    private const string OfficialSummerSkinId = "AuraToolsExp.career_1.summer_cool";
    private const string WunaCareerId = "Terrias_wuna_wuna";
    private const string LegacyWunaSkinId = "Terrias:Terrias_wuna_wuna:Terrias.Terrias_wuna_wuna.summer_cool";
    private const string WunaSkinId = "AuraToolsExp:Terrias_wuna_wuna:AuraToolsExp.Terrias_wuna_wuna.summer_cool";
    private const string ColumbinaCareerId = "Terrias_columbina_columbina";
    private const string LegacyColumbinaSkinId = "Terrias:Terrias_columbina_columbina:Terrias.Terrias_columbina_columbina.restore_colors";
    private const string ColumbinaSkinId = "AuraToolsExp:Terrias_columbina_columbina:AuraToolsExp.Terrias_columbina_columbina.restore_colors";
    private static ModConfig? currentConfig;
    private static bool initialized;
    private static bool migratingSelection;


    private static string lastInstallStatus = "Skin package not installed yet.";


    public static void Initialize(ModConfig modConfig)
    {
        currentConfig = modConfig;
        AuraToolsSkinSync.Initialize(modConfig);
        AuraToolsNativeSkinGroups.Register();
        AuraSkinRuntime.Initialize(modConfig, AuraToolsIds.ModId);
        if (!initialized)
        {
            initialized = true;
            AuraToolsConfigService.SubscribeModule(
                AuraToolModuleIds.Skin,
                ConfigureFromSettings);
        }

        RegisterHooks(modConfig);
        RegisterBundledPackage();
        ApplyModuleActivation(AuraToolsConfigService.Skin.Enabled);
    }

    internal static void ApplyModuleActivation(bool enabled)
    {
        if(initialized && currentConfig!=null)ConfigureFromSettings();
    }

    public static void RegisterBundledPackage()
    {
        if (currentConfig == null)
        {
            lastInstallStatus = "Skin package install skipped: ModConfig is unavailable.";
            return;
        }

        if (!AuraToolsConfigService.Skin.Enabled)
        {
            lastInstallStatus = "Bundled skin package install is disabled.";
            return;
        }

        var registered = AuraSkinRuntime.RegisterPackage(currentConfig, AuraToolsIds.ModId);
        lastInstallStatus = registered
            ? "Bundled skin package registered."
            : "Bundled skin package was rejected.";
        if (!registered)
        {
            AuraToolsLog.Warn("[Skin] bundled skin package was rejected.");
            return;
        }

        ConfigureFromSettings();

        var migrated = SkinRuntime.TryRemapSelection(OfficialCareerId, LegacyOfficialSummerSkinId, OfficialSummerSkinId);
        migrated |= SkinRuntime.TryRemapSelection(WunaCareerId, LegacyWunaSkinId, WunaSkinId);
        migrated |= SkinRuntime.TryRemapSelection(ColumbinaCareerId, LegacyColumbinaSkinId, ColumbinaSkinId);
        if (migrated)
        {
            AuraToolsLog.Info("[Skin] migrated legacy skin selections to AuraToolsExp ownership.");
            AuraToolsSkinSync.Queue();
        }
    }

    public static bool Reload()
    {
        if (currentConfig == null)
        {
            return false;
        }

        var reloaded = AuraSkinRuntime.Reload(currentConfig, AuraToolsIds.ModId);
        if (reloaded)
        {
            ConfigureFromSettings();
            AuraToolsSkinSync.Queue();
        }

        return reloaded;
    }

    public static string[] StatusLines()
    {
        var candidates = SkinRuntime.GetAllSkinCandidates();
        var semanticGroups = candidates
            .GroupBy(candidate => candidate.SemanticKey, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var summary = TextCatalog.Text("共享皮肤候选：{0}，语义分组：{1}，多提供者分组：{2}", candidates.Count, semanticGroups.Length, semanticGroups.Count(group => group.Count() > 1));
        var remote = new[]{AuraToolsSkinSync.Status}.Concat(SkinRuntime.RemoteStatusLines()).ToArray();
        if (remote.Length == 0)
        {
            return new[] { lastInstallStatus, summary, "No remote skin selections received." };
        }

        var lines = new string[remote.Length + 2];
        lines[0] = lastInstallStatus;
        lines[1] = summary;
        Array.Copy(remote, 0, lines, 2, remote.Length);
        return lines;
    }

    public static IReadOnlyList<SkinDefinition> CandidateDefinitions()
    {
        return SkinRuntime.GetAllSkinCandidates();
    }

    public static IReadOnlyList<SkinDefinition> CandidateDefinitions(string careerId)
    {
        return SkinRuntime.GetAllSkins(careerId);
    }

    public static IReadOnlyList<string> CandidateCareerIds()
    {
        return AuraSkin.Shared.Services.SkinRegistry.CareerIds
            .Concat(AuraSkin.Shared.Services.SkinSelectionStore.CareerIds)
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(candidate => candidate, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string SelectedQualifiedSkinId(string careerId)
    {
        return SkinRuntime.GetSelectedQualifiedSkinId(careerId);
    }

    internal static bool IsCandidateEnabled(string id) => AuraSkin.Shared.Services.SkinRegistry.FindQualified(id)!=null;

    internal static string SelectionStatus(string careerId)
    {
        if(!AuraToolsConfigService.Skin.Enabled)return TextCatalog.Text("模块已关闭，显示原始外观");
        var saved=AuraSkin.Shared.Services.SkinSelectionStore.Get(careerId);
        if(saved.Length==0 || SelectedQualifiedSkinId(careerId).Length>0)return "";
        return AuraToolsConfigService.Skin.IsCandidateEnabled(saved)
            ? TextCatalog.Text("已保存的皮肤暂不可用，显示原始外观") : TextCatalog.Text("已保存的皮肤已禁用，显示原始外观");
    }

    public static void Select(string careerId, string qualifiedSkinId)
    {
        if (AuraSkin.Shared.GameApi.CareerConfigApi.TryCreate(careerId, out var career) && career != null)
            SkinRuntime.Select(career, qualifiedSkinId);
    }

    public static void SetCandidateEnabled(string qualifiedSkinId, bool enabled)
    {
        var candidates = SkinRuntime.GetAllSkinCandidates();
        var candidate = candidates.FirstOrDefault(value => string.Equals(
            value.QualifiedSkinId,
            qualifiedSkinId,
            StringComparison.OrdinalIgnoreCase));
        if (candidate == null)
        {
            return;
        }

        var candidateIds = candidates
            .Select(candidate => candidate.QualifiedSkinId)
            .ToArray();
        AuraToolsConfigService.Skin.SetCandidateEnabled(qualifiedSkinId, enabled, candidateIds);
        AuraToolsConfigService.SaveSkin();

        ConfigureFromSettings();
    }

    public static void ReceiveRemoteSelection(SkinSelectionSnapshot snapshot)
    {
        if (!AuraToolsConfigService.Skin.Enabled
            || !AuraToolsConfigService.Skin.SyncRemote)
        {
            return;
        }

        var localPlayerId = PlayerManager.Instance?.PlayerId ?? "";
        if (!string.IsNullOrWhiteSpace(localPlayerId)
            && string.Equals(localPlayerId, snapshot.PlayerId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SkinRuntime.ApplyRemoteSelection(snapshot);
    }

    private static void RegisterHooks(ModConfig modConfig)
    {
        AuraToolsHookRegistry.After(modConfig, "TopBarUI.ChangeCareer", _ => AuraToolsSkinSync.Queue(), "Skin");
        AuraToolsHookRegistry.After(modConfig, "TopBarUI.ChangeCareerAvator", _ => AuraToolsSkinSync.Queue(), "Skin");
    }

    private static void ConfigureFromSettings()
    {
        if(migratingSelection || AuraToolsSkinProfile.IsCommitting)return;
        migratingSelection=true;
        try
        {
            AuraToolsSkinProfile.Recover();
            var candidates=SkinRuntime.GetAllSkinCandidates();
            if(AuraToolsConfigService.Skin.MigrateLegacyCandidateSelection(candidates.Select(candidate=>candidate.QualifiedSkinId)))
                AuraToolsConfigService.SaveSkin();
            AuraToolsSkinOverrideMigration.Run(candidates.Select(candidate=>candidate.TargetCareerId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            SkinRuntime.ConfigurePresentation(AuraToolsConfigService.Skin.Enabled,AuraToolsConfigService.Skin.ShowEntrySkinButton);
            SkinRuntime.ConfigureCandidateOverrides(AuraToolsConfigService.Skin.ResourceOverrides);
        }
        finally {migratingSelection=false;}
        AuraToolsSkinSync.Configure(AuraToolsConfigService.Skin.Enabled && AuraToolsConfigService.Skin.SyncRemote);
        AuraToolsSkinSync.Queue();
    }
}
