using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Data.Save;
using AuraGameData.Shared;
using AuraGameData.Shared.GameApi;
using AuraMode.Shared;
using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.DamageMeter;
using AuraToolsExp.Dll.Features.DamageMeter.Network;
using AuraToolsExp.Dll.Features.MatchRecords;
using AuraToolsExp.Dll.Features.MatchRecords.Recording;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Modules;
using Michsky.MUIP;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.AdventureArchive;

internal static class AdventureArchiveRuntime
{
    private const string Owner = "AdventureArchive";
    private static bool initialized;
    private static ModConfig? currentConfig;
    private static AdventureArchiveSession? session;
    private static AdventureArchiveSession Session => session ??= new AdventureArchiveSession(AdventureArchiveStorage.Database);
    private static string activeAdventureId => session?.AdventureId ?? "";
    private static bool adventureEntered;
    private static string enteredSaveKey = "";
    private static string activeNetworkAdventureId = "";
    private static string activePerspectivePlayerId = "";
    private static long captureRoomGeneration = -1;
    private static DateTime associationRetryAt;
    private static IDisposable? lifecycle;
    private static RoleTable? observedRole;
    private static AdventureArchiveSnapshot? lastSnapshot;
    private static string lastSnapshotSignature = "";
    private static string pendingSnapshotReason = "";
    private static string activeEventId = "";
    private static string eventOccurrence = "";
    private static string lastMapIdentity = "";
    private static int cachedCount;

    internal static bool Enabled => AuraToolsConfigService.AdventureArchive.Enabled;
    internal static string ActiveAdventureId => activeAdventureId;
    internal static int Count => cachedCount;

    internal static void RefreshCount()
    {
        try { cachedCount = AdventureArchiveStorage.Database.List(AuraToolsConfigService.AdventureArchive.MaximumAdventures).Count; }
        catch { cachedCount = 0; }
    }

    internal static void Initialize(ModConfig modConfig)
    {
        if (initialized) return;
        initialized = true;
        currentConfig = modConfig;
        AuraNetworkIdentityRuntime.Changed += OnNetworkIdentityChanged;
        AuraNetworkIdentityRuntime.Updating += Tick;
        Application.quitting += OnApplicationQuitting;
        AuraToolsConfigService.SubscribeModule(AuraToolModuleIds.AdventureArchive, OnConfigChanged);
        // These lifecycle witnesses also maintain already recorded adventures while
        // collection is disabled. Preparation and StartGame's early returns do not commit a run.
        AuraToolsHookRegistry.AfterRouted(modConfig, "RoleTable.Listen", OnRoleCommitted, Owner);
        AuraToolsHookRegistry.BeforeRouted(modConfig, "GameSaveManager.Select", OnSaveSelecting, Owner);
        AuraToolsHookRegistry.AfterRouted(modConfig, "SaveInfo.Delete", OnSaveDeleted, Owner);
        AuraToolsHookRegistry.BeforeRouted(modConfig, "GameApp.ReturnToMenu", _ => LeaveAdventure(TextCatalog.Text("返回主菜单")), Owner);
        AuraToolsHookRegistry.BeforeRouted(modConfig, "GameExitUI.Start", _ => CompleteSave(GameSaveManager.GetNowSave(), GameExitUI.loss ? "Loss" : "Win", "settlement"), Owner);
        AuraToolsHookRegistry.BeforeRouted(modConfig, "SlotSettlementUI.Start", _ => CompleteSave(GameSaveManager.GetNowSave(), SlotSettlementUI.PendingRecordClearAchievement ? "Win" : "Ended", "settlement"), Owner);
        AuraToolsHookRegistry.After(modConfig, "MapSelectUI.ReadyToSelect", _ => ScheduleSnapshot("map-ready"), Owner);
        AuraToolsHookRegistry.Before(modConfig, "MapManager.CmdNextMap", _ => CaptureMapDeparture(), Owner);
        AuraToolsHookRegistry.After(modConfig, "CardChoiceUI.Select", CaptureReward, Owner);
        AuraToolsHookRegistry.After(modConfig, "ShopItem.TryBuy", _ => ScheduleSnapshot("shop"), Owner);
        AuraToolsHookRegistry.After(modConfig, "EventUI.Init", CaptureEventStart, Owner);
        AuraToolsHookRegistry.After(modConfig, "EventUI.Entry", _ => ScheduleSnapshot("event-complete"), Owner);
        Run("recover archived sessions", () => { _ = Session; RefreshCount(); });
        ApplyModuleActivation(Enabled);
        if (!Enabled) return;
        Run("initialize", () =>
        {
            AdventureArchiveStorage.Database.Prune(AuraToolsConfigService.AdventureArchive.MaximumAdventures);
            RefreshCount();
        });
    }

