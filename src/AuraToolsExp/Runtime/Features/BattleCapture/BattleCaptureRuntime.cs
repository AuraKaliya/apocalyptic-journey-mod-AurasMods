using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using AuraToolsExp.BattleCore;
using AuraShared.Core;
using Data.Save;
using Newtonsoft.Json;
using UnityEngine;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Manual, main-thread diagnostic capture. It has no action writer or training-data promotion.</summary>
public static partial class BattleCaptureRuntime
{
    private static int mainThread;
    private static object? roleIdentity;
    private static object? fightIdentity;
    private static CaptureIdentityTable identities = new();
    private static string runId = "", battleId = "";
    private static long revision;
    private static long hostBattleSession;
    private static string previous = "";
    private static SortedDictionary<string, string>? assemblyHashes;

    public static void Initialize() { mainThread = Thread.CurrentThread.ManagedThreadId; NativeCoroutineCapture.Initialize(); NativeDicePresentationObserver.Initialize(); NativeLuaSourceObserver.Initialize(); }

    public static BattleCaptureResult Capture()
    {
        if (mainThread == 0 || Thread.CurrentThread.ManagedThreadId != mainThread)
            throw new InvalidOperationException("Battle capture requires the initialized game main thread.");
        var watch = Stopwatch.StartNew();
        var fight = Raw(typeof(FightManager), "Instance");
        var player = Raw(typeof(FightPlayer), "Instance");
        if (fight == null || player == null) throw new InvalidOperationException("No initialized local battle is available.");
        var lifecycle = AuraBattleLifecycleStateRuntime.Current;
        var runtime = Raw(typeof(Singleton<GameRuntimeData>), "Instance");
        var role = runtime == null ? null : Raw(runtime, "roleTable");
        var ui = UnityEngine.Object.FindObjectsByType<FightUI>(FindObjectsSortMode.None).SingleOrDefault(x => x.gameObject.activeInHierarchy);
        var lazy = Raw(typeof(FightCardManager), "_lazyInstance") as Lazy<FightCardManager>;
        if (fight == null || player == null || role == null || ui == null || lazy == null || !lazy.IsValueCreated)
            throw new InvalidOperationException("No initialized local battle is available.");
        // The shared lifecycle intentionally ends before the same FightUI chest closes.
        // Retain only a previously captured physical UI/role pair; never invent a new
        // active session from a stale isWin flag or an unrelated/reused window.
        var retainedSettlement = lifecycle.SessionId <= 0;
        if (retainedSettlement && !(hostBattleSession > 0 && ReferenceEquals(role,roleIdentity) && ReferenceEquals(ui,fightIdentity) &&
            Raw(ui,"isWin") is true && Raw(fight,"fightType") is FightType.None))
            throw new InvalidOperationException("No tracked battle settlement is available.");
        var capturedSession = retainedSettlement ? hostBattleSession : lifecycle.SessionId;
        var control = retainedSettlement ? "manual-settlement" : "manual-capture";
        if (!ReferenceEquals(role, roleIdentity))
        {
            roleIdentity = role; identities = new CaptureIdentityTable(); runId = Guid.NewGuid().ToString("N"); fightIdentity = null;
        }
        if (!ReferenceEquals(ui, fightIdentity) || hostBattleSession != capturedSession)
        { fightIdentity = ui; hostBattleSession = capturedSession; battleId = Guid.NewGuid().ToString("N"); revision = 0; previous = ""; }
        assemblyHashes ??= NativeHashes();
        var pass = new NativeCapturePass(identities, assemblyHashes);
        var snapshot = pass.Read(fight, player, role, runtime!, ui, lazy.Value, Raw(typeof(GameSaveManager), "NowSave"),
            new ExecutionStamp(runId, battleId, control, revision));
        if(retainedSettlement)
        {
            var settlement=snapshot.Fork();settlement.Boundary=DecisionBoundary.BattleSettlement;snapshot=settlement.Build();
            pass.Document.Provenance["battleIdentity"]="retained-same-ui-and-role-after-native-finalization";
        }
        var fingerprint = SnapshotCodec.SemanticFingerprint(snapshot);
        if (fingerprint != previous)
        {
            previous = fingerprint; revision++;
            var fork = snapshot.Fork(); fork.Execution = new ExecutionStamp(runId, battleId, control, revision); snapshot = fork.Build();
        }
        var bytes = SnapshotCodec.Encode(snapshot);
        pass.Document.SnapshotBase64 = Convert.ToBase64String(bytes);
        pass.Document.SnapshotSha256 = Hash(bytes);
        pass.Document.SemanticFingerprint = fingerprint;
        pass.Document.CapturedUtc = DateTime.UtcNow.ToString("O");
        pass.Document.AsyncInventory = NativeAsyncInventory.Capture(assemblyHashes["UniTask"], pass.ExistingWorldEntity, pass.SelectionGraphRoots);
        pass.Document.CaptureMilliseconds = watch.Elapsed.TotalMilliseconds;
        return new BattleCaptureResult(snapshot, pass.Document);
    }

