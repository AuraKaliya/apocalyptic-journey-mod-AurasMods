using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using AuraCg.Shared;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.AdventureArchive;
using AuraToolsExp.Dll.Features.Audio;
using AuraToolsExp.Dll.Features.AutoBattle;
using AuraToolsExp.Dll.Features.CardRefresh;
using AuraToolsExp.Dll.Features.CardVisual;
using AuraToolsExp.Dll.Features.Cg;
using AuraToolsExp.Dll.Features.DamageMeter;
using AuraToolsExp.Dll.Features.Diagnostics;
using AuraToolsExp.Dll.Features.Feast;
using AuraToolsExp.Dll.Features.Logging;
using AuraToolsExp.Dll.Features.LobbyStatus;
using AuraToolsExp.Dll.Features.MatchRecords;
using AuraToolsExp.Dll.Features.ModHealth;
using AuraToolsExp.Dll.Features.ModSync;
using AuraToolsExp.Dll.Features.PixelEmoji;
using AuraToolsExp.Dll.Features.PresetLibrary;
using AuraToolsExp.Dll.Features.SafeBox;
using AuraToolsExp.Dll.Features.SkillCg;
using AuraToolsExp.Dll.Features.Skin;
using AuraToolsExp.Dll.Features.StarterDeck;
using AuraToolsExp.Dll.Features.CustomCards;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Modules.Contracts;

namespace AuraToolsExp.Dll.Modules;

internal static class AuraToolsBuiltInModules
{
    public static IReadOnlyList<IAuraToolModule> Create()
    {
        return new IAuraToolModule[]
        {
            FileLoggingModule(),
            SkinModule(),
            CardVisualModule(),
            BattleBgmModule(),
            CardUseAudioModule(),
            VoiceModule(),
            StarterDeckModule(),
            RandomRoleModule(),
            CustomCardsModule(),
            FeastModule(),
            FeastCgModule(),
            SafeBoxModule(),
            CardRefreshModule(),
            PixelEmojiModule(),
            AutoBattleModule(),
            ModSyncModule(),
            LobbyStatusModule(),
            DamageStatisticsModule(),
            BattleReplayModule(),
            AdventureArchiveModule(),
            DiagnosticsModule(),
            SkillCgModule(),
            CardUseCgModule(),
            EventCgModule(),
            PresetLibraryModule(),
            ModHealthModule()
        };
    }

    private static IAuraToolModule FileLoggingModule()
    {
        return Module(
            AuraToolModuleIds.FileLogging,
            "system",
            610,
            10,
            TextCatalog.Text("文件日志"),
            TextCatalog.Text("将工具运行信息写入独立日志文件。"),
            context => AuraToolsFileLogRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.Logging.Enabled,
            enabled =>
            {
                AuraToolsConfigService.Logging.Enabled = enabled;
                AuraToolsConfigService.SaveLogging();
            },
            () => State(
                AuraToolModuleIds.FileLogging,
                AuraToolsConfigService.Logging.Enabled,
                TextCatalog.Text("{0} 及以上", AuraToolsConfigService.Logging.MinimumLevel)),
            AuraToolsLoggingSettingsPage.Show,
            new[] { TextCatalog.Text("日志"), "log", TextCatalog.Text("诊断") });
    }

    private static IAuraToolModule RandomRoleModule() => Module(
        AuraToolModuleIds.RandomRole, "gameplay", 112, 39,
        TextCatalog.Text("天选模式"), TextCatalog.Text("角色与使魔均可选择问号，在房主开始冒险时独立随机揭晓。"),
        context => Features.RandomRole.AuraToolsRandomRoleRuntime.Initialize(context.ModConfig),
        () => AuraToolsConfigService.RandomRole.Enabled,
        enabled => { AuraToolsConfigService.RandomRole.Enabled = enabled; AuraToolsConfigService.SaveRandomRole(); },
        () => State(AuraToolModuleIds.RandomRole, AuraToolsConfigService.RandomRole.Enabled,
            TextCatalog.Text("从当前可选角色和使魔中独立等概率抽取")),
        null, new[] { TextCatalog.Text("天选模式"), TextCatalog.Text("角色") });

    private static IAuraToolModule CustomCardsModule()
    {
        return Module(AuraToolModuleIds.CustomCards, "gameplay", 115, 35,
            TextCatalog.Text("卡牌工坊"), TextCatalog.Text("设计卡牌效果、绘制卡面并制作到仓库。"),
            context => CustomCardArtworkRuntime.Initialize(context.ModConfig),
            () => true, _ => { },
            () => State(AuraToolModuleIds.CustomCards, true, TextCatalog.Text("设计稿与成品独立保存")),
            CustomCardWorkshop.Show, new[] { TextCatalog.Text("自建"), TextCatalog.Text("卡牌"), TextCatalog.Text("创造魔法"), TextCatalog.Text("编辑"), TextCatalog.Text("像素"), TextCatalog.Text("条件"), TextCatalog.Text("蓝图"), TextCatalog.Text("模板"), TextCatalog.Text("节点") },
            showEnableControl: false, iconKey: AuraToolModuleIds.StarterDeck);
    }