    private static void OnConfigChanged()
    {
        ApplyModuleActivation(Enabled);
        if (!Enabled) return;
        Run("apply configuration", () =>
        {
            AdventureArchiveStorage.Database.Prune(AuraToolsConfigService.AdventureArchive.MaximumAdventures);
            RefreshCount();
        });
    }

    internal static void ApplyModuleActivation(bool enabled)
    {
        if (!initialized || currentConfig == null) return;
        if (!enabled)
        {
            Run("pause disabled capture", () => SuspendCapture(TextCatalog.Text("暂停记录")));
            lifecycle?.Dispose();
            lifecycle = null;
            UnbindRoleTable();
            return;
        }

        lifecycle ??= AuraBattleLifecycleRouter.Register(
            currentConfig,
            AuraToolsIds.ModId,
            Owner,
            new AuraBattleLifecycleSubscription
            {
                BattleInitializing = _ => CaptureBattleStart(),
                BattleSettling = outcome => CaptureBattleEnd(
                    DamageMeterSettlementRuntime.FightResult(outcome.NativeContext)),
                BattleEnded = _ => ScheduleSnapshot("battle-settled")
            },
            AuraToolsLog.Debug,
            AuraToolsLog.Warn);
        if (adventureEntered) BeginAdventure(partial: true);
    }

    private static void OnRoleCommitted(ModHookContext context)
    {
        if (context.Target is not RoleTable role || !ReferenceEquals(role, RoleTable.Instance) || !role.IsStarted) return;
        if (GameApp.Instance == null || GameApp.Instance.HouseItem == null || GameApp.Instance.HouseItem.activeSelf) return;
        adventureEntered = true;
        enteredSaveKey = SaveKey(GameSaveManager.GetNowSave());
        BeginAdventure();
    }

    private static void OnSaveSelecting(ModHookContext context)
    {
        var save = context.Arguments?.OfType<SaveInfo>().FirstOrDefault();
        if (adventureEntered && enteredSaveKey == SaveKey(save)) return;
        LeaveAdventure(TextCatalog.Text("切换存档"));
    }

    private static void OnSaveDeleted(ModHookContext context)
    {
        if (context.Target is SaveInfo save) CompleteSave(save, "Abandoned", "save-deleted");
    }

    private static void CompleteSave(SaveInfo? save, string result, string source)
    {
        if (save == null) return;
        Run("finish saved adventure", () =>
        {
            foreach (var id in AdventureArchiveStorage.Database.FindForDeletedSave(SaveKey(save), NetworkId(save)))
            {
                if (id == activeAdventureId)
                {
                    if (source == "settlement") CaptureSnapshot("adventure-end", emitChanges: true);
                    Session.Complete(result, source);
                    UnbindRoleTable();
                    ResetActiveState();
                    adventureEntered = false;
                }
                else AdventureArchiveStorage.Database.Complete(id, result, source: source);
            }
            RefreshCount();
            AuraToolModuleHost.RefreshState(AuraToolModuleIds.AdventureArchive);
        });
    }

    private static string SaveKey(SaveInfo? save)
        => save == null || string.IsNullOrWhiteSpace(save.Name) ? "" : save.Name + "|" + save.CreatedTime + "|" + save.Seed;

    private static string NetworkId(SaveInfo save)
        => save.GameVars != null && save.GameVars.TryGetValue(AuraNetworkIdentityRuntime.AdventureKey, out var id)
            && AuraNetworkIdentityState.ValidId(id) ? id : "";

