using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using UnityEngine;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    internal long ExistingWorldEntity(object value)
    {
        if(value is UnityEngine.Component diceComponent&&diceComponent!=null){var icon=diceComponent.GetComponentInParent<DiceIcon>();if(icon!=null){var iconId=identities.Get(icon);if(entities.ContainsKey(iconId))return iconId;}}
        if (value is FightManager || value is FightUI || value is GameConfigManager) return 2;
        if (ReferenceEquals(value, global::RoleTable.Instance)) return 1;
        if (value is CardItem card && ReadField(card, "dataConfig") is DataConfig config) return identities.Get(config);
        if (value is UnityEngine.Component component && component != null)
        {
            var cardOwner = component.GetComponentInParent<CardItem>();
            if (cardOwner != null && ReadField(cardOwner, "dataConfig") is DataConfig ownedCard) return identities.Get(ownedCard);
        }
        var id = identities.Get(value);
        if (entities.ContainsKey(id)) return id;
        var unit = entities.Values.FirstOrDefault(e => e.Kind == EntityKind.Unit && e.Fields.TryGetValue("status/nativeIdentity", out var identity) && identity.AsInt64() == id);
        return unit?.Id ?? 0;
    }
    private void CaptureBattleFlow(object fight, FightUI ui, long playerId)
    {
        battle["clock/frame"] = StateValue.Int32(Time.frameCount); battle["clock/scaledTime"] = StateValue.Float32(Time.time); battle["clock/unscaledTime"] = StateValue.Float32(Time.unscaledTime);
        battle["presentation/unityPlayerHash"] = StateValue.Text(Document.NativeAssemblies.TryGetValue("UnityPlayer", out var hash) ? hash : "unavailable");
        battle["runtime/zlinqHash"]=StateValue.Text(Document.NativeAssemblies.TryGetValue("ZLinq",out var zlinqHash)?zlinqHash:"unavailable");
        battle["presentation/gameSpeed"] = StateValue.Float32(GameSpeed.Multiplier);
        battle["presentation/stringScrambleKnown"]=StateValue.Boolean(NativeDicePresentationObserver.TryRead(out var scrambleSeed));battle["presentation/stringScrambleSeed"]=StateValue.Int32(scrambleSeed);
        battle["presentation/dotweenDefaultEase"]=StateValue.Text(DG.Tweening.DOTween.defaultEaseType.ToString());
        var diceContainer=ReadField(FightPlayer.Instance,"diceIconList")as Transform;var dicePrefab=diceContainer==null?null:diceContainer.Find("DiceIconPrefab")?.GetComponent<DiceIcon>();
        battle["presentation/diceContainerPresent"]=StateValue.Boolean(diceContainer!=null);battle["presentation/diceRangePresent"]=StateValue.Boolean(dicePrefab!=null&&ReadField(dicePrefab,"range")!=null);
        battle["presentation/diceDuration"]=StateValue.Float32(dicePrefab==null?0:(float)ReadField(dicePrefab,"rollDuration")!);
        var diceViews=new List<long>();foreach(var icon in UnityEngine.Object.FindObjectsByType<DiceIcon>(FindObjectsSortMode.None)){var iconId=identities.Get(icon);diceViews.Add(iconId);entities[iconId]=new StateEntity(iconId,EntityKind.StateBlock,"native:DiceIconAnchor",2,StateLifetime.Instance,new Dictionary<string,StateValue>{["active"]=StateValue.Boolean(icon.gameObject.activeInHierarchy)});}battle["diceIcon/activeViews"]=StateValue.References(diceViews);
        battle["presentation/audioPresent"] = StateValue.Boolean(ReadField(typeof(AudioManager), "Instance") != null);
        battle["presentation/captionPresent"] = StateValue.Boolean(Witch.UI.UIManager.Instance.GetUI<CaptionUI>("CaptionUI") != null);
        battle["ui/cardContainerPresent"] = StateValue.Boolean(ReadField(ui, "cardContainer") != null);
        battle["ui/topBarPresent"] = StateValue.Boolean(Witch.UI.UIManager.Instance.GetUI<TopBarUI>("TopBarUI") != null);
        battle["skill/contractsVersion"] = StateValue.Int32(1);
        battle["capture/cardObjects"]=StateValue.Boolean(true);battle["hand/version"]=StateValue.Int32(CollectionVersion(ReadField(typeof(FightUI),"cardItemList")!));
        foreach(DataType type in Enum.GetValues(typeof(DataType)))battle["dataType/"+(int)type]=StateValue.Text(type.ToString());
        battle["scene/breaks"]=StateValue.Boolean(GameObject.Find("Breaks")!=null);battle["scene/gameEntry"]=StateValue.Boolean(GameObject.Find("Canvas/GameEntryUI")!=null);
        PutScalar(battle,"debug/playerMaxHpGainMultiplier",ReadField(typeof(Commands),"DebugPlayerMaxHpGainMultiplier"));
        var blessingCollection = ReadField(global::RoleTable.Instance, "blessingConfigs");
        var blessingListener = ReadField(global::RoleTable.Instance, "blessAddListener") as Delegate;
        var collectionChanged = blessingCollection == null ? null : ReadField(blessingCollection, "CollectionChanged") as Delegate;
        battle["role/blessingAddListenerExact"] = StateValue.Boolean(blessingListener != null && blessingListener.Method.Module.Assembly == typeof(global::RoleTable).Assembly && collectionChanged != null &&
            collectionChanged.GetInvocationList().Length == 1 && collectionChanged.Equals(blessingListener));
        var relics=ReadField(global::RoleTable.Instance,"relicList");var unarmed=ReadField(global::RoleTable.Instance,"WithoutArmedRelicList");
        bool NativeCollection(object? collection){var callback=collection==null?null:ReadField(collection,"CollectionChanged")as Delegate;return callback!=null&&callback.GetInvocationList().Length==1&&callback.Method.Module.Assembly==typeof(global::RoleTable).Assembly;}
        battle["role/relicListenersExact"]=StateValue.Boolean(NativeCollection(relics)&&NativeCollection(unarmed));
        battle["ui/nativeIdentity"] = StateValue.Int64(identities.Get(ui));
        PutScalar(battle, "ui/IsReset", ReadField(typeof(FightUI), "IsReset")); PutScalar(battle, "ui/turnButtonActive", true); PutScalar(battle, "ui/turnButtonInteractable", true);
        PutScalar(battle, "turn/nextIntentRevision", ReadField(fight, "nextActionIntentRevision")); PutScalar(battle, "turn/appliedIntentRevision", ReadField(fight, "lastAppliedActionIntentBatchRevision")); PutScalar(battle, "turn/consumedIntentRevision", ReadField(fight, "lastConsumedActionIntentBatchRevision"));
        PutScalar(battle, "turn/announceCount", ReadField(fight, "announceCount"));
        var units = entities.Values.Where(e => e.Kind == EntityKind.Unit).ToArray();
        var done = Items(ReadField(fight, "playerTurnDoneSet"), "turn/done").OfType<string>().ToArray();
        battle["turn/donePlayers"] = StateValue.References(units.Where(e => done.Contains(e.Fields["unit/InstanceId"].AsText())).Select(e => e.Id));
        battle["turn/firstDeadPlayer"] = StateValue.Reference(units.FirstOrDefault(e => e.Fields.TryGetValue("status/firstDeadReviveMarked", out var marked) && marked.AsBoolean())?.Id ?? 0);
        battle["network/connectionCount"] = StateValue.Int32(Mirror.NetworkServer.connections.Count);
        PutScalar(battle, "debug/clearShieldOnTurnStart", ReadField(typeof(Commands), "DebugClearShieldOnTurnStart"));
        var enemy = ReadField(typeof(EnemyManager), "Instance"); PutScalar(battle, "enemy/indexCount", enemy == null ? null : ReadField(enemy, "IndexCount"));
        var levelData = ReadField(typeof(EnemyManager), "levelData") as IDictionary<string, string>;
        battle["enemy/levelEnemyIds"] = StateValue.Text(levelData != null && levelData.TryGetValue("EnemyIds", out var ids) ? ids : "");
        battle["enemy/adventureLevel"] = StateValue.Int32(MapManager.Instance == null ? 0 : MapManager.Instance.Level);
        PutScalar(battle, "enemy/debugGrowthMultiplier", ReadField(typeof(Commands), "DebugEnemyGrowthMultiplier"));
        var sample = UnityEngine.Object.FindObjectsByType<Enemy>(FindObjectsSortMode.None).FirstOrDefault();
        battle["enemy/debugAttackMultiplier"] = StateValue.Float32(Commands.DebugGetEnemyAttackMultiplier(sample)); battle["enemy/debugHpMultiplier"] = StateValue.Float32(Commands.DebugGetEnemyHpMultiplier(sample));
        // Retained coroutine references can include an already destroyed enemy.
        // A screen-space spawn anchor requires an existing status-bar view.
        var sampleState = units.FirstOrDefault(e => e.Fields["unit/isEnemy"].AsBoolean() &&
            !e.Fields["unit/destroyed"].AsBoolean() && e.Fields.ContainsKey("presentation/statusBar/x") && e.Fields.ContainsKey("presentation/statusBar/y"));
        if (sampleState != null)
        {
            battle["enemy/spawnStatusBarX"] = sampleState.Fields["presentation/statusBar/x"]; battle["enemy/spawnStatusBarY"] = sampleState.Fields["presentation/statusBar/y"];
        }
        var narration = ReadField(typeof(Singleton<NarrationManager>), "Instance");
        if (narration != null)
        {
            CopyMap(ReadField(narration, "roleNarrationLastPlayedTimes"), battle, "narration/last/");
            CopyMap(ReadField(narration, "roleNarrationSuppressUntilTimes"), battle, "narration/suppress/");
        }
        CaptureChatState();
        var levelRow=ReadField(typeof(EnemyManager),"levelData") as System.Collections.IDictionary;if(levelRow!=null&&levelRow.Contains("Note"))PutScalar(battle,"enemy/levelNote",levelRow["Note"]);
        var mode = MapManager.Instance?.ModeMapManager;
        battle["mode/type"]=StateValue.Text(mode?.GetType().FullName??"");
        battle["win/settlementScoreBonus"] = StateValue.Int32(mode == null ? 0 : mode.GetCurrentSettlementScoreBonus());
    }

    private void CaptureChatState()
    {
        var chat = ChatUI.Instance;
        battle["chat/present"] = StateValue.Boolean(chat != null);
        if (chat != null) CopyScalars(chat, battle, "chat/", "nowTime", "isOpen", "isTimerRunning");
    }
}