    private static IAuraToolModule SkinModule()
    {
        return Module(
            AuraToolModuleIds.Skin,
            "presentation",
            210,
            20,
            TextCatalog.Text("角色皮肤"),
            TextCatalog.Text("选择角色外观并预览动作。"),
            context => AuraToolsSkinRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.Skin.Enabled,
            enabled =>
            {
                AuraToolsConfigService.Skin.Enabled = enabled;
                AuraToolsConfigService.SaveSkin();
                if (enabled)
                {
                    AuraToolsSkinRuntime.RegisterBundledPackage();
                    AuraToolsSkinRuntime.Reload();
                }
            },
            () =>
            {
                var candidates = AuraToolsSkinRuntime.CandidateDefinitions();
                var enabledCount = candidates.Count(candidate =>
                    AuraToolsSkinRuntime.IsCandidateEnabled(
                        candidate.QualifiedSkinId));
                return State(
                    AuraToolModuleIds.Skin,
                    AuraToolsConfigService.Skin.Enabled,
                    TextCatalog.Text("已启用 {0}/{1} 个皮肤", enabledCount, candidates.Count),
                    candidates.Count);
            },
            AuraToolsSkinEditor.Show,
            new[] { TextCatalog.Text("皮肤"), TextCatalog.Text("角色"), TextCatalog.Text("外观") });
    }

    private static IAuraToolModule CardVisualModule()
    {
        return Module(
            AuraToolModuleIds.CardVisual,
            "presentation",
            215,
            21,
            TextCatalog.Text("卡牌视觉"),
            TextCatalog.Text("按逐卡白名单配置卡框主题与动态效果。"),
            context => AuraToolsCardVisualRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.CardVisual.Enabled,
            enabled =>
            {
                AuraToolsConfigService.CardVisual.Enabled = enabled;
                AuraToolsConfigService.SaveCardVisual();
                AuraToolsCardVisualRuntime.ApplyModuleActivation(enabled);
            },
            () => State(
                AuraToolModuleIds.CardVisual,
                AuraToolsConfigService.CardVisual.Enabled,
                TextCatalog.Text("主题 {0} 个 · 卡框 {1} 条 · 动效 {2} 条", AuraToolsCardVisualRegistry.Themes.Count, AuraToolsConfigService.CardVisual.Themes.Values.Sum(value => value.Cards.Count), AuraToolsCardVisualRuntime.EffectiveDynamicEffects().Count),
                AuraToolsConfigService.CardVisual.Themes.Values.Sum(value => value.Cards.Count)
                + AuraToolsCardVisualRuntime.EffectiveDynamicEffects().Count),
            AuraToolsCardVisualEditor.Show,
            new[] { TextCatalog.Text("卡框"), TextCatalog.Text("卡面"), TextCatalog.Text("主题"), TextCatalog.Text("动态效果"), TextCatalog.Text("稀有度"), TextCatalog.Text("卡包") });
    }

    private static IAuraToolModule BattleBgmModule()
    {
        return Module(
            AuraToolModuleIds.BattleBgm,
            "presentation",
            220,
            30,
            TextCatalog.Text("战斗背景音乐"),
            TextCatalog.Text("替换战斗音乐，并可按角色设置不同曲目。"),
            context => AuraToolsAudioRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.Audio.BattleBgm.Enabled,
            enabled =>
            {
                AuraToolsConfigService.Audio.BattleBgm.Enabled = enabled;
                AuraToolsConfigService.SaveBattleBgm();
            },
            () => State(
                AuraToolModuleIds.BattleBgm,
                AuraToolsConfigService.Audio.BattleBgm.Enabled,
                AudioModeSummary(AuraToolsConfigService.Audio.BattleBgm)),
            AuraToolsAudioSettingsPage.ShowBattleBgm,
            new[] { TextCatalog.Text("音乐"), "BGM", TextCatalog.Text("音频") });
    }

    private static IAuraToolModule CardUseAudioModule()
    {
        return Module(
            AuraToolModuleIds.CardUseAudio,
            "presentation",
            230,
            31,
            TextCatalog.Text("出牌音效"),
            TextCatalog.Text("替换卡牌使用音效，并可按角色设置。"),
            context => AuraToolsAudioRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.Audio.CardUse.Enabled,
            enabled =>
            {
                AuraToolsConfigService.Audio.CardUse.Enabled = enabled;
                AuraToolsConfigService.SaveCardUseAudio();
            },
            () => State(
                AuraToolModuleIds.CardUseAudio,
                AuraToolsConfigService.Audio.CardUse.Enabled,
                AudioModeSummary(AuraToolsConfigService.Audio.CardUse)),
            AuraToolsAudioSettingsPage.ShowCardUse,
            new[] { TextCatalog.Text("音效"), TextCatalog.Text("出牌"), TextCatalog.Text("音频") });
    }

    private static IAuraToolModule VoiceModule()
    {
        return Module(
            AuraToolModuleIds.Voice,
            "presentation",
            240,
            32,
            TextCatalog.Text("角色语音"),
            TextCatalog.Text("按稳定信号、阶段和动作管理角色语音。"),
            context => AuraToolsAudioRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.Audio.Voice.Enabled,
            enabled =>
            {
                AuraToolsConfigService.Audio.Voice.Enabled = enabled;
                AuraToolsConfigService.SaveVoice();
                AuraToolsAudioRuntime.RegisterProviders();
            },
            () => State(
                AuraToolModuleIds.Voice,
                AuraToolsConfigService.Audio.Voice.Enabled,
                TextCatalog.Text("语音绑定 {0} 条", AuraToolsConfigService.Audio.Voice.Bindings.Count),
                AuraToolsConfigService.Audio.Voice.Bindings.Count),
            AuraToolsVoiceSettingsPage.Show,
            new[] { TextCatalog.Text("语音"), TextCatalog.Text("角色"), TextCatalog.Text("技能"), TextCatalog.Text("低血量"), TextCatalog.Text("结算") });
    }