    internal static object? Raw(object source, string field) => NativeFieldReader.TryRead(source, field, out var value) ? value : null;
    internal static string Hash(byte[] bytes)
    { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    internal static string HashText(string text) => Hash(Encoding.UTF8.GetBytes(text));
    private static SortedDictionary<string, string> NativeHashes()
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in new[] { "Witch", "Witch.Core", "AllScripts", "Loxodon.Framework.Obfuscation", "Mirror", "mscorlib", "DOTween", "UnityEngine.CoreModule", "UniTask", "ZLinq" })
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(x => x.GetName().Name == name);
            if (assembly == null || string.IsNullOrEmpty(assembly.Location)) { result[name] = "unavailable"; continue; }
            using var stream = File.OpenRead(assembly.Location);
            using var sha = SHA256.Create();
            result[name] = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
        var managed = Path.GetDirectoryName(typeof(UnityEngine.Object).Assembly.Location)!;
        var nativePlayer = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(managed)!)!, "UnityPlayer.dll");
        result["UnityPlayer"] = File.Exists(nativePlayer) ? Hash(File.ReadAllBytes(nativePlayer)) : "unavailable";
        return result;
    }
}

internal sealed partial class NativeCapturePass
{
    private readonly CaptureIdentityTable identities;
    private readonly Dictionary<long, StateEntity> entities = new();
    private readonly List<CardZone> zones = new();
    private readonly List<RandomStreamState> streams = new();
    private readonly Dictionary<string, int> aliases = new(StringComparer.Ordinal);
    private readonly List<ContinuationFrame> frames = new();
    private readonly Dictionary<string, StateValue> adventure = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StateValue> battle = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StateValue> interaction = new(StringComparer.Ordinal);
    private readonly HashSet<string> gapKeys = new(StringComparer.Ordinal);
    private IDictionary? nativeStatuses;
    public BattleCaptureDocument Document { get; } = new();
    internal NativeCapturePass(CaptureIdentityTable identities, SortedDictionary<string, string> hashes)
    { this.identities = identities; Document.NativeAssemblies = new SortedDictionary<string, string>(hashes, StringComparer.Ordinal); }