    private static void BeginAdventure(bool partial = false)
    {
        if (!Enabled || !adventureEntered || GameSaveManager.GetNowSave() == null) return;
        Run("begin adventure", () =>
        {
            AuraNetworkIdentityRuntime.EnsureCurrentAdventure();
            adventureEntered = true;
            activeNetworkAdventureId = AuraNetworkIdentityRuntime.AdventureId;
            activePerspectivePlayerId = AuraNetworkIdentityRuntime.LocalPlayerId;
            captureRoomGeneration = AuraNetworkIdentityRuntime.RoomGeneration;
            var record = BuildRecord("start-game");
            record.DurationState = partial ? AdventureArchiveSchema.PartialDuration : AdventureArchiveSchema.RecordedDuration;
            var started = Session.Start(record);
            activeNetworkAdventureId = Session.NetworkAdventureId;
            if (!started) return;
            UnbindRoleTable();
            ResetCaptureState();
            var modeId = ResolveModeId();
            AppendEvent(
                "adventure-start",
                TextCatalog.Text("冒险开始"),
                AuraToolsPlayerDisplay.ModeName(modeId),
                new JObject { ["modeId"] = modeId },
                "adventure-start");
            ScheduleAdventureReady();
            AdventureArchiveStorage.Database.Prune(AuraToolsConfigService.AdventureArchive.MaximumAdventures);
            RefreshCount();
            AuraToolModuleHost.RefreshState(AuraToolModuleIds.AdventureArchive);
        });
    }

    private static bool EnsureActive(string stage)
    {
        return Enabled && adventureEntered && activeAdventureId.Length > 0;
    }

    private static void OnNetworkIdentityChanged()
    {
        if (!Enabled || activeAdventureId.Length == 0) return;
        if (captureRoomGeneration != AuraNetworkIdentityRuntime.RoomGeneration
            || activePerspectivePlayerId != AuraNetworkIdentityRuntime.LocalPlayerId)
        {
            LeaveAdventure(TextCatalog.Text("离开房间"));
            return;
        }
        var id = AuraNetworkIdentityRuntime.AdventureId;
        if (id.Length == 0) return;
        if (activeNetworkAdventureId.Length == 0)
        {
            var previousId = activeAdventureId;
            Session.BindNetwork(id, activePerspectivePlayerId);
            activeNetworkAdventureId = id;
            if (previousId != activeAdventureId) ScheduleAdventureReady();
            RefreshCount();
        }
        else if (id != activeNetworkAdventureId)
        {
            LeaveAdventure(TextCatalog.Text("切换冒险"));
        }
    }

    private static void Tick()
    {
        session?.Checkpoint();
        if (!Enabled || activeAdventureId.Length == 0 || activeNetworkAdventureId.Length > 0
            || AuraNetworkIdentityRuntime.AdventureId.Length == 0 || DateTime.UtcNow < associationRetryAt) return;
        associationRetryAt = DateTime.UtcNow.AddSeconds(5);
        OnNetworkIdentityChanged();
    }

    private static void BeginRecord(string stage)
        => AdventureArchiveStorage.Database.Begin(BuildRecord(stage));

    private static AdventureArchiveRecord BuildRecord(string stage)
    {
        var roleId = ResolveRoleId();
        var modeId = ResolveModeId();
        return new AdventureArchiveRecord
        {
            AdventureId = activeAdventureId,
            NetworkAdventureId = activeNetworkAdventureId,
            PerspectivePlayerId = activePerspectivePlayerId,
            AssociationState = activeNetworkAdventureId.Length == 0 ? "Pending" : "Ready",
            SaveKey = SaveKey(GameSaveManager.GetNowSave()),
            StartedUtc = DateTime.UtcNow.ToString("O"),
            ModeId = modeId,
            ModeName = AuraToolsPlayerDisplay.ModeName(modeId),
            RoleId = roleId,
            RoleName = AuraToolsPlayerDisplay.RoleName(roleId),
            GameBuild = typeof(FightManager).Assembly.GetName().Version?.ToString() ?? "unknown",
            ToolBuild = typeof(AuraToolsMatchRecordsRuntime).Assembly.GetName().Version?.ToString() ?? "unknown",
            ModFingerprint = MatchReplayRecorder.CurrentRuntimeFingerprint(),
            LatestStage = stage
        };
    }