    private static IAuraToolModule StarterDeckModule()
    {
        return Module(
            AuraToolModuleIds.StarterDeck,
            "gameplay",
            110,
            40,
            TextCatalog.Text("自定义开局"),
            TextCatalog.Text("为世界推演配置全局或按角色的开局卡牌与遗物。"),
            context => AuraToolsStarterDeckRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.MatchExperience.StarterDeck.Enabled,
            enabled =>
            {
                AuraToolsConfigService.MatchExperience.StarterDeck.Enabled = enabled;
                AuraToolsConfigService.SaveStarterDeck();
            },
            () =>
            {
                var settings = AuraToolsConfigService.MatchExperience.StarterDeck;
                var summary = settings.Mode == StarterDeckModes.RoleSpecific
                    ? TextCatalog.Text("按角色覆盖 {0} 个", settings.Roles.Count)
                    : TextCatalog.Text("全局 · 卡牌 {0}/15 · 遗物 {1}/6", settings.GlobalProfile.CardIds.Count, settings.GlobalProfile.RelicIds.Count);
                return State(
                    AuraToolModuleIds.StarterDeck,
                    settings.Enabled,
                    summary,
                    settings.Roles.Count);
            },
            AuraToolsStarterDeckSettingsPage.Show,
            new[] { TextCatalog.Text("自定义开局"), TextCatalog.Text("开局卡组"), TextCatalog.Text("遗物"), TextCatalog.Text("卡组"), TextCatalog.Text("世界推演") });
    }

    private static IAuraToolModule CardRefreshModule()
    {
        return Module(
            AuraToolModuleIds.CardRefresh,
            "gameplay",
            120,
            60,
            TextCatalog.Text("卡牌刷新"),
            TextCatalog.Text("在战斗奖励选牌时提供一次重新抽取。"),
            context => AuraToolsCardRefreshRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.MatchExperience.CardRefresh.Enabled,
            enabled =>
            {
                AuraToolsConfigService.MatchExperience.CardRefresh.Enabled = enabled;
                AuraToolsConfigService.SaveCardRefresh();
            },
            () => State(
                AuraToolModuleIds.CardRefresh,
                AuraToolsConfigService.MatchExperience.CardRefresh.Enabled,
                TextCatalog.Text("战斗奖励选牌可刷新")),
            null,
            new[] { TextCatalog.Text("卡牌"), TextCatalog.Text("奖励"), TextCatalog.Text("刷新") });
    }

    private static IAuraToolModule FeastModule()
    {
        return Module(
            AuraToolModuleIds.Feast,
            "gameplay",
            130,
            50,
            TextCatalog.Text("一键美餐"),
            TextCatalog.Text("进食一次后自动处理剩余食物。"),
            context => AuraToolsFeastRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.MatchExperience.Feast.Enabled,
            enabled =>
            {
                AuraToolsConfigService.MatchExperience.Feast.Enabled = enabled;
                AuraToolsConfigService.SaveFeast();
                AuraToolModuleHost.RefreshState(AuraToolModuleIds.FeastCg);
            },
            () => State(
                AuraToolModuleIds.Feast,
                AuraToolsConfigService.MatchExperience.Feast.Enabled,
                TextCatalog.Text("单次最多处理 {0} 份食物", AuraToolsConfigService.MatchExperience.Feast.MaxBatchCount)),
            null,
            new[] { TextCatalog.Text("食物"), TextCatalog.Text("美餐"), TextCatalog.Text("自动进食") });
    }

    private static IAuraToolModule FeastCgModule()
    {
        return Module(
            AuraToolModuleIds.FeastCg,
            "presentation",
            240,
            51,
            TextCatalog.Text("美餐 CG"),
            TextCatalog.Text("在一键美餐完成后播放按角色配置的 CG。"),
            null,
            () => AuraToolsConfigService.MatchExperience.Feast.Cg.Enabled,
            enabled =>
            {
                AuraToolsConfigService.MatchExperience.Feast.Cg.Enabled = enabled;
                AuraToolsConfigService.SaveFeastCg();
            },
            FeastCgState,
            null,
            new[] { TextCatalog.Text("美餐"), "CG", TextCatalog.Text("食物"), TextCatalog.Text("角色"), TextCatalog.Text("表现资源") },
            visible: false);
    }

    private static IAuraToolModule SafeBoxModule()
    {
        return Module(
            AuraToolModuleIds.SafeBox,
            "gameplay",
            140,
            70,
            TextCatalog.Text("随身保险箱"),
            TextCatalog.Text("在冒险顶部栏直接打开保险箱。"),
            context => AuraToolsSafeBoxRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.MatchExperience.SafeBox.Enabled,
            enabled =>
            {
                AuraToolsConfigService.MatchExperience.SafeBox.Enabled = enabled;
                AuraToolsConfigService.SaveSafeBox();
            },
            () => State(
                AuraToolModuleIds.SafeBox,
                AuraToolsConfigService.MatchExperience.SafeBox.Enabled,
                TextCatalog.Text("冒险顶部栏显示入口")),
            null,
            new[] { TextCatalog.Text("保险箱"), TextCatalog.Text("仓库"), TextCatalog.Text("冒险") });
    }

