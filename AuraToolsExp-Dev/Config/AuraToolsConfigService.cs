using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraCg.Shared;
using AuraShared.Core;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Modules;
using Newtonsoft.Json;
using Witch.Mod;

namespace AuraToolsExp.Dll.Config;

public static class AuraToolsConfigService
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, long> Revisions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ReadOnlyConfigFiles =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, bool> LastModuleSaveResults = new(StringComparer.Ordinal);
    private static readonly AuraToolModuleConfigStore ModuleStore = new();
    private static AuraToolsLoggingSettings lastCommittedLogging = new();
    private static string committedRoot = "{}";

    public static AuraToolsRootConfig Root { get; internal set; } = new();

    public static AuraToolsAudioSettings Audio { get; internal set; } = new();

    public static AuraToolsMatchExperienceSettings MatchExperience { get; internal set; } = new();

    public static AuraToolsPixelEmojiSettings PixelEmoji { get; internal set; } = new();

    public static AuraToolsSkillCgSettings SkillCg { get; internal set; } = new();

    public static AuraToolsSkinSettings Skin { get; internal set; } = new();

    public static AuraToolsCardVisualSettings CardVisual { get; internal set; } = new();

    public static AuraToolsLoggingSettings Logging { get; internal set; } = new();

    public static PresetLibrarySettings PresetLibrary { get; internal set; } = new();

    public static ModHealthSettings ModHealth { get; internal set; } = new();

    public static LobbyStatusSettings LobbyStatus { get; internal set; } = new();

    public static AdventureArchiveSettings AdventureArchive { get; internal set; } = new();
    public static AuraToolsRandomRoleSettings RandomRole { get; internal set; } = new();

    public static string ModDirectory => AuraToolsPaths.PackageDirectory;

    public static string DataRootDirectory => AuraToolsPaths.DataRootDirectory;

    public static string ConfigDirectory => AuraToolsPaths.ConfigDirectory;

    public static string ModuleConfigDirectory =>
        AuraSharedPaths.OwnerSystemConfigDirectory(
            AuraToolsIds.ModId,
            AuraToolModuleConfigStore.ConfigSystem);

    public static string ResourceDirectory => AuraToolsPaths.ResourceDirectory;

    public static string AudioDirectory => AuraToolsPaths.AudioDirectory;

    public static string CgDirectory => AuraToolsPaths.CgDirectory;

    public static string SkinDirectory => AuraToolsPaths.SkinDirectory;

    public static string LogsDirectory => AuraToolsPaths.LogsDirectory;

    public static event Action? Changed;

    public static event Action? AudioChanged;

    public static event Action? MatchExperienceChanged;

    public static event Action? LoggingChanged;

    public static bool IsModuleConfigReadOnly(string moduleId)
    {
        lock (Gate)
        {
            return ModuleStore.IsReadOnly(moduleId);
        }
    }

    public static IDisposable SubscribeModule(string moduleId, Action changed)
    {
        return AuraToolConfigChangeBus.Subscribe(
            moduleId,
            _ => changed());
    }

    internal static void RequireLastModuleSaveSucceeded(string moduleId)
    {
        lock (Gate)
        {
            if (!LastModuleSaveResults.TryGetValue(moduleId ?? "", out var succeeded) || !succeeded)
            {
                throw new IOException(TextCatalog.Text("模块配置未能持久化：{0}", moduleId));
            }
        }
    }

    public static void Initialize(ModConfig config)
    {
        lock (Gate)
        {
            AuraToolsPaths.Initialize(config);
            ReloadNoLock();
            AuraToolsPerformanceSettings.PublishSharedOverride();
            AuraToolsLog.Info("[Config] package=" + ModDirectory + ", data=" + DataRootDirectory);
        }
    }

    public static void Reload()
    {
        lock (Gate)
        {
            ReloadNoLock();
            AuraToolsPerformanceSettings.PublishSharedOverride();
        }
        NotifyAllModules();
    }

    public static void SaveAll()
    {
        lock (Gate)
        {
            SaveAllNoLock();
            AuraToolsPerformanceSettings.PublishSharedOverride();
        }
        NotifyAllModules();
    }

    public static void SaveAudio()
    {
        SaveBattleBgm();
        SaveCardUseAudio();
        AudioChanged?.Invoke();
    }

    public static void SaveMatchExperience()
    {
        SaveStarterDeck();
        SaveCardRefresh();
        SaveFeast();
        SaveFeastCg();
        SaveSafeBox();
        SaveModSync();
        SaveDamageStatistics();
        SaveBattleReplay();
        SaveAutoBattle();
        MatchExperienceChanged?.Invoke();
    }

    public static void SavePixelEmoji()
    {
        PixelEmoji.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.PixelEmoji,
            PixelEmoji);
    }

    public static void SaveSkillCg()
    {
        SkillCg.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.SkillCg,
            SkillCg);
    }

    public static void SaveCardUseCg()
    {
        SkillCg.CardUseCg.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.CardUseCg,
            SkillCg.CardUseCg);
    }

    public static void SaveEventCg()
    {
        SkillCg.EventCg.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.EventCg,
            SkillCg.EventCg);
        SkillCg.EventCg.MarkDisabledStateCommitted();
    }

    public static void SaveSkin()
    {
        Skin.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.Skin,
            Skin);
    }

    public static void SaveLogging()
    {
        if (!TrySaveLogging(out var message))
        {
            AuraToolsLog.Warn("[Logging] " + message);
        }
    }

    public static bool TryUpdateLogging(
        Action<AuraToolsLoggingSettings> update,
        out string message)
    {
        if (update == null)
        {
            message = TextCatalog.Text("没有可保存的设置变更");
            return false;
        }

        AuraToolsLoggingSettings candidate;
        lock (Gate)
        {
            candidate = CloneLogging(Logging);
            try
            {
                update(candidate);
                candidate.Normalize();
            }
            catch (Exception ex)
            {
                message = TextCatalog.Text("设置无效：{0}", ex.Message);
                return false;
            }
        }
        return TryCommitLogging(candidate, out message);
    }

    public static bool TrySaveLogging(out string message)
    {
        AuraToolsLoggingSettings candidate;
        lock (Gate)
        {
            candidate = CloneLogging(Logging);
            candidate.Normalize();
        }
        return TryCommitLogging(candidate, out message);
    }

    public static void SavePresetLibrary()
    {
        PresetLibrary.Normalize();
        SaveModuleSetting(AuraToolModuleIds.PresetLibrary, PresetLibrary);
    }

    public static void SaveRandomRole() => SaveModuleSetting(AuraToolModuleIds.RandomRole, RandomRole);

    public static void SaveModHealth()
    {
        ModHealth.Normalize();
        SaveModuleSetting(AuraToolModuleIds.ModHealth, ModHealth);
    }

    public static void SaveLobbyStatus()
    {
        LobbyStatus.Normalize();
        SaveModuleSetting(AuraToolModuleIds.LobbyStatus, LobbyStatus);
    }

    public static void SaveAdventureArchive()
    {
        AdventureArchive.Normalize();
        SaveModuleSetting(AuraToolModuleIds.AdventureArchive, AdventureArchive);
    }

    public static void SaveBattleBgm()
    {
        Audio.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.BattleBgm,
            Audio.BattleBgm);
    }

    public static void SaveCardUseAudio()
    {
        Audio.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.CardUseAudio,
            Audio.CardUse);
    }

    public static void SaveVoice()
    {
        Audio.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.Voice,
            Audio.Voice);
    }

    public static void PersistVoiceMigration()
    {
        Audio.Normalize();
        lock (Gate)
        {
            if (!SaveModuleSettingNoNotify(AuraToolModuleIds.Voice, Audio.Voice, out _))
                throw new AuraToolsConfigCommitException(AuraToolModuleIds.Voice);
        }
    }

    public static void SaveCardVisual()
    {
        CardVisual.Normalize();
        SaveModuleSetting(
            AuraToolModuleIds.CardVisual,
            CardVisual);
    }

    public static void SaveAudioFeature(bool battleBgm)
    {
        if (battleBgm)
        {
            SaveBattleBgm();
        }
        else
        {
            SaveCardUseAudio();
        }
    }

    public static void SaveStarterDeck()
    {
        _ = TrySaveStarterDeck();
    }

    public static bool TrySaveStarterDeck()
    {
        MatchExperience.StarterDeck.Normalize();
        long revision;
        lock (Gate)
        {
            if (!SaveModuleSettingNoNotify(
                    AuraToolModuleIds.StarterDeck,
                    MatchExperience.StarterDeck,
                    out revision))
            {
                return false;
            }

        }

        AuraToolConfigChangeBus.Publish(AuraToolModuleIds.StarterDeck, revision);
        return true;
    }

    public static void SaveCardRefresh()
    {
        SaveMatchExperienceModule(
            AuraToolModuleIds.CardRefresh,
            MatchExperience.CardRefresh);
    }

    public static void SaveFeast()
    {
        MatchExperience.Feast.Normalize();
        SaveMatchExperienceModule(
            AuraToolModuleIds.Feast,
            MatchExperience.Feast);
    }

    public static void SaveFeastCg()
    {
        MatchExperience.Feast.Cg.Normalize();
        SaveMatchExperienceModule(
            AuraToolModuleIds.FeastCg,
            MatchExperience.Feast.Cg);
    }

    public static void SaveSafeBox()
    {
        SaveMatchExperienceModule(
            AuraToolModuleIds.SafeBox,
            MatchExperience.SafeBox);
    }

    public static void SaveModSync()
    {
        SaveMatchExperienceModule(
            AuraToolModuleIds.ModSync,
            MatchExperience.ModSync);
    }

    public static void SaveDamageStatistics()
    {
        MatchExperience.DamageMeter.Normalize();
        MatchExperience.MatchRecords.Enabled =
            MatchExperience.DamageMeter.Enabled
            || MatchExperience.MatchRecords.Replay.Enabled;
        SaveMatchExperienceModule(
            AuraToolModuleIds.DamageStatistics,
            MatchExperience.DamageMeter);
    }

    public static void SaveBattleReplay()
    {
        MatchExperience.MatchRecords.Replay.Normalize();
        MatchExperience.MatchRecords.Enabled =
            MatchExperience.DamageMeter.Enabled
            || MatchExperience.MatchRecords.Replay.Enabled;
        SaveMatchExperienceModule(
            AuraToolModuleIds.BattleReplay,
            MatchExperience.MatchRecords.Replay);
    }

    public static void SaveAutoBattle()
    {
        MatchExperience.AutoBattle.Normalize();
        SaveMatchExperienceModule(
            AuraToolModuleIds.AutoBattle,
            MatchExperience.AutoBattle);
    }

    private static void NotifyAllModules()
    {
        foreach (var moduleId in AuraToolModuleIds.Persisted)
        {
            AuraToolConfigChangeBus.Publish(moduleId, 0);
        }
        AudioChanged?.Invoke();
        MatchExperienceChanged?.Invoke();
        LoggingChanged?.Invoke();
        Changed?.Invoke();
    }

    public static string ResolveConfiguredPath(string relativeOrAbsolute)
    {
        return AuraToolsPaths.ResolveConfiguredPath(relativeOrAbsolute);
    }

    public static string ResolveModPath(string relativeOrAbsolute)
    {
        return ResolveConfiguredPath(relativeOrAbsolute);
    }

    public static string ToDataRelativePath(string absoluteOrRelative)
    {
        return AuraToolsPaths.ToDataRelativePath(absoluteOrRelative);
    }

    public static string ToModRelativePath(string absoluteOrRelative)
    {
        return ToDataRelativePath(absoluteOrRelative);
    }

    private static void ReloadNoLock()
    {
        Revisions.Clear();
        ReadOnlyConfigFiles.Clear();
        LastModuleSaveResults.Clear();
        ModuleStore.Reset();
        Root = LoadOrDefault(AuraToolsIds.RootConfigFileName, new AuraToolsRootConfig());
        Root.Normalize();
        Root.Audio.Enabled = true;
        Root.MatchExperience.Enabled = true;
        Root.PixelEmoji.Enabled = true;
        Root.SkillCg.Enabled = true;
        Root.Skin.Enabled = true;
        Root.CardVisual.Enabled = true;
        Root.Logging.Enabled = true;
        committedRoot = JsonConvert.SerializeObject(Root);
        Audio = LoadOrDefault(Root.Audio.ConfigFile, new AuraToolsAudioSettings());
        MatchExperience = LoadOrDefault(Root.MatchExperience.ConfigFile, new AuraToolsMatchExperienceSettings());
        PixelEmoji = LoadOrDefault(Root.PixelEmoji.ConfigFile, new AuraToolsPixelEmojiSettings());
        SkillCg = LoadOrDefault(Root.SkillCg.ConfigFile, new AuraToolsSkillCgSettings());
        Skin = LoadOrDefault(Root.Skin.ConfigFile, new AuraToolsSkinSettings());
        CardVisual = LoadOrDefault(Root.CardVisual.ConfigFile, new AuraToolsCardVisualSettings());
        Logging = LoadOrDefault(Root.Logging.ConfigFile, new AuraToolsLoggingSettings());

        Audio.Normalize();
        MatchExperience.Normalize();
        PixelEmoji.Normalize();
        SkillCg.Normalize();
        Skin.Normalize();
        CardVisual.Normalize();
        Logging.Normalize();

        var migrated = 0;
        Audio.BattleBgm = LoadModuleSetting(
            AuraToolModuleIds.BattleBgm,
            Audio.BattleBgm,
            ref migrated);
        Audio.CardUse = LoadModuleSetting(
            AuraToolModuleIds.CardUseAudio,
            Audio.CardUse,
            ref migrated);
        Audio.Voice = LoadModuleSetting(
            AuraToolModuleIds.Voice,
            Audio.Voice,
            ref migrated);
        MatchExperience.StarterDeck = LoadModuleSetting(
            AuraToolModuleIds.StarterDeck,
            MatchExperience.StarterDeck,
            ref migrated);
        MatchExperience.CardRefresh = LoadModuleSetting(
            AuraToolModuleIds.CardRefresh,
            MatchExperience.CardRefresh,
            ref migrated);
        MatchExperience.Feast = LoadModuleSetting(
            AuraToolModuleIds.Feast,
            MatchExperience.Feast,
            ref migrated);
        MatchExperience.Feast.Normalize();
        MatchExperience.Feast.Cg = LoadModuleSetting(
            AuraToolModuleIds.FeastCg,
            MatchExperience.Feast.Cg,
            ref migrated);
        MatchExperience.SafeBox = LoadModuleSetting(
            AuraToolModuleIds.SafeBox,
            MatchExperience.SafeBox,
            ref migrated);
        MatchExperience.ModSync = LoadModuleSetting(
            AuraToolModuleIds.ModSync,
            MatchExperience.ModSync,
            ref migrated);

        var legacyStatistics = MatchExperience.MatchRecords.Statistics;
        legacyStatistics.Enabled = MatchExperience.MatchRecords.Enabled
                                   && legacyStatistics.Enabled;
        var legacyReplay = MatchExperience.MatchRecords.Replay;
        legacyReplay.Enabled = MatchExperience.MatchRecords.Enabled
                               && legacyReplay.Enabled;
        MatchExperience.MatchRecords.Statistics = LoadModuleSetting(
            AuraToolModuleIds.DamageStatistics,
            legacyStatistics,
            ref migrated);
        MatchExperience.MatchRecords.Replay = LoadModuleSetting(
            AuraToolModuleIds.BattleReplay,
            legacyReplay,
            ref migrated);
        MatchExperience.MatchRecords.Enabled =
            MatchExperience.MatchRecords.Statistics.Enabled
            || MatchExperience.MatchRecords.Replay.Enabled;
        MatchExperience.AutoBattle = LoadModuleSetting(
            AuraToolModuleIds.AutoBattle,
            MatchExperience.AutoBattle,
            ref migrated);
        PixelEmoji = LoadModuleSetting(
            AuraToolModuleIds.PixelEmoji,
            PixelEmoji,
            ref migrated);
        SkillCg = LoadModuleSetting(
            AuraToolModuleIds.SkillCg,
            SkillCg,
            ref migrated);
        SkillCg.CardUseCg = LoadModuleSetting(
            AuraToolModuleIds.CardUseCg,
            SkillCg.CardUseCg,
            ref migrated);
        if (SkillCg.TryImportLegacySettlementCg(MatchExperience.DamageMeter.TakeLegacySettlementCg()))
        {
            migrated++;
        }
        SkillCg.EventCg = LoadModuleSetting(
            AuraToolModuleIds.EventCg,
            SkillCg.EventCg,
            ref migrated);
        // Clear an older persisted enable flag once, retaining all scene values.
        // Future-schema documents keep their existing read-only protection.
        if (SkillCg.EventCg.RequiresDisabledStateCommit
            && !ModuleStore.IsReadOnly(AuraToolModuleIds.EventCg))
            SaveEventCg();
        Skin = LoadModuleSetting(
            AuraToolModuleIds.Skin,
            Skin,
            ref migrated);
        CardVisual = LoadModuleSetting(
            AuraToolModuleIds.CardVisual,
            CardVisual,
            ref migrated);
        Logging = LoadModuleSetting(
            AuraToolModuleIds.FileLogging,
            Logging,
            ref migrated);
        PresetLibrary = LoadModuleSetting(
            AuraToolModuleIds.PresetLibrary,
            PresetLibrary,
            ref migrated);
        ModHealth = LoadModuleSetting(
            AuraToolModuleIds.ModHealth,
            ModHealth,
            ref migrated);
        LobbyStatus = LoadModuleSetting(
            AuraToolModuleIds.LobbyStatus,
            LobbyStatus,
            ref migrated);
        AdventureArchive = LoadModuleSetting(
            AuraToolModuleIds.AdventureArchive,
            AdventureArchive,
            ref migrated);
        RandomRole = LoadModuleSetting(AuraToolModuleIds.RandomRole, new AuraToolsRandomRoleSettings(), ref migrated);

        Audio.Normalize();
        MatchExperience.Normalize();
        PixelEmoji.Normalize();
        SkillCg.Normalize();
        Skin.Normalize();
        CardVisual.Normalize();
        Logging.Normalize();
        lastCommittedLogging = CloneLogging(Logging);
        PresetLibrary.Normalize();
        ModHealth.Normalize();
        LobbyStatus.Normalize();
        AdventureArchive.Normalize();
        if (migrated > 0)
        {
            AuraToolsLog.Info(
                "[Config] migrated legacy aggregate settings into module files: "
                + migrated);
        }
    }

    private static void SaveAllNoLock()
    {
        SaveModule(Root, AuraToolsIds.RootConfigFileName);
        // Legacy aggregate files remain read-only migration inputs. Each
        // module has exactly one authoritative persisted document.
        SaveAllModuleSettingsNoLock();
    }

    private static T LoadModuleSetting<T>(
        string moduleId,
        T fallback,
        ref int migratedCount)
    {
        var value = ModuleStore.Load(moduleId, fallback, out var migrated);
        if (migrated)
        {
            migratedCount++;
            if (!ModuleStore.Save(moduleId, value, out _)) throw new AuraToolsConfigCommitException(moduleId);
            if (value is AuraToolsEventCgSettings eventCg) eventCg.MarkDisabledStateCommitted();
        }
        return value;
    }

    private static void SaveAllModuleSettingsNoLock()
    {
        SaveModuleSetting(
            AuraToolModuleIds.BattleBgm,
            Audio.BattleBgm);
        SaveModuleSetting(
            AuraToolModuleIds.CardUseAudio,
            Audio.CardUse);
        SaveModuleSetting(
            AuraToolModuleIds.Voice,
            Audio.Voice);
        SaveModuleSetting(
            AuraToolModuleIds.StarterDeck,
            MatchExperience.StarterDeck);
        SaveModuleSetting(
            AuraToolModuleIds.CardRefresh,
            MatchExperience.CardRefresh);
        SaveModuleSetting(
            AuraToolModuleIds.Feast,
            MatchExperience.Feast);
        SaveModuleSetting(
            AuraToolModuleIds.FeastCg,
            MatchExperience.Feast.Cg);
        SaveModuleSetting(
            AuraToolModuleIds.SafeBox,
            MatchExperience.SafeBox);
        SaveModuleSetting(
            AuraToolModuleIds.ModSync,
            MatchExperience.ModSync);
        SaveModuleSetting(
            AuraToolModuleIds.DamageStatistics,
            MatchExperience.DamageMeter);
        SaveModuleSetting(
            AuraToolModuleIds.BattleReplay,
            MatchExperience.MatchRecords.Replay);
        SaveModuleSetting(
            AuraToolModuleIds.AutoBattle,
            MatchExperience.AutoBattle);
        SaveModuleSetting(
            AuraToolModuleIds.PixelEmoji,
            PixelEmoji);
        SaveModuleSetting(
            AuraToolModuleIds.SkillCg,
            SkillCg);
        SaveModuleSetting(
            AuraToolModuleIds.CardUseCg,
            SkillCg.CardUseCg);
        SaveModuleSetting(
            AuraToolModuleIds.EventCg,
            SkillCg.EventCg);
        SaveModuleSetting(
            AuraToolModuleIds.Skin,
            Skin);
        SaveModuleSetting(
            AuraToolModuleIds.CardVisual,
            CardVisual);
        SaveModuleSetting(
            AuraToolModuleIds.FileLogging,
            Logging);
        SaveModuleSetting(
            AuraToolModuleIds.PresetLibrary,
            PresetLibrary);
        SaveModuleSetting(
            AuraToolModuleIds.ModHealth,
            ModHealth);
        SaveModuleSetting(
            AuraToolModuleIds.LobbyStatus,
            LobbyStatus);
        SaveModuleSetting(
            AuraToolModuleIds.AdventureArchive,
            AdventureArchive);
        SaveRandomRole();
    }

    private static void SaveMatchExperienceModule<T>(string moduleId, T settings)
    {
        SaveModuleSetting(
            moduleId,
            settings);
    }

    private static void SaveModuleSetting<T>(
        string moduleId,
        T settings)
    {
        long revision;
        lock (Gate)
        {
            if (!SaveModuleSettingNoNotify(moduleId, settings, out revision))
            {
                LastModuleSaveResults[moduleId] = false;
                MatchExperience.MatchRecords.Enabled = MatchExperience.MatchRecords.Statistics.Enabled
                    || MatchExperience.MatchRecords.Replay.Enabled;
                throw new AuraToolsConfigCommitException(moduleId);
            }
            LastModuleSaveResults[moduleId] = true;
        }
        AuraToolConfigChangeBus.Publish(moduleId, revision);
    }

    private static bool SaveModuleSettingNoNotify<T>(
        string moduleId,
        T settings,
        out long revision)
    {
        var saved = ModuleStore.Save(moduleId, settings, out revision);
        LastModuleSaveResults[moduleId] = saved;
        return saved;
    }

    private static bool TryCommitLogging(
        AuraToolsLoggingSettings candidate,
        out string message)
    {
        long revision;
        lock (Gate)
        {
            if (!ModuleStore.Save(
                    AuraToolModuleIds.FileLogging,
                    candidate,
                    out revision))
            {
                LastModuleSaveResults[AuraToolModuleIds.FileLogging] = false;
                Logging = CloneLogging(lastCommittedLogging);
                message = ModuleStore.IsReadOnly(AuraToolModuleIds.FileLogging)
                    ? TextCatalog.Text("配置由更高版本创建，当前版本只能读取，未覆盖原文件")
                    : TextCatalog.Text("写入模块配置失败，已恢复上一次保存的设置");
                return false;
            }

            Logging = candidate;
            lastCommittedLogging = CloneLogging(candidate);
            LastModuleSaveResults[AuraToolModuleIds.FileLogging] = true;
        }

        AuraToolConfigChangeBus.Publish(AuraToolModuleIds.FileLogging, revision);
        AuraToolsPerformanceSettings.PublishSharedOverride();
        LoggingChanged?.Invoke();
        message = TextCatalog.Text("已保存");
        return true;
    }

    private static AuraToolsLoggingSettings CloneLogging(
        AuraToolsLoggingSettings source)
    {
        return JsonConvert.DeserializeObject<AuraToolsLoggingSettings>(
                   JsonConvert.SerializeObject(source))
               ?? new AuraToolsLoggingSettings();
    }

    private static T LoadOrDefault<T>(string fileName, T fallback)
    {
        var safeName = SafeConfigFileName(fileName);
        var bundled = LoadBundledOrDefault(safeName, fallback);
        var snapshot = AuraSharedConfigStore.ReadOwner(
            AuraToolsIds.ModId,
            AuraToolsPaths.ConfigSystem,
            safeName,
            bundled);
        Revisions[safeName] = snapshot.Revision;
        if (snapshot.Found
            && AuraToolsConfigSchemaPolicy.IsNewer(
                snapshot.SchemaVersion,
                snapshot.Value,
                fallback))
        {
            ReadOnlyConfigFiles.Add(safeName);
            AuraToolsLog.Warn(
                "Config uses a newer schema and was opened read-only: "
                + safeName
                + "; envelope=" + snapshot.SchemaVersion
                + "; value="
                + AuraToolsConfigSchemaPolicy.ReadValueVersion(snapshot.Value)
                + "; supported="
                + AuraToolsConfigSchemaPolicy.ReadValueVersion(fallback));
            return bundled;
        }
        return snapshot.Value;
    }

    private static T LoadBundledOrDefault<T>(string fileName, T fallback)
    {
        try
        {
            var path = Path.Combine(AuraToolsPaths.BundledConfigDirectory, fileName);
            return File.Exists(path)
                ? JsonConvert.DeserializeObject<T>(File.ReadAllText(path)) ?? fallback
                : fallback;
        }
        catch (Exception ex)
        {
            AuraToolsLog.Warn("Failed to load bundled config " + fileName + ": " + ex.Message);
            return fallback;
        }
    }

    private static void SaveModule<T>(T value, string fileName)
    {
        lock (Gate)
        {
            var safeName = SafeConfigFileName(fileName);
            if (ReadOnlyConfigFiles.Contains(safeName))
            {
                AuraToolsLog.Warn(
                    "Refusing to overwrite newer read-only config: "
                    + safeName);
                JsonConvert.PopulateObject(committedRoot, Root, new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
                throw new AuraToolsConfigCommitException(safeName);
            }
            var expectedRevision = Revisions.TryGetValue(safeName, out var revision) ? revision : 0;
            var result = AuraSharedConfigStore.WriteOwner(
                AuraToolsIds.ModId,
                AuraToolsPaths.ConfigSystem,
                safeName,
                value,
                expectedRevision,
                schemaVersion:
                    AuraToolsConfigSchemaPolicy.CurrentEnvelopeVersion);
            if (!result.Success)
            {
                AuraToolsLog.Warn("Failed to save config " + safeName + ": " + result.Message);
                JsonConvert.PopulateObject(committedRoot, Root, new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
                throw new AuraToolsConfigCommitException(safeName);
            }

            Revisions[safeName] = result.Revision;
            committedRoot = JsonConvert.SerializeObject(Root);
        }
    }

    private static string SafeConfigFileName(string fileName)
    {
        var safe = Path.GetFileName((fileName ?? "").Trim());
        return string.IsNullOrWhiteSpace(safe) ? AuraToolsIds.RootConfigFileName : safe;
    }

}