    private static void ScheduleAdventureReady()
    {
        if (!Enabled || !EnsureActive("adventure-ready")) return;
        var generation = Session.Generation;
        var id = activeAdventureId;
        AuraSharedFrameScheduler.RunOnceNextFrame(new AuraSharedFrameActionRequest
        {
            OwnerId = AuraToolsIds.ModId,
            Key = "adventure-archive-ready:" + activeAdventureId,
            Source = "AdventureArchive.AdventureReady",
            Action = () => { if (Session.Matches(generation, id)) BindRoleTableAndCaptureInitialState(); }
        });
    }

    private static void BindRoleTableAndCaptureInitialState()
    {
        if (!Enabled || !EnsureActive("adventure-ready")) return;
        UnbindRoleTable();
        observedRole = RoleTable.Instance;
        if (observedRole == null)
        {
            ScheduleSnapshot("adventure-ready");
            return;
        }
        observedRole.cardList.CollectionChanged += OnInventoryChanged;
        observedRole.UnCardList.CollectionChanged += OnInventoryChanged;
        observedRole.relicList.CollectionChanged += OnInventoryChanged;
        observedRole.WithoutArmedRelicList.CollectionChanged += OnInventoryChanged;
        observedRole.blessingConfigs.CollectionChanged += OnInventoryChanged;
        observedRole.PropertyChanged += OnRolePropertyChanged;
        BeginRecord("adventure-ready");
        var snapshot = CaptureSnapshot("adventure-ready", emitChanges: false);
        AppendEvent(
            "adventure-ready",
            TextCatalog.Text("冒险准备完成"),
            TextCatalog.Text("卡牌 {0} · 遗物 {1}", AdventureArchiveProjection.ReadEntries(snapshot?.CardsJson ?? "[]", TextCatalog.Text("牌组")).Sum(item => item.Count), AdventureArchiveProjection.ReadEntries(snapshot?.RelicsJson ?? "[]", TextCatalog.Text("遗物")).Sum(item => item.Count)),
            new JObject { ["roleId"] = ResolveRoleId() },
            "adventure-ready");
        AuraToolModuleHost.RefreshState(AuraToolModuleIds.AdventureArchive);
    }