    private static IAuraToolModule PixelEmojiModule()
    {
        return Module(
            AuraToolModuleIds.PixelEmoji,
            "presentation",
            240,
            80,
            TextCatalog.Text("像素表情"),
            TextCatalog.Text("制作并收藏可在冒险中使用的像素表情。"),
            context => AuraToolsPixelEmojiRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.PixelEmoji.Enabled,
            enabled =>
            {
                AuraToolsConfigService.PixelEmoji.Enabled = enabled;
                AuraToolsConfigService.SavePixelEmoji();
            },
            () =>
            {
                var items = PixelEmojiLibraryStore.GetItems();
                return NetworkState(
                    AuraToolModuleIds.PixelEmoji,
                    AuraToolsConfigService.PixelEmoji.Enabled,
                    TextCatalog.Text("作品 {0} · 收藏 {1}", items.Count, AuraToolsConfigService.PixelEmoji.FavoriteIds.Count),
                    items.Count);
            },
            PixelEmojiWorkshop.Show,
            new[] { TextCatalog.Text("表情"), TextCatalog.Text("像素"), TextCatalog.Text("工坊") });
    }

    private static IAuraToolModule ModSyncModule()
    {
        return Module(
            AuraToolModuleIds.ModSync,
            "multiplayer",
            510,
            100,
            TextCatalog.Text("MOD 配置同步"),
            TextCatalog.Text("在联机大厅同步房主的 MOD 启用状态。"),
            context => AuraToolsModSyncRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.MatchExperience.ModSync.Enabled,
            enabled =>
            {
                AuraToolsConfigService.MatchExperience.ModSync.Enabled = enabled;
                AuraToolsConfigService.SaveModSync();
            },
            () => NetworkState(
                AuraToolModuleIds.ModSync,
                AuraToolsConfigService.MatchExperience.ModSync.Enabled,
                TextCatalog.Text("联机大厅由房主发起同步")),
            null,
            new[] { TextCatalog.Text("联机"), "MOD", TextCatalog.Text("同步"), TextCatalog.Text("房主") });
    }

    private static IAuraToolModule LobbyStatusModule()
    {
        return Module(
            AuraToolModuleIds.LobbyStatus,
            "multiplayer",
            520,
            101,
            TextCatalog.Text("大厅状态面板"),
            TextCatalog.Text("集中查看玩家、角色、准备状态、游戏版本与 MOD 差异。"),
            context => LobbyStatusRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.LobbyStatus.Enabled,
            enabled =>
            {
                AuraToolsConfigService.LobbyStatus.Enabled = enabled;
                AuraToolsConfigService.SaveLobbyStatus();
            },
            () => NetworkState(
                AuraToolModuleIds.LobbyStatus,
                AuraToolsConfigService.LobbyStatus.Enabled,
                LobbyStatusRuntime.Current.Players.Count == 0
                    ? TextCatalog.Text("等待进入联机大厅")
                    : TextCatalog.Text("大厅玩家 {0}", LobbyStatusRuntime.Current.Players.Count),
                LobbyStatusRuntime.Current.Players.Count),
            LobbyStatusRuntime.Show,
            new[] { TextCatalog.Text("大厅"), TextCatalog.Text("玩家"), TextCatalog.Text("准备"), TextCatalog.Text("版本"), "MOD" });
    }

    private static IAuraToolModule DamageStatisticsModule()
    {
        return Module(
            AuraToolModuleIds.DamageStatistics,
            "records",
            310,
            110,
            TextCatalog.Text("DPT 统计"),
            TextCatalog.Text("统计本场和本轮冒险中的伤害与贡献。"),
            context => AuraToolsMatchRecordsRuntime.Initialize(context.ModConfig),
            DamageStatisticsEnabled,
            enabled =>
            {
                var records = AuraToolsConfigService.MatchExperience.MatchRecords;
                AuraToolsMatchRecordModulePolicy.SetDamageStatistics(
                    records,
                    enabled);
                AuraToolsConfigService.SaveDamageStatistics();
                if (!enabled)
                {
                    AuraToolsDamageMeterRuntime.SetVisible(false);
                }
            },
            () =>
            {
                var settings = AuraToolsConfigService.MatchExperience.MatchRecords.Statistics;
                var summary = DamageScopeLabel(settings.DisplayScope)
                              + " · " + DamageTeamLabel(settings.TeamFilter)
                              + " · " + DamageDisplayLabel(settings.DisplayMode);
                return NetworkState(
                    AuraToolModuleIds.DamageStatistics,
                    DamageStatisticsEnabled(),
                    summary);
            },
            null,
            new[] { "DPT", TextCatalog.Text("伤害"), TextCatalog.Text("统计"), TextCatalog.Text("贡献") });
    }