    internal BattleSnapshot Read(object fight, object player, object role, object runtime, FightUI ui, object cards, object? save, ExecutionStamp stamp)
    {
        adventure[AuraToolsExp.BattleCore.Rules.NativeDifficultyPrograms.CultureField] = StateValue.Text(CultureInfo.CurrentCulture.Name);
        nativeStatuses = ReadField(fight, "statuses") as IDictionary;
        CopyScalars(role, adventure, "role/", "san", "maxSan", "IsStarted", "isDead", "IsMoveOn", "MoneyMultiplier", "BuyBlessCount", "MaxAlCardCount", "SpecialCount", "CardCount", "CardBottomCount", "CardTopCount", "MainVarUpperBound", "SecondaryVarUpperBound", "OtherVarUpperBound", "InHighTide");
        CopyMap(ReadField(role, "SkillTime"), adventure, "skillTime/");
        adventure["integerMaps/skillTime"] = StateValue.Reference(ReadField(role, "SkillTime") is Dictionary<string, int> skillMap ? CaptureIntegerMap(skillMap) : 0);
        CopyMap(ReadField(role, "VarsMap"), adventure, "role/vars/");
        CopyMap(ReadField(role, "SpecialVarMap"), adventure, "role/special/");
        adventure["stringMaps/special"] = StateValue.Reference(ReadField(role, "SpecialVarMap") is IDictionary<string, string> specials ? CaptureStringMap(specials) : 0);
        CopyMap(ReadField(runtime, "Gain"), adventure, "account/gain/");
        adventure["account/runtime"] = StateValue.Reference(CaptureRuntimeData(runtime));
        CopyScalars(fight, battle, "fight/", "fightType", "level", "waitCount", "readyCount", "SumOfEnemyPositive", "EnemyHp", "wantLevel", "IsFake", "isReplayingRemoteActionCommand");
        battle["fight/present"] = StateValue.Boolean(true);
        PutScalar(battle, "network/serverActive", ReadField(typeof(Mirror.NetworkServer), "active"));
        var playerManager = ReadField(typeof(PlayerManager), "Instance");
        var playerIdentity = playerManager == null ? null : ReadField(playerManager, "netIdentity");
        if (playerIdentity != null) PutScalar(battle, "network/playerIsServer", ReadField(playerIdentity, "isServer"));
        else Gap("player-authority-unavailable", "battle/network", "No local player's raw network identity.");
        if (ReadField(typeof(Mirror.NetworkClient), "connectState") is Enum connectionState)
            battle["network/clientActive"] = StateValue.Boolean(connectionState.ToString() == "Connecting" || connectionState.ToString() == "Connected");
        else Gap("network-authority-unavailable", "battle/network", "Missing reviewed Mirror connection state.");
        CopyMap(ReadField(fight, "TempVarsMap"), battle, "temporaryAttributes/");
        PutScalar(battle, "debug/playerDefendGainMultiplier", ReadField(typeof(Commands), "DebugPlayerDefendGainMultiplier"));
        PutScalar(battle, "debug/playerHealMultiplier", ReadField(typeof(Commands), "DebugPlayerHealMultiplier"));
        battle["ui/present"] = StateValue.Boolean(!(ui is UnityEngine.Object nativeUi && nativeUi == null));
        CopyScalars(ui, battle, "ui/", "started", "ShouldCard", "NeedUpdateCardMsg", "isWin", "NowAnimation", "ShowReward");
        PutScalar(battle, "win/rewardMultiplier", ReadField(typeof(Fight_Win), "RewardMul"));
        PutScalar(battle, "handCapacity", ReadField(ui, "_cardTopCount"));
        CopyScalars(typeof(CardItem), interaction, "card/", "canUse", "UseCount");
        CopyScalars(typeof(CommonCardItem), interaction, "card/", "ExUseCount");
        CopyScalars(typeof(FightPlayer), battle, "player/", "TotalCost");
        battle["action/useCheckerCount"] = StateValue.Int32(Items(ReadField(typeof(CommonCardItem), "UseChecker"), "action/use-checkers").Count());
        battle["action/useCallbackCount"] = StateValue.Int32(Items(ReadField(typeof(CommonCardItem), "UseCallback"), "action/use-callbacks").Count());
        var nativeCallbacks = typeof(CommonCardItem).GetNestedType("<>c", System.Reflection.BindingFlags.NonPublic);
        bool NativeHookList(string field, bool checker, int count)
        {
            if (nativeCallbacks == null || Document.NativeAssemblies["Witch"] != "17f9f212b1dfea9d075e43393b2e83a0da1f1c15f2a54cdb36a432c8a305566b") return false;
            var expected = nativeCallbacks.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(m => m.Name.StartsWith("<.cctor>b__", StringComparison.Ordinal) && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(CommonCardItem) &&
                    (checker ? m.ReturnType == typeof(bool) : m.ReturnType.FullName?.StartsWith("System.ValueTuple`3", StringComparison.Ordinal) == true))
                .OrderBy(m => m.MetadataToken).ToArray();
            var actual = Items(ReadField(typeof(CommonCardItem), field), "action/" + field).OfType<Delegate>().ToArray();
            return expected.Length == count && actual.Length == count && actual.Select(d => d.Method).SequenceEqual(expected) &&
                actual.All(d => d.GetInvocationList().Length == 1 && d.Target?.GetType() == nativeCallbacks);
        }
        battle["action/nativeUseHooksExact"] = StateValue.Boolean(NativeHookList("UseChecker", true, 2) && NativeHookList("UseCallback", false, 5));
        var actionRouter = typeof(AuraShared.Core.AuraCardActionTransactionRouter);
        if (ReadField(actionRouter, "Handlers") is IDictionary actionHandlers)
        {
            battle["action/routerSubscribers"] = StateValue.Int32(actionHandlers.Count);
            var activeHandlers = 0; var ordinal = 0;
            foreach (DictionaryEntry entry in actionHandlers)
            {
                var handlerId = entry.Key as string ?? "";
                var callback = entry.Value == null ? null : ReadField(entry.Value, "action") as Delegate;
                var callbackType = callback?.Method.DeclaringType?.FullName ?? "";
                var ownCode = callback?.Method.Module.Assembly == typeof(BattleCaptureRuntime).Assembly;
                var cg = AuraToolsExp.Dll.Config.AuraToolsConfigService.SkillCg;
                var inactiveCg = ownCode && handlerId == "AuraToolsExp:AuraToolsExp.SkillCG" && callbackType.StartsWith("AuraToolsExp.Dll.Features.SkillCg.AuraToolsSkillCgRuntime", StringComparison.Ordinal)
                    && !cg.Enabled && !cg.CardUseCg.Enabled;
                var recorderType = typeof(BattleCaptureRuntime).Assembly.GetType("AuraToolsExp.Dll.Features.MatchRecords.Recording.MatchReplayRecorder");
                var inactiveRecorder = ownCode && handlerId == "AuraToolsExp:MatchRecords.Replay.Actions" && callbackType.StartsWith("AuraToolsExp.Dll.Features.MatchRecords.Recording.MatchReplayHookAdapter", StringComparison.Ordinal)
                    && !AuraToolsExp.Dll.Features.MatchRecords.AuraToolsMatchRecordsRuntime.ReplayEnabled && recorderType != null && ReadField(recorderType, "builder") == null && ReadField(recorderType, "activeRecord") == null;
                var audioProviders = callback?.Target == null ? null : ReadField(callback.Target, "soundProviders");
                var passiveAudio = callback?.Method.Module.Assembly == actionRouter.Assembly && handlerId == "AuraToolsExp:AuraToolsExp.Audio" &&
                    callbackType == "AudioArbiter.Shared.AudioArbiterRuntime+AudioArbiterComponent" && callback?.Method.Name == "OnCombatActionBefore" &&
                    audioProviders is ICollection providers && NativeFieldReader.IsFrameworkCollection(audioProviders) && providers.Count == 0;
                if (!inactiveCg && !inactiveRecorder && !passiveAudio) activeHandlers++;
                battle["action/routerSubscriber/" + ordinal + "/id"] = StateValue.Text(handlerId);
                battle["action/routerSubscriber/" + ordinal + "/method"] = StateValue.Text(callbackType + "." + callback?.Method.Name);
                battle["action/routerSubscriber/" + ordinal++ + "/inactive"] = StateValue.Boolean(inactiveCg || inactiveRecorder || passiveAudio);
            }
            battle["action/routerGameplaySubscribers"] = StateValue.Int32(activeHandlers);
        }
        battle["action/routerAssembly"] = StateValue.Text(BattleCaptureRuntime.Hash(System.IO.File.ReadAllBytes(actionRouter.Assembly.Location)));
        if (ReadField(typeof(AuraBattleLifecycleRouter), "handlerSnapshot") is Array lifecycleHandlers)
        {
            var subscriptions = lifecycleHandlers.Cast<object>()
                .Select(handler => ReadField(handler, "<Subscription>k__BackingField") as AuraBattleLifecycleSubscription).ToArray();
            if (subscriptions.All(subscription => subscription != null))
                battle["lifecycle/playerRoundStartingSubscribers"] =
                    StateValue.Int32(subscriptions.Count(subscription => subscription!.PlayerRoundStarting != null));
        }
        CopyScalars(typeof(FightUI), interaction, "ui/", "InIEn", "SpecialCount", "CanBeforeEnd", "SelectType");
        CopyScalars(ui, interaction, "ui/", "selectConfirmed");
        CopyScalars(typeof(ScriptExecutor), interaction, "script/", "deckUiSelectBusy");
        var playerId = Unit(player);
        battle["localPlayer"] = StateValue.Reference(playerId);
        var lastCard = ReadField(typeof(FightUI), "LastCard");
        battle["action/lastCard"] = StateValue.Reference(lastCard == null ? 0 : Data(lastCard, EntityKind.Card, playerId));
        var achievements = ReadField(typeof(AchievementRuntimeService), "Instance");
        if (achievements != null)
        {
            CopyScalars(achievements, battle, "achievement/", "currentTurnPlayedCards", "noCardUsedThisFight", "burnedCardsThisBattle", "resurrectedThisRun");
            if (ReadField(achievements, "cardUseBefore") is IDictionary inFlight) battle["achievement/inFlightUses"] = StateValue.Int32(inFlight.Count);
            var skillHookBlocker = RetrievalSkillHookBlocker(achievements);
            battle["achievement/retrievalSkillHooksExact"] = StateValue.Boolean(skillHookBlocker == null);
            if (skillHookBlocker != null) battle["achievement/retrievalSkillHookBlocker"] = StateValue.Text(skillHookBlocker);
        }
        battle["pending/dirtyStatusSync/count"] = StateValue.Int32(Items(ReadField(fight, "dirtyStatusSyncIds"), "status/dirty-sync").Count());
        Zone(role, "cardList", CardZoneKind.PermanentDeck, playerId);
        Zone(role, "UnCardList", CardZoneKind.Reserve, playerId);
        Zone(cards, "cardList", CardZoneKind.Draw, playerId);
        Zone(cards, "usedCardList", CardZoneKind.Discard, playerId);
        Zone(ui, "createCardQueue", CardZoneKind.PendingCreation, playerId);
        var hand = Items(ReadField(typeof(FightUI), "cardItemList"), "hand").Select(x => CardItemState(x, playerId)).ToArray();
        zones.Add(new CardZone(playerId, CardZoneKind.Hand, hand));
        zones.Add(new CardZone(playerId, CardZoneKind.InPlay,
            Items(ReadField(typeof(FightUI), "WaitCard"), "inPlay").Select(x => CardItemState(x, playerId, "inPlay/"))));
        battle["drawTop"] = StateValue.Symbol("last-index");
        foreach (var field in new[] { "tempList", "FightcardList", "nascentList" })
        {
            battle["rawCardView/" + field] = StateValue.References(Items(ReadField(cards, field), field).Select(x => Data(x, EntityKind.Card, playerId)));
            Gap("unmapped-card-view", field, "Ordered native references retained; zone semantics are not certified.");
        }
        var skillIds = new List<long>();
        foreach (var item in Items(ReadField(ui, "skillItems"), "skills"))
        {
            var config = ReadField(item, "dataConfig");
            if (config == null) continue;
            var dataId = Data(config, EntityKind.Card, playerId);
            var id = identities.Get(item);
            var fields = new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(dataId) };
            CopyScalars(item, fields, "ui/", "isLine", "lasttime");
            entities[id] = new StateEntity(id, EntityKind.Skill, entities[dataId].Definition, playerId, StateLifetime.Instance, fields);
            skillIds.Add(id);
        }
        battle["skills"] = StateValue.References(skillIds);
        DataList(role, "relicList", EntityKind.Relic, adventure, "relics", playerId);
        DataList(role, "WithoutArmedRelicList", EntityKind.Relic, adventure, "unarmedRelics", playerId);
        DataList(role, "blessingConfigs", EntityKind.Blessing, adventure, "blessings", playerId);
        var career = ReadField(role, "Career");
        if (career != null) adventure["career"] = StateValue.Reference(Data(career, EntityKind.StateBlock, playerId));
        if (save == null) Gap("missing-save", "adventure", "The active save object is absent.");
        else
        {
            CopyScalars(save, adventure, "save/", "HardLevel", "isCheat", "modeType", "Level", "Seed");
            CopyMap(ReadField(save, "GameVars"), adventure, "save/gameVars/");
            DataList(save, "HardTags", EntityKind.Difficulty, adventure, "hardTags", playerId);
            DataList(save, "SlotTags", EntityKind.Difficulty, adventure, "slotTags", playerId);
        }
        var statusOrder = new List<long>();
        var statusKeys = new List<long>();
        if (nativeStatuses is IDictionary statuses)
            foreach (DictionaryEntry pair in statuses)
            {
                var keyId = identities.GetPart(fight, "status-key/" + pair.Key);
                entities[keyId] = new StateEntity(keyId,EntityKind.StateBlock,"native:StatusKey",2,StateLifetime.Battle,
                    new Dictionary<string,StateValue>{{"value",StateValue.Text((string)pair.Key)}});
                statusKeys.Add(keyId);
                if (pair.Value == null) continue;
                var unit = ReadField(pair.Value, "fatherObject");
                if (unit != null) { var id = Unit(unit); battle["status/" + pair.Key] = StateValue.Reference(id); statusOrder.Add(id); }
            }
        battle["statusOrder"] = StateValue.References(statusOrder);
        battle["statusKeyInventory"] = StateValue.References(statusKeys);
        var roleOrder = new List<long>();
        foreach (var roleEntry in NullableItems(ReadField(fight, "roleQueue"), "fight/roleQueue"))
        {
            var key = roleEntry == null ? null : ReadField(roleEntry, "InstanceId") as string;
            if (!string.IsNullOrEmpty(key) && nativeStatuses?.Contains(key) == true && nativeStatuses[key] != null)
                roleOrder.Add(StatusReference(nativeStatuses[key]));
        }
        battle["roster/players"] = StateValue.References(roleOrder);
        var patterns = ReadField(fight, "patternManager");
        battle["roster/partners"] = StateValue.References((patterns == null ? Array.Empty<object?>() : NullableItems(ReadField(patterns, "PatternList"), "fight/partners"))
            .Select(partner => partner == null || partner is UnityEngine.Object obj && obj == null ? 0 : StatusReference(ReadField(partner, "Status"))));
        var enemyManager = ReadField(fight, "enemyManager");
        if (enemyManager == null) Gap("enemy-roster-unavailable", "fight/enemies", "Raw enemy manager instance is unavailable.");
        else
        {
            battle["roster/enemies"] = StateValue.References(NullableItems(ReadField(enemyManager, "enemyList"), "fight/enemies")
                .Select(enemy => enemy == null || enemy is UnityEngine.Object obj && obj == null ? 0 : StatusReference(ReadField(enemy, "Status"))));
            PutScalar(battle, "enemy/count", ReadField(typeof(EnemyManager), "enemyCount"));
            PutScalar(battle, "enemy/settlementMultiplier", ReadField(typeof(EnemyManager), "SettlementMultiplier"));
            PutScalar(battle, "enemy/wheelEnabled", ReadField(enemyManager, "wheelBattleEnabled"));
            CopyScalars(enemyManager, battle, "enemy/", "IndexCount", "InitLoad", "LevelId");
            var pendingEnemies = Items(ReadField(enemyManager, "pendingEnemyQueue"), "enemy/pending").ToArray();
            battle["enemy/pendingCount"] = StateValue.Int32(pendingEnemies.Length);
            for (var index=0;index<pendingEnemies.Length;index++) PutScalar(battle, "enemy/pending/"+index, pendingEnemies[index]);
        }
        var blessingRuntime = ReadField(typeof(Singleton<BlessingRelic>), "Instance");
        var effects = ReadField(typeof(Singleton<EffectManager>), "Instance");
        PutScalar(battle, "entry/playerCount", ReadField(typeof(GameEntryUI), "playerCount"));
        battle["presentation/mainCameraPresent"] = StateValue.Boolean(UnityEngine.Camera.main != null);
        battle["presentation/timeScale"] = StateValue.Float32(UnityEngine.Time.timeScale);
        var uiManager = ReadField(typeof(Witch.UI.UIManager), "Instance");
        var uiRegistry = uiManager == null ? null : ReadField(uiManager, "uiList") as IDictionary;
        if (uiRegistry == null) throw new InvalidOperationException("Native UI registry is unavailable for the presentation boundary.");
        var curtain = uiRegistry["CurtainTurnUI"] as UnityEngine.Component;
        battle["presentation/curtainPresent"] = StateValue.Boolean(curtain != null && curtain.GetComponent<CurtainTurnUI>() != null);
        battle["presentation/dotweenHash"] = StateValue.Text(Document.NativeAssemblies["DOTween"]);
        battle["presentation/effectRegistryCaptured"] = StateValue.Boolean(effects != null && ReadField(effects, "EffectInfos") is IDictionary);
        if (effects != null && ReadField(effects, "EffectInfos") is IDictionary effectAssets)
            foreach (DictionaryEntry entry in effectAssets)
            {
                if (entry.Key is not string effectName || entry.Value is not EffectBase effect) continue;
                var effectId = identities.Get(effect); var fields = new Dictionary<string, StateValue> { ["name"] = StateValue.Text(effectName), ["type"] = StateValue.Text(effect.GetType().FullName ?? "unknown") };
                CopyScalars(effect, fields, "", "target", "duration");
                if (effect is EnemyEffectInfo || effect is CardEffectInfo) CopyScalars(effect, fields, "", "type");
                // Keep the CLR type distinct from the native per-effect area enum.
                fields["assetType"] = StateValue.Text(effect.GetType().FullName ?? "unknown");
                var prefab = ReadField(effect, "effectPrefab") as UnityEngine.GameObject;
                fields["prefabPresent"] = StateValue.Boolean(prefab != null);
                var behaviours = prefab == null ? Array.Empty<UnityEngine.MonoBehaviour>() : prefab.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true);
                fields["prefabBehaviours"] = StateValue.Text(string.Join("\n", behaviours.Select(b => b == null ? "missing-script" : b.GetType().FullName).OrderBy(n => n, StringComparer.Ordinal)));
                fields["behaviourCount"] = StateValue.Int32(behaviours.Length);
                for (var index = 0; index < behaviours.Length; index++)
                {
                    var component = behaviours[index]; var prefix = "behaviour/" + index + "/";
                    fields[prefix + "type"] = StateValue.Text(component == null ? "missing-script" : component.GetType().FullName ?? "unknown");
                    var active = component != null && component.enabled;
                    for (var parent = component == null ? null : component.transform; parent != null; parent = parent.parent)
                    { active &= parent.gameObject.activeSelf; if (prefab != null && parent == prefab.transform) break; }
                    fields[prefix + "active"] = StateValue.Boolean(active);
                    if (component?.GetType().FullName == "UI.ScreenEffect.ShakeScreenEffect") CopyScalars(component, fields, prefix, "count", "duration", "intensity", "delay");
                }
                entities[effectId] = new StateEntity(effectId, EntityKind.StateBlock, "native:EffectAsset", 2, StateLifetime.Instance, fields);
                battle["presentation/effect/" + effectName] = StateValue.Reference(effectId);
            }
        battle["blessingRuntimeConfigs"] = StateValue.References(blessingRuntime == null ? Array.Empty<long>() :
            Items(ReadField(blessingRuntime, "DataConfigs"), "battle/blessing-runtime").Select(value=>Data(value,EntityKind.StateBlock,playerId)));
        var actionOrder = Items(ReadField(fight, "ActionQueue"), "fight/ActionQueue").Select(value => Unit(value)).ToArray();
        battle["actionOrder"] = StateValue.References(actionOrder);
        if (ReadField(fight, "statusData") is IDictionary authoritative)
            foreach (DictionaryEntry item in authoritative)
                if (item.Key is string key && item.Value != null) battle["authoritativeStatus/" + key] = StateValue.Reference(CapturedObject(item.Value, 2, 0));
        foreach (var field in new[] { "eventList", "targetList", "processingEventList", "processingTargetList" })
        {
            var pending = Items(ReadField(fight, field), field).ToArray();
            battle["pending/" + field + "/count"] = StateValue.Int32(pending.Length);
            battle["pending/" + field + "/records"] = StateValue.References(pending.Select(value => CapturedObject(value, 2, 0)));
            if (pending.Length != 0) Gap("pending-native-command", field, "Pending native command payloads are not yet replayable.");
        }
        CaptureAdventure(role, runtime, save, playerId);
        CaptureAdventurePanels(role);
        CaptureRandom(fight, ui);
        CaptureListeners(ui, playerId);
        CaptureHandSelection(ui,playerId);
        CaptureCompilerStatics();
        CaptureCardTagCache(cards, playerId);
        CaptureBattleFlow(fight, ui, playerId);
        Gap("rules-not-certified", "rules", "Diagnostic capture is not an exact rule environment or a training sample.");
        Gap("trigger-trace-unavailable", "battle/events", "Listener order is captured; active C# stacks, coroutine locals and a complete event trace are not captured.");
        Gap("legality-not-certified", "interaction", "Raw control flags do not constitute native action legality.");
        entities[1] = new StateEntity(1, EntityKind.Adventure, "native:adventure", 0, StateLifetime.Adventure, adventure);
        entities[2] = new StateEntity(2, EntityKind.Battle, "native:battle", 0, StateLifetime.Battle, battle);
        entities[3] = new StateEntity(3, EntityKind.Interaction, "native:interaction", 0, StateLifetime.Continuation, interaction);
        entities[4] = new StateEntity(4, EntityKind.ControlBudget, "manual:no-controller", 0, StateLifetime.Battle,
            new Dictionary<string, StateValue> { ["controllerPresent"] = StateValue.Boolean(false) });
        var rules = new RuleIdentity(BattleCaptureRuntime.HashText(JsonConvert.SerializeObject(Document.NativeAssemblies)),
            BattleCaptureRuntime.HashText("AuraToolsExp/native-diagnostic/v22"), BattleCaptureRuntime.HashText("unverified-scenario"));
        return new BattleSnapshot(rules, stamp, frames.Count > 0 ? DecisionBoundary.Selection : DecisionBoundary.PostAction,
            entities.Values, zones, streams, aliases, frames);
    }

    private object? ReadField(object source, string field)
    {
        if (NativeFieldReader.TryRead(source, field, out var value)) return value;
        Gap("missing-native-field", (source as Type ?? source.GetType()).FullName + "/" + field, "No raw field or auto-property backing field exists.");
        return null;
    }
    private void Gap(string code, string path, string detail)
    { if (gapKeys.Add(code + "|" + path)) Document.Gaps.Add(new BattleCaptureGap { Code = code, Path = path, Detail = detail }); }
    private IEnumerable<object> Items(object? source, string path)
    {
        if (source == null) { Gap("null-collection", path, "Null collection was not converted into evidence of an empty native state."); return Array.Empty<object>(); }
        if (source is not IEnumerable enumerable || !NativeFieldReader.IsFrameworkCollection(source))
        { Gap("unsupported-collection", path, "No iteration of custom collection: " + source.GetType().FullName); return Array.Empty<object>(); }
        var result = new List<object>();
        foreach (var item in enumerable)
        {
            if (item == null) throw new InvalidOperationException("Null element in native collection: " + path);
            if (result.Count >= BattleSnapshot.MaximumEntities) throw new InvalidOperationException("Native collection exceeds diagnostic safety limit: " + path);
            result.Add(item);
        }
        return result;
    }
    private void CopyScalars(object source, Dictionary<string, StateValue> output, string prefix, params string[] names)
    {
        foreach (var name in names)
        {
            PutScalar(output, prefix + name, ReadField(source, name));
            Document.Provenance[prefix + name] = (source as Type ?? source.GetType()).FullName + "." + name;
        }
    }
    private void PutScalar(Dictionary<string, StateValue> output, string key, object? value)
    {
        switch (value)
        {
            case null: output[key + "/isNull"] = StateValue.Boolean(true); break;
            case bool v: output[key] = StateValue.Boolean(v); break;
            case int v: output[key] = StateValue.Int32(v); break;
            case long v: output[key] = StateValue.Int64(v); break;
            case float v: output[key] = StateValue.Float32(v); break;
            case double v: output[key] = StateValue.Float64(v); break;
            case string v: output[key] = StateValue.Text(v); break;
            case Enum v: output[key] = StateValue.Int64(Convert.ToInt64(v)); break;
            default: Gap("unsupported-value", key, value.GetType().FullName ?? "unknown"); break;
        }
    }
    private void CopyMap(object? map, Dictionary<string, StateValue> output, string prefix)
    {
        if (map is not IDictionary dictionary || !NativeFieldReader.IsFrameworkCollection(map)) { Gap("missing-map", prefix, "Native map is null or not an explicitly supported dictionary."); return; }
        foreach (DictionaryEntry item in dictionary)
        {
            if (item.Key is not string key) { Gap("unsupported-map-key", prefix, "Only exact string keys are supported here."); continue; }
            PutScalar(output, prefix + key, item.Value);
        }
    }
    private void Zone(object source, string field, CardZoneKind kind, long owner) =>
        zones.Add(new CardZone(owner, kind, Items(ReadField(source, field), kind.ToString()).Select(x => Data(x, EntityKind.Card, owner))));
    private void DataList(object source, string field, EntityKind kind, Dictionary<string, StateValue> output, string key, long owner) =>
        output[key] = StateValue.References(Items(ReadField(source, field), field).Select(x => Data(x, kind, owner)));
}