    private static void OnInventoryChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        ScheduleSnapshot("inventory-change");
    }

    private static void OnRolePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.PropertyName)
            || args.PropertyName == "Money"
            || args.PropertyName == "San"
            || args.PropertyName == "relicList")
        {
            ScheduleSnapshot("resource-change");
        }
    }

    private static void ScheduleSnapshot(string reason)
    {
        if (!Enabled || !EnsureActive(reason)) return;
        var generation = Session.Generation;
        var id = activeAdventureId;
        pendingSnapshotReason = PreferReason(pendingSnapshotReason, reason);
        AuraSharedFrameScheduler.RunOnceNextFrame(new AuraSharedFrameActionRequest
        {
            OwnerId = AuraToolsIds.ModId,
            Key = "adventure-archive-snapshot:" + activeAdventureId,
            Source = "AdventureArchive." + reason,
            Action = () =>
            {
                if (!Session.Matches(generation, id)) return;
                var pending = pendingSnapshotReason;
                pendingSnapshotReason = "";
                CaptureSnapshot(string.IsNullOrWhiteSpace(pending) ? reason : pending, emitChanges: true);
            }
        });
    }

    private static AdventureArchiveSnapshot? CaptureSnapshot(
        string reason,
        bool emitChanges,
        string stageOverride = "")
    {
        if (!Enabled || !EnsureActive(reason)) return null;
        var current = BuildSnapshot(reason, stageOverride);
        var signature = AdventureArchiveProjection.Signature(current);
        if (emitChanges && lastSnapshot != null)
        {
            AppendDiffEvents(AdventureArchiveProjection.Diff(lastSnapshot, current), reason);
        }
        lastSnapshot = current;
        if (string.Equals(signature, lastSnapshotSignature, StringComparison.Ordinal)) return current;
        lastSnapshotSignature = signature;
        AdventureArchiveStorage.Database.AppendSnapshot(activeAdventureId, current);
        BeginRecord(current.Stage);
        return current;
    }

    private static AdventureArchiveSnapshot BuildSnapshot(string reason, string stageOverride)
    {
        var role = RoleTable.Instance;
        var cards = ReadContent(role?.cardList, DataType.Card, TextCatalog.Text("当前卡组"))
            .Concat(ReadContent(role?.UnCardList, DataType.Card, TextCatalog.Text("卡牌背包")));
        var relics = ReadContent(role?.relicList, DataType.Relic, TextCatalog.Text("已装备"))
            .Concat(ReadContent(role?.WithoutArmedRelicList, DataType.Relic, TextCatalog.Text("遗物背包")));
        var blessings = ReadContent(role?.blessingConfigs, DataType.Bless, TextCatalog.Text("祝福"));
        var node = CurrentNode();
        var state = new JObject
        {
            ["modeId"] = ResolveModeId(),
            ["playerId"] = PlayerManager.Instance?.PlayerId ?? "single-player",
            ["money"] = SafeMoney(role),
            ["sanity"] = role?.San ?? 0,
            ["maximumSanity"] = role?.MaxSan ?? 0,
            ["level"] = ResolveLevel(),
            ["nodeId"] = NodeField(node, "NodeId"),
            ["nodeType"] = NodeField(node, "Type"),
            ["nodeName"] = NodeName(node)
        };
        return new AdventureArchiveSnapshot
        {
            OccurredUtc = DateTime.UtcNow.ToString("O"),
            Reason = reason,
            Stage = string.IsNullOrWhiteSpace(stageOverride) ? ResolveStage(reason) : stageOverride,
            RoleId = ResolveRoleId(),
            CardsJson = AdventureArchiveProjection.SerializeEntries(cards),
            RelicsJson = AdventureArchiveProjection.SerializeEntries(relics),
            BlessingsJson = AdventureArchiveProjection.SerializeEntries(blessings),
            StateJson = state.ToString(Formatting.None)
        };
    }

    private static IEnumerable<AdventureArchiveContentEntry> ReadContent(
        IEnumerable<IDataConfig>? values,
        DataType type,
        string zone)
    {
        foreach (var value in values ?? Array.Empty<IDataConfig>())
        {
            var id = ReadDataId(value);
            if (id.Length == 0) continue;
            AuraGameDataSnapshot? definition = null;
            try { definition = AuraGameDataHostApi.Resolve(type, id); } catch { }
            yield return new AdventureArchiveContentEntry
            {
                Id = definition?.Id ?? id,
                OwnerModId = definition?.OwnerModId ?? "",
                DisplayName = DisplayName(type, id),
                Zone = zone,
                Count = 1
            };
        }
    }

    private static void AppendDiffEvents(AdventureArchiveSnapshotDiff diff, string reason)
    {
        if (!diff.HasChanges) return;
        AppendContentDelta("card-change", TextCatalog.Text("卡牌变化"), diff.Cards, reason);
        AppendContentDelta("relic-change", TextCatalog.Text("遗物变化"), diff.Relics, reason);
        AppendContentDelta("blessing-change", TextCatalog.Text("祝福变化"), diff.Blessings, reason);
        if (diff.MoneyDelta != 0)
        {
            AppendEvent("resource-change", TextCatalog.Text("金币变化"), TextCatalog.Text("{0} 金币", Signed(diff.MoneyDelta)),
                new JObject { ["moneyDelta"] = diff.MoneyDelta, ["reason"] = reason });
        }
    }

    private static void AppendContentDelta(
        string kind,
        string title,
        IReadOnlyCollection<AdventureArchiveContentDelta> values,
        string reason)
    {
        if (values.Count == 0) return;
        var detail = string.Join("，", values.Select(value =>
            Signed(value.Delta) + " " + Display(value.Entry)));
        AppendEvent(kind, title, detail, new JObject
        {
            ["reason"] = reason,
            ["changes"] = JArray.FromObject(values.Select(value => new
            {
                value.Entry.Id,
                value.Entry.OwnerModId,
                value.Entry.DisplayName,
                value.Entry.Zone,
                value.Delta
            }))
        });
    }

    private static void CaptureMapDeparture()
    {
        if (!Enabled || !EnsureActive("map-node")) return;
        var node = CurrentNode();
        var name = NodeName(node);
        var identity = ResolveLevel() + "|" + NodeField(node, "NodeId") + "|" + NodeField(node, "Id");
        if (identity == lastMapIdentity) return;
        lastMapIdentity = identity;
        AppendEvent("map", TextCatalog.Text("前往 {0}", (string.IsNullOrWhiteSpace(name) ? TextCatalog.Text("下一地点") : name)),
            NodeTypeLabel(NodeField(node, "Type")), NodePayload(node), "map:" + identity);
        CaptureSnapshot("map-node", emitChanges: true, stageOverride: name);
    }

    private static void CaptureEventStart(ModHookContext context)
    {
        if (!Enabled || !EnsureActive("event")) return;
        activeEventId = context.Arguments?.OfType<string>().FirstOrDefault() ?? "";
        eventOccurrence = Guid.NewGuid().ToString("N");
        var name = EventName(activeEventId);
        AppendEvent("event", TextCatalog.Text("触发事件"), name,
            new JObject { ["eventId"] = activeEventId, ["eventName"] = name },
            "event-start:" + eventOccurrence);
        AttachEventChoiceObservers(context.Target as UnityEngine.Component);
    }

    private static void AttachEventChoiceObservers(UnityEngine.Component? eventUi)
    {
        if (eventUi == null) return;
        var generation = Session.Generation;
        var adventureId = activeAdventureId;
        var occurrence = eventOccurrence;
        var config = ReflectionUtil.GetMemberValue(eventUi, "dataConfig") as IDataConfig;
        for (var option = 1; option <= 4; option++)
        {
            var index = option.ToString(CultureInfo.InvariantCulture);
            var root = eventUi.transform.Find("Windows/Map0/Content/Selector/option" + option);
            var manager = root?.GetComponent<ButtonManager>();
            if (manager == null) continue;
            manager.onClick.AddListener(() =>
            {
                if (Session.Matches(generation, adventureId) && occurrence == eventOccurrence)
                    CaptureEventChoice(config, index);
            });
        }
    }

    private static void CaptureEventChoice(IDataConfig? config, string index)
    {
        if (!Enabled || !EnsureActive("event-choice")) return;
        var eventId = ReadDataId(config);
        if (eventId.Length == 0) eventId = activeEventId;
        var eventName = EventName(eventId);
        var choice = CleanRichText(LocalizedField(config, index + "Describe"));
        AppendEvent("event-choice", TextCatalog.Text("事件选择"), eventName + (choice.Length == 0 ? "" : " · " + choice),
            new JObject
            {
                ["eventId"] = eventId,
                ["eventName"] = eventName,
                ["choiceIndex"] = index,
                ["choiceText"] = choice
            },
            "event-choice:" + eventOccurrence + ":" + index);
        ScheduleSnapshot("event-choice");
    }

    private static void CaptureReward(ModHookContext context)
    {
        if (!Enabled || !EnsureActive("reward")) return;
        var reward = context.Arguments?.OfType<IDataConfig>().Select(ReadDataId)
            .FirstOrDefault(id => id.Length > 0) ?? "";
        AppendEvent("reward", TextCatalog.Text("选择卡牌奖励"), AuraToolsPlayerDisplay.CardName(reward),
            new JObject { ["cardId"] = reward, ["cardName"] = AuraToolsPlayerDisplay.CardName(reward) });
        ScheduleSnapshot("reward");
    }

    private static void CaptureBattleStart()
    {
        if (!Enabled || !EnsureActive("battle-start")) return;
        var node = CurrentNode();
        AppendEvent("battle", TextCatalog.Text("进入战斗"), NodeName(node), NodePayload(node));
        CaptureSnapshot("battle-start", emitChanges: true);
        AuraToolModuleHost.RefreshState(AuraToolModuleIds.AdventureArchive);
    }

    private static void CaptureBattleEnd(string result)
    {
        if (!Enabled || !EnsureActive("battle-end")) return;
        AppendEvent("battle", TextCatalog.Text("战斗结束"), AuraToolsPlayerDisplay.BattleResult(result),
            new JObject { ["result"] = result });
        CaptureSnapshot("battle-end", emitChanges: true);
        AuraToolModuleHost.RefreshState(AuraToolModuleIds.AdventureArchive);
    }

    private static void LeaveAdventure(string reason)
    {
        adventureEntered = false;
        enteredSaveKey = "";
        Run("suspend adventure", () => SuspendCapture(reason));
    }

    private static void SuspendCapture(string reason)
    {
        session?.Suspend(reason);
        UnbindRoleTable();
        ResetActiveState();
    }

    private static void OnApplicationQuitting() => LeaveAdventure(TextCatalog.Text("退出游戏"));

    internal static long? LiveElapsedMilliseconds(string adventureId)
        => session?.Active == true && session.AdventureId == adventureId ? session.ElapsedMilliseconds : (long?)null;

    private static void AppendEvent(
        string kind,
        string title,
        string detail,
        JObject payload,
        string dedupeKey = "")
    {
        payload["schemaVersion"] = AdventureArchiveSchema.CurrentVersion;
        AdventureArchiveStorage.Database.AppendEvent(activeAdventureId, new AdventureArchiveEvent
        {
            OccurredUtc = DateTime.UtcNow.ToString("O"),
            Kind = kind,
            Title = title,
            Detail = detail ?? "",
            PayloadJson = payload.ToString(Formatting.None),
            DedupeKey = dedupeKey
        });
    }

    private static JObject NodePayload(object? node)
    {
        return new JObject
        {
            ["level"] = ResolveLevel(),
            ["mapId"] = NodeField(node, "Id"),
            ["nodeId"] = NodeField(node, "NodeId"),
            ["nodeType"] = NodeField(node, "Type"),
            ["nodeName"] = NodeName(node)
        };
    }

    private static object? CurrentNode()
    {
        try { return MapManager.Instance?.MapTree?.currentNode; }
        catch { return null; }
    }

    private static string NodeField(object? node, string field)
    {
        var data = ReflectionUtil.AsStringDictionary(ReflectionUtil.GetMemberValue(node, "data"));
        return data != null && data.TryGetValue(field, out var value) ? value?.Trim() ?? "" : "";
    }

    private static string NodeName(object? node)
    {
        var data = ReflectionUtil.AsStringDictionary(ReflectionUtil.GetMemberValue(node, "data"));
        if (data == null) return "";
        try
        {
            var localized = data.Localize("Name");
            if (!string.IsNullOrWhiteSpace(localized) && !string.Equals(localized, "Name", StringComparison.OrdinalIgnoreCase))
                return localized.Trim();
        }
        catch { }
        return data.TryGetValue("Name", out var name) ? name?.Trim() ?? "" : "";
    }

    private static string ResolveModeId()
    {
        try
        {
            var mode = AuraModeRuntime.Current(AuraToolsIds.ModId, refresh: true)?.ModeId;
            if (!string.IsNullOrWhiteSpace(mode)) return mode!;
        }
        catch { }
        try { return LobbyManager.Instance?.CurrentLobbyModeType ?? "Normal"; }
        catch { return "Normal"; }
    }

    private static string ResolveRoleId()
    {
        try { return ReadDataId(RoleTable.Instance?.Career); }
        catch { return ""; }
    }

    private static string ResolveStage(string fallback)
    {
        var nodeName = NodeName(CurrentNode());
        if (nodeName.Length > 0) return nodeName;
        var manager = MapManager.Instance?.ModeMapManager;
        var value = ReflectionUtil.ReadString(manager, "CurrentLevel", "CurLevel", "Level", "MapIndex", "Stage");
        return string.IsNullOrWhiteSpace(value) ? fallback : value!;
    }

    private static int ResolveLevel()
    {
        var value = ReflectionUtil.GetMemberValue(MapManager.Instance?.ModeMapManager, "Level");
        try { return Convert.ToInt32(value); }
        catch { return 0; }
    }

    private static int SafeMoney(RoleTable? role)
    {
        try
        {
            var value = ReflectionUtil.GetMemberValue(role, "Money");
            return value == null ? 0 : Convert.ToInt32(value);
        }
        catch { return 0; }
    }

    private static string ReadDataId(IDataConfig? value)
    {
        try
        {
            return value?.data != null && value.data.TryGetValue("Id", out var id)
                ? id ?? ""
                : value?.InstanceID ?? "";
        }
        catch { return ""; }
    }

    private static string DisplayName(DataType type, string id)
    {
        if (type == DataType.Card) return AuraToolsPlayerDisplay.CardName(id);
        if (type == DataType.Relic) return AuraToolsPlayerDisplay.RelicName(id);
        if (type == DataType.Bless) return AuraToolsPlayerDisplay.BlessingName(id);
        return TextCatalog.Text("内容");
    }

    private static string Display(AdventureArchiveContentEntry entry)
    {
        return string.IsNullOrWhiteSpace(entry.DisplayName) ? TextCatalog.Text("已失效内容") : entry.DisplayName;
    }

    private static string EventName(string eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId)) return TextCatalog.Text("事件");
        try
        {
            var row = AuraGameDataHostApi.CopyRow(DataType.Event, eventId);
            if (row != null)
            {
                var localized = row.Localize("Name");
                if (!string.IsNullOrWhiteSpace(localized) && !string.Equals(localized, "Name", StringComparison.OrdinalIgnoreCase))
                    return localized.Trim();
            }
        }
        catch { }
        return TextCatalog.Text("事件");
    }

    private static string LocalizedField(IDataConfig? config, string field)
    {
        try { return config?.data?.Localize(field) ?? ""; }
        catch { return ""; }
    }

    private static string CleanRichText(string value)
    {
        return Regex.Replace(value ?? "", "<[^>]+>", " ")
            .Replace("\r", " ").Replace("\n", " ").Trim();
    }

    private static string NodeTypeLabel(string type)
    {
        var normalized = (type ?? "").Trim().ToLowerInvariant();
        if (normalized.Contains("battle") || normalized.Contains("enemy")) return TextCatalog.Text("战斗地点");
        if (normalized.Contains("event")) return TextCatalog.Text("事件地点");
        if (normalized.Contains("shop")) return TextCatalog.Text("商店");
        if (normalized.Contains("rest")) return TextCatalog.Text("休整地点");
        return TextCatalog.Text("冒险地点");
    }

    private static string PreferReason(string current, string next)
    {
        if (string.IsNullOrWhiteSpace(current)) return next;
        if (next == "reward" || next == "shop" || next == "event-choice" || next == "battle-settled") return next;
        return current;
    }

    private static string Signed(int value) => value > 0 ? "+" + value : value.ToString();

    private static void UnbindRoleTable()
    {
        if (observedRole == null) return;
        observedRole.cardList.CollectionChanged -= OnInventoryChanged;
        observedRole.UnCardList.CollectionChanged -= OnInventoryChanged;
        observedRole.relicList.CollectionChanged -= OnInventoryChanged;
        observedRole.WithoutArmedRelicList.CollectionChanged -= OnInventoryChanged;
        observedRole.blessingConfigs.CollectionChanged -= OnInventoryChanged;
        observedRole.PropertyChanged -= OnRolePropertyChanged;
        observedRole = null;
    }

    private static void ResetCaptureState()
    {
        lastSnapshot = null;
        lastSnapshotSignature = "";
        pendingSnapshotReason = "";
        activeEventId = "";
        eventOccurrence = "";
        lastMapIdentity = "";
    }

    private static void ResetActiveState()
    {
        activeNetworkAdventureId = "";
        activePerspectivePlayerId = "";
        captureRoomGeneration = -1;
        ResetCaptureState();
    }

    private static void Run(string operation, Action action)
    {
        try { action(); }
        catch (Exception ex) { AuraToolsLog.Warn("[AdventureArchive] " + operation + " failed: " + ex.Message); }
    }
}