    private static IAuraToolModule BattleReplayModule()
    {
        return Module(
            AuraToolModuleIds.BattleReplay,
            "records",
            320,
            111,
            TextCatalog.Text("战斗回放"),
            TextCatalog.Text("自动保存结构化战斗回放并管理对局资料。"),
            context => AuraToolsMatchRecordsRuntime.Initialize(context.ModConfig),
            BattleReplayEnabled,
            enabled =>
            {
                var records = AuraToolsConfigService.MatchExperience.MatchRecords;
                AuraToolsMatchRecordModulePolicy.SetBattleReplay(records, enabled);
                AuraToolsConfigService.SaveBattleReplay();
            },
            () =>
            {
                var replay = AuraToolsConfigService.MatchExperience.MatchRecords.Replay;
                var state = State(
                    AuraToolModuleIds.BattleReplay,
                    BattleReplayEnabled(),
                    TextCatalog.Text("自动保存上限 {0} 场", replay.AutoRecordLimit));
                if (BattleReplayEnabled() && !AuraToolsMatchRecordsRuntime.StorageReady)
                {
                    state.EffectiveEnabled = false;
                    state.Availability = AuraToolModuleAvailability.Unavailable;
                    state.Summary = AuraToolsMatchRecordsRuntime.StorageStatus;
                    state.Attention = AuraToolsMatchRecordsRuntime.StorageStatus;
                }
                return state;
            },
            AuraToolsReplaySettingsPage.Show,
            new[] { TextCatalog.Text("回放"), TextCatalog.Text("录像"), TextCatalog.Text("对局"), TextCatalog.Text("视频") });
    }

    private static IAuraToolModule AdventureArchiveModule()
    {
        return Module(
            AuraToolModuleIds.AdventureArchive,
            "records",
            330,
            112,
            TextCatalog.Text("冒险历程"),
            TextCatalog.Text("记录整轮冒险中的地点、选择、收藏变化与战斗。"),
            context => AdventureArchiveRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.AdventureArchive.Enabled,
            enabled =>
            {
                AuraToolsConfigService.AdventureArchive.Enabled = enabled;
                AuraToolsConfigService.SaveAdventureArchive();
            },
            () => State(
                AuraToolModuleIds.AdventureArchive,
                AuraToolsConfigService.AdventureArchive.Enabled,
                AuraToolsConfigService.AdventureArchive.Enabled
                    ? ""
                    : TextCatalog.Text("历程记录已关闭"),
                AuraToolsConfigService.AdventureArchive.Enabled ? AdventureArchiveRuntime.Count : 0),
            AdventureArchivePage.Show,
            new[] { TextCatalog.Text("冒险"), TextCatalog.Text("档案"), TextCatalog.Text("时间线"), TextCatalog.Text("快照"), TextCatalog.Text("对局") });
    }

    private static IAuraToolModule AutoBattleModule()
    {
        return Module(
            AuraToolModuleIds.AutoBattle,
            "intelligence",
            410,
            90,
            TextCatalog.Text("自动战斗"),
            TextCatalog.Text("选择模型并配置自动接管与运行预算。"),
            context => AuraToolsAutoBattleRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.MatchExperience.AutoBattle.Enabled,
            enabled =>
            {
                AuraToolsConfigService.MatchExperience.AutoBattle.Enabled = enabled;
                AuraToolsConfigService.SaveAutoBattle();
                if (!enabled)
                {
                    AuraToolsAutoBattleRuntime.SetActive(false);
                }
            },
            () =>
            {
                var settings = AuraToolsConfigService.MatchExperience.AutoBattle;
                var status = AuraToolsAutoBattleRuntime.SnapshotModelApplicationStatus();
                var summary = string.IsNullOrWhiteSpace(settings.SelectedModelId)
                    ? TextCatalog.Text("尚未选择模型")
                    : AutoBattleModeLabel(status.EffectiveMode)
                      + " · " + ShortModelId(settings.SelectedModelId);
                return State(
                    AuraToolModuleIds.AutoBattle,
                    settings.Enabled,
                    summary,
                    attention: status.ModelIsolatedForBattle
                        ? status.Diagnostic
                        : AuraToolsAutoBattleRuntime.TrainingRecorderDiagnostic,
                    experimental: true);
            },
            AuraToolsAutoBattleSettingsPage.Show,
            new[] { "AI", TextCatalog.Text("自动战斗"), TextCatalog.Text("模型"), TextCatalog.Text("配置"), TextCatalog.Text("导入"), TextCatalog.Text("策略"), TextCatalog.Text("接管") },
            experimental: true);
    }

    private static IAuraToolModule SkillCgModule()
    {
        return Module(
            AuraToolModuleIds.SkillCg,
            "presentation",
            250,
            130,
            TextCatalog.Text("角色 CG"),
            TextCatalog.Text("管理角色的技能、美餐与低生命表现。"),
            context => AuraToolsSkillCgRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.SkillCg.Enabled,
            enabled =>
            {
                AuraToolsConfigService.SkillCg.Enabled = enabled;
                AuraToolsConfigService.SaveSkillCg();
            },
            () =>
            {
                var count = AuraCgRegistryRuntime.GetRegisteredEntries()
                    .Count(entry => string.Equals(entry.SubjectType, AuraCgSubjectTypes.Role, StringComparison.OrdinalIgnoreCase)
                                    && (entry.Signals.Contains(AuraCgSignals.RoleSkillCommitted, StringComparer.OrdinalIgnoreCase)
                                        || entry.Signals.Contains(AuraCgSignals.RoleLowHealthEntered, StringComparer.OrdinalIgnoreCase)));
                return State(
                    AuraToolModuleIds.SkillCg,
                    AuraToolsConfigService.SkillCg.Enabled,
                    TextCatalog.Text("角色资源 {0} 个 · 原生濒危判定 · 联机同步{1}", count, (AuraToolsConfigService.SkillCg.SyncRemote ? TextCatalog.Text("开启") : TextCatalog.Text("关闭"))),
                    count);
            },
            AuraToolsRoleCgSettingsPage.Show,
            new[] { TextCatalog.Text("技能"), TextCatalog.Text("美餐"), TextCatalog.Text("低生命"), "CG", TextCatalog.Text("角色"), TextCatalog.Text("特效") });
    }

    private static IAuraToolModule CardUseCgModule()
    {
        return Module(
            AuraToolModuleIds.CardUseCg,
            "presentation",
            260,
            131,
            TextCatalog.Text("卡牌 CG"),
            TextCatalog.Text("管理按卡牌使用信号触发的注册表现。"),
            context => AuraToolsSkillCgRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.SkillCg.CardUseCg.Enabled,
            enabled =>
            {
                AuraToolsConfigService.SkillCg.CardUseCg.Enabled = enabled;
                AuraToolsConfigService.SaveCardUseCg();
            },
            () =>
            {
                var entries = SkillCgArbiterRuntime.GetRegisteredCardUseCgEntries();
                var enabledCount = entries.Count(entry =>
                    !AuraToolsConfigService.SkillCg.CardUseCg.RegisteredEntries
                        .TryGetValue(entry.QualifiedCgId, out var value)
                    || value);
                return State(
                    AuraToolModuleIds.CardUseCg,
                    AuraToolsConfigService.SkillCg.CardUseCg.Enabled,
                    TextCatalog.Text("已启用 {0}/{1} 个注册项", enabledCount, entries.Count),
                    entries.Count);
            },
            AuraToolsSkillCgManager.Show,
            new[] { TextCatalog.Text("卡牌"), "CG", TextCatalog.Text("注册项"), TextCatalog.Text("特效") });
    }

    private static IAuraToolModule EventCgModule()
    {
        return Module(
            AuraToolModuleIds.EventCg,
            "presentation",
            270,
            132,
            TextCatalog.Text("事件 CG"),
            AuraToolsEventCgAvailability.Description,
            context => AuraToolsSkillCgRuntime.Initialize(context.ModConfig),
            () => AuraToolsConfigService.SkillCg.EventCg.Enabled,
            enabled =>
            {
                if (enabled && !AuraToolsEventCgAvailability.IsAvailable)
                    throw new InvalidOperationException(AuraToolsEventCgAvailability.Description);
                AuraToolsConfigService.SkillCg.EventCg.Enabled = enabled;
                AuraToolsConfigService.SaveEventCg();
            },
            () =>
            {
                var settings = AuraToolsConfigService.SkillCg.EventCg;
                var triggerCount = settings.Scenes.Values.Count(scene => scene.Enabled);
                var state = State(
                    AuraToolModuleIds.EventCg,
                    settings.Enabled,
                    TextCatalog.Text("场景 {0}/{1} · 队伍自动布局", triggerCount, AuraToolsEventCgSceneIds.All.Length),
                    triggerCount);
                if (!AuraToolsEventCgAvailability.IsAvailable)
                {
                    state.ConfiguredEnabled = false;
                    state.EffectiveEnabled = false;
                    state.Availability = AuraToolModuleAvailability.Unavailable;
                    state.EnableControlInteractable = false;
                    state.SettingsControlInteractable = false;
                    state.Summary = AuraToolsEventCgAvailability.Status;
                    state.Attention = "";
                    state.ItemCount = null;
                }
                return state;
            },
            AuraToolsEventCgAvailability.IsAvailable ? (Action<UnityEngine.Transform>)AuraToolsEventCgSettingsPage.Show : null,
            new[] { TextCatalog.Text("事件"), "CG", TextCatalog.Text("战斗开场"), TextCatalog.Text("胜利"), TextCatalog.Text("失败"), TextCatalog.Text("冒险结算"), TextCatalog.Text("队伍") });
    }

    private static IAuraToolModule DiagnosticsModule()
    {
        return Module(
            AuraToolModuleIds.Diagnostics,
            "system",
            990,
            120,
            TextCatalog.Text("卡牌 UI 诊断"),
            TextCatalog.Text("内部性能诊断服务。"),
            context => AuraToolsCardUiBenchmarkRuntime.Initialize(context.ModConfig),
            () => true,
            _ => { },
            () => State(AuraToolModuleIds.Diagnostics, true, TextCatalog.Text("内部服务")),
            null,
            Array.Empty<string>(),
            visible: false);
    }

    private static IAuraToolModule PresetLibraryModule()
    {
        return Module(
            AuraToolModuleIds.PresetLibrary,
            "system",
            620,
            140,
            TextCatalog.Text("妙妙方案库"),
            TextCatalog.Text("保存、预检并事务式应用跨模块配置方案。"),
            _ => AuraPresetLibraryService.RefreshCount(),
            () => AuraToolsConfigService.PresetLibrary.Enabled,
            enabled =>
            {
                AuraToolsConfigService.PresetLibrary.Enabled = enabled;
                AuraToolsConfigService.SavePresetLibrary();
            },
            () => State(
                AuraToolModuleIds.PresetLibrary,
                AuraToolsConfigService.PresetLibrary.Enabled,
                TextCatalog.Text("本地方案 {0} 个", AuraPresetLibraryService.CachedCount),
                AuraPresetLibraryService.CachedCount),
            AuraPresetLibraryPage.Show,
            new[] { TextCatalog.Text("方案"), TextCatalog.Text("预设"), TextCatalog.Text("导入"), TextCatalog.Text("导出"), TextCatalog.Text("配置"), "Codec" });
    }

    private static IAuraToolModule ModHealthModule()
    {
        return Module(
            AuraToolModuleIds.ModHealth,
            "system",
            630,
            150,
            TextCatalog.Text("MOD 健康检查"),
            TextCatalog.Text("按游戏原生 MOD 加载契约检查依赖、入口与注册资源。"),
            null,
            () => AuraToolsConfigService.ModHealth.Enabled,
            enabled =>
            {
                AuraToolsConfigService.ModHealth.Enabled = enabled;
                AuraToolsConfigService.SaveModHealth();
            },
            () =>
            {
                var report = ModHealthRuntime.Current;
                var summary = string.IsNullOrWhiteSpace(report.ScannedUtc)
                    ? TextCatalog.Text("尚未扫描")
                    : TextCatalog.Text("{0} · 问题 {1}", report.Level, report.Issues.Count);
                return State(
                    AuraToolModuleIds.ModHealth,
                    AuraToolsConfigService.ModHealth.Enabled,
                    summary,
                    report.Issues.Count,
                    report.CriticalCount + report.ErrorCount > 0 ? TextCatalog.Text("检测到需要处理的 MOD 加载问题。") : "");
            },
            ModHealthPage.Show,
            new[] { "MOD", TextCatalog.Text("健康"), TextCatalog.Text("依赖"), TextCatalog.Text("加载"), TextCatalog.Text("版本"), TextCatalog.Text("资源") });
    }

    private static IAuraToolModule Module(
        string id,
        string category,
        int order,
        int initializationOrder,
        string title,
        string description,
        Action<AuraToolModuleContext>? initialize,
        Func<bool> enabled,
        Action<bool> setEnabled,
        Func<AuraToolModuleState> state,
        Action<UnityEngine.Transform>? showSettings,
        IReadOnlyList<string> searchTerms,
        bool experimental = false,
        bool visible = true,
        bool showEnableControl = true,
        string? iconKey = null)
    {
        return new DelegateAuraToolModule(
            new AuraToolModuleDescriptor
            {
                ModuleId = id,
                CategoryId = category,
                Order = order,
                InitializationOrder = initializationOrder,
                DisplayName = title,
                Description = description,
                IconKey = string.IsNullOrWhiteSpace(iconKey) ? id : iconKey!,
                SearchTerms = searchTerms,
                HasSettingsPage = showSettings != null,
                ShowEnableControl = showEnableControl,
                Experimental = experimental,
                Visible = visible
            },
            context => initialize?.Invoke(context),
            enabled,
            setEnabled,
            state,
            showSettings);
    }

    private static AuraToolModuleState State(
        string moduleId,
        bool enabled,
        string summary,
        int? count = null,
        string attention = "",
        bool experimental = false)
    {
        var state = new AuraToolModuleState
        {
            ModuleId = moduleId,
            ConfiguredEnabled = enabled,
            EffectiveEnabled = enabled,
            Availability = enabled
                ? AuraToolModuleAvailability.Ready
                : AuraToolModuleAvailability.Disabled,
            Summary = summary ?? "",
            Attention = attention ?? "",
            ItemCount = count
        };
        if (AuraToolsConfigService.IsModuleConfigReadOnly(moduleId))
        {
            state.Availability = AuraToolModuleAvailability.Degraded;
            state.Attention =
                TextCatalog.Text("配置来自更新版本；当前使用安全默认值并保持原文件只读。");
        }
        return state;
    }

    private static AuraToolModuleState NetworkState(
        string moduleId,
        bool enabled,
        string summary,
        int? count = null)
    {
        var state = State(moduleId, enabled, summary, count);
        if (enabled && !AuraToolsRpcTransport.IsLobbyCompatible(out _))
        {
            state.Availability = AuraToolModuleAvailability.Degraded;
            var networkAttention =
                TextCatalog.Text("当前房间有玩家未启用妙妙工具；联机部分已暂停，本地功能仍可使用。");
            state.Attention = string.IsNullOrWhiteSpace(state.Attention)
                ? networkAttention
                : state.Attention + " " + networkAttention;
        }
        return state;
    }

    private static AuraToolModuleState FeastCgState()
    {
        var feast = AuraToolsConfigService.MatchExperience.Feast;
        var configured = feast.Cg.Enabled;
        var effective = feast.IsCgEffective;
        var count = feast.Cg.Roles.Count;
        var state = new AuraToolModuleState
        {
            ModuleId = AuraToolModuleIds.FeastCg,
            ConfiguredEnabled = configured,
            EffectiveEnabled = effective,
            Availability = effective
                ? AuraToolModuleAvailability.Ready
                : AuraToolModuleAvailability.Disabled,
            Summary = feast.Enabled
                ? TextCatalog.Text("已配置 {0} 个角色", count)
                : TextCatalog.Text("随一键美餐暂停 · 已配置 {0} 个角色", count),
            ItemCount = count,
            EnableControlInteractable = feast.Enabled,
            SettingsControlInteractable = true
        };
        if (AuraToolsConfigService.IsModuleConfigReadOnly(AuraToolModuleIds.FeastCg))
        {
            state.Availability = AuraToolModuleAvailability.Degraded;
            state.Attention = TextCatalog.Text("配置来自更新版本；当前保持只读。");
        }
        return state;
    }

    private static string AudioModeSummary(AudioFeatureSettings settings)
    {
        if (settings.Mode == AudioModes.Advanced)
        {
            return TextCatalog.Text("按角色配置 {0} 个", settings.Roles.Count);
        }

        return string.IsNullOrWhiteSpace(settings.Common.RelativePath)
            ? TextCatalog.Text("尚未设置通用音频")
            : TextCatalog.Text("通用音频");
    }

    private static bool DamageStatisticsEnabled()
    {
        var records = AuraToolsConfigService.MatchExperience.MatchRecords;
        return records.Enabled
               && records.Statistics.Enabled;
    }

    private static bool BattleReplayEnabled()
    {
        var records = AuraToolsConfigService.MatchExperience.MatchRecords;
        return records.Enabled
               && records.Replay.Enabled;
    }

    private static string DamageDisplayLabel(string value)
    {
        return value == DamageMeterDisplayModes.Bars ? TextCatalog.Text("进度条") : TextCatalog.Text("表格");
    }

    private static string DamageScopeLabel(string value)
    {
        return value == DamageMeterDisplayScopes.Adventure ? TextCatalog.Text("本轮") : TextCatalog.Text("本场");
    }

    private static string DamageTeamLabel(string value)
    {
        return value == DamageMeterTeamFilters.Friendly
            ? TextCatalog.Text("友方")
            : value == DamageMeterTeamFilters.Enemy ? TextCatalog.Text("敌方") : TextCatalog.Text("全部阵营");
    }

    private static string AutoBattleModeLabel(string value)
    {
        return value switch
        {
            "shadow" => TextCatalog.Text("观察模式"),
            "trial" => TextCatalog.Text("试用"),
            "full" => TextCatalog.Text("正式接管"),
            _ => TextCatalog.Text("未应用")
        };
    }

    private static string ShortModelId(string value)
    {
        var text = value ?? "";
        return text.Length <= 28 ? text : text.Substring(0, 25) + "...";
    }
}

internal sealed class DelegateAuraToolModule : IAuraToolModule
{
    private readonly Action<AuraToolModuleContext> initialize;
    private readonly Func<bool> enabled;
    private readonly Action<bool> setEnabled;
    private readonly Func<AuraToolModuleState> state;
    private readonly Action<UnityEngine.Transform>? showSettings;
    private IDisposable? activation;

    public DelegateAuraToolModule(
        AuraToolModuleDescriptor descriptor,
        Action<AuraToolModuleContext> initialize,
        Func<bool> enabled,
        Action<bool> setEnabled,
        Func<AuraToolModuleState> state,
        Action<UnityEngine.Transform>? showSettings)
    {
        Descriptor = descriptor;
        this.initialize = initialize;
        this.enabled = enabled;
        this.setEnabled = setEnabled;
        this.state = state;
        this.showSettings = showSettings;
    }

    public AuraToolModuleDescriptor Descriptor { get; }

    public void Initialize(AuraToolModuleContext context) => initialize(context);

    public AuraToolModuleState SnapshotState() => state();

    public AuraToolOperationResult SetEnabled(bool value)
    {
        if (enabled() == value)
        {
            return AuraToolOperationResult.Ok();
        }

        setEnabled(value);
        return AuraToolOperationResult.Ok(value ? TextCatalog.Text("已启用") : TextCatalog.Text("已关闭"));
    }

    public void ApplyCurrentConfiguration()
    {
        var shouldBeActive = enabled();
        if (shouldBeActive)
        {
            activation ??= AuraToolsModuleActivationPolicy.Activate(
                Descriptor.ModuleId);
            return;
        }

        if (activation != null)
        {
            activation.Dispose();
            activation = null;
        }
        else
        {
            AuraToolsModuleActivationPolicy.Deactivate(
                Descriptor.ModuleId);
        }
    }

    public IAuraToolSettingsPage? CreateSettingsPage()
    {
        return showSettings == null
            ? null
            : new DelegateAuraToolSettingsPage(Descriptor.ModuleId, showSettings);
    }
}

internal sealed class DelegateAuraToolSettingsPage : IAuraToolSettingsPage
{
    private readonly Action<UnityEngine.Transform> show;

    public DelegateAuraToolSettingsPage(
        string moduleId,
        Action<UnityEngine.Transform> show)
    {
        ModuleId = moduleId;
        this.show = show;
    }

    public string ModuleId { get; }

    public void Build(AuraToolSettingsPageContext context) => show(context.Parent);

    public void Activate()
    {
    }

    public void Deactivate()
    {
    }

    public void Dispose()
    {
    }
}
