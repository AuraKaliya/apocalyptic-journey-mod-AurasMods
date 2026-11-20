using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using AuraToolsExp.Dll.Modules;
using AuraToolsExp.Dll.Modules.Contracts;
using Data.Save;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public static class Entry
{
    [ModInitialize]
    public static void Initialize(ModConfig config)
    {
        const string prefix = "-aura-battle-";
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(x => x.StartsWith(prefix, StringComparison.Ordinal) && x.Contains("="));
        if (argument == null) return;
        var separator = argument.IndexOf('=');
        var output = Path.GetFullPath(argument.Substring(separator + 1));
        Aura.Testing.ProbeEnvironment.Initialize(output, freshProfile: true);
        var probe = new GameObject("Aura.BattleCaptureProbe").AddComponent<Probe>();
        probe.Output = output;
        probe.Kind = argument.Substring(prefix.Length, separator - prefix.Length);
        UnityEngine.Object.DontDestroyOnLoad(probe.gameObject);
    }
}

public sealed partial class Probe : MonoBehaviour
{
    internal string Output = "";
    internal string Kind = "capture";
    private readonly List<string> checks = new();
    private readonly Dictionary<string, object> details = new();
    private bool complete;
    private string stage = "initialize", level = "";
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private void Awake() { Application.runInBackground = true; }
    private void Start() => StartCoroutine(Guard());
    private IEnumerator Guard()
    {
        var stack = new Stack<IEnumerator>(); stack.Push(Run());
        while (!complete && stack.Count > 0)
        {
            object? next;
            try { if (!stack.Peek().MoveNext()) { stack.Pop(); continue; } next = stack.Peek().Current; }
            catch (Exception error) { Finish(stage + ": " + error); yield break; }
            if (next is IEnumerator nested) stack.Push(nested); else yield return next;
        }
    }

    private IEnumerator Run()
    {
        yield return Until(() => UIManager.Instance?.GetUI<MainMenuUI>("MainMenuUI") != null && AuraGameData.Shared.GameApi.AuraGameDataHostApi.IsNativeCatalogReady, "native catalog", 60);
        details["modIsolation"] = Aura.Testing.AuraToolsModIsolation.Verify(Output);
        Check(true, "AuraToolsExp only");
        if (Kind != "capture") { yield return RunSkillCase(); Finish(null); yield break; }
        yield return Bootstrap();
        yield return Battle();
        details["eventOrdering"] = NativeEventComparison.Verify();
        Check(true, "native ordered event kernel comparison");
        stage = "read-only state capture";
        var beforeNative = NativeInventory();
        var first = Capture("initial");
        var adventureState = first.Snapshot.Entities.Single(x => x.Kind == EntityKind.Adventure);
        Check(adventureState.Fields["role/money"].AsInt32() == (int)RoleTable.Instance.Money &&
            adventureState.Fields["map/root"].AsReference() != 0 &&
            first.Snapshot.Entities.Any(x => x.Definition == "native:MapNode" && x.Fields.ContainsKey("children")) &&
            adventureState.Fields["account/enabledPacks/count"].AsInt32() == Singleton<GameRuntimeData>.Instance.UseCardPack.Count,
            "native adventure graph resources and packs");
        Check(first.Snapshot.Entities.Any(x => x.Definition == "native:ScriptExecutor") && first.Snapshot.Entities.Any(x => x.Definition == "native:Closure"), "native executor and closure state");
        var second = BattleCaptureRuntime.Capture();
        var differences = SnapshotDiff.Compare(first.Snapshot, second.Snapshot);
        details["consecutiveDifferences"] = differences;
        Check(beforeNative == NativeInventory() && differences.Count == 0 && first.Snapshot.Execution.Matches(second.Snapshot.Execution), "read-only consecutive native captures");
        var draw = first.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards;
        var configs = FightCardManager.Instance.cardList.ToArray();
        Check(draw.Count == configs.Length && draw.Select(id => first.Snapshot.Entities.Single(x => x.Id == id).Fields["vars/InstanceID"].AsText()).SequenceEqual(configs.Select(x => x.InstanceID)), "physical card identity and draw order");
        var skill = UnityEngine.Object.FindObjectsByType<SkillItem>(FindObjectsSortMode.None).Single(x => x.gameObject.activeInHierarchy && x.dataConfig.data["Id"] == "careercard_1");
        var initialProjection = first.DeckRetrieval();
        details["retrievalProgramAssertions"] = RetrievalProgramScenario.Verify(first.Snapshot);
        var retrievalMachine = StartNativeRetrieval(first.Snapshot);
        Check(retrievalMachine.Advance(100).Kind == RuleAdvanceKind.AwaitingSelection, "native retrieval program suspends at its paid choice");
        var expected = initialProjection.BeginScript();
        Check(expected.Prompt != null && skill.TryUse(), "retrieval native preconditions");
        skill.TrueUse();
        yield return Until(() => UIManager.Instance.GetUI<DeckUI>("DeckUI") != null, "native retrieval choice");
        var pending = Capture("selection");
        details["selectionDifferences"] = expected.State.Differences(pending.DeckRetrieval());
        Check(pending.Snapshot.Frames.Count == 1 && pending.Snapshot.Frames[0].Prompt!.Candidates.SequenceEqual(draw)
            && expected.State.Differences(pending.DeckRetrieval()).Count == 0, "native retrieval selection frame");
        UIManager.Instance.GetUI<DeckUI>("DeckUI").Close();
        yield return Stable();
        var cancelled = Capture("cancelled");
        retrievalMachine = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(retrievalMachine.Snapshot())), new[] { NativeRetrievalProgram.Program }, NativeRetrievalProgram.Primitives);
        retrievalMachine.Resume(retrievalMachine.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>());
        Check(retrievalMachine.Advance(100).Kind == RuleAdvanceKind.Completed &&
            retrievalMachine.Snapshot().Entities.Single(x => x.Kind == EntityKind.Adventure).Fields[NativeRetrievalProgram.Cooldown].AsInt32() == RoleTable.Instance.SkillTime["careercard_1"],
            "restored retrieval program matches native cancellation");
        Check(expected.State.Resume(expected.Prompt!, SelectionEndReason.UserCancelled, null).Differences(cancelled.DeckRetrieval()).Count == 0,
            "native retrieval cancellation projection");
        yield return new WaitForSecondsRealtime(.2f);
        var repeat = cancelled.DeckRetrieval().BeginScript();
        retrievalMachine = StartNativeRetrieval(cancelled.Snapshot);
        if (retrievalMachine.Advance(100).Kind != RuleAdvanceKind.AwaitingSelection) throw new InvalidOperationException("Retrieval rule did not suspend.");
        skill.TrueUse();
        yield return Until(() => UIManager.Instance.GetUI<DeckUI>("DeckUI") != null, "second native choice");
        var deck = UIManager.Instance.GetUI<DeckUI>("DeckUI");
        var selected = deck.GetComponentsInChildren<DisplayCard>().First(x => x.dataConfig != null && x.gameObject.activeInHierarchy);
        var physical = selected.dataConfig;
        var selectedId = cancelled.Snapshot.Entities.Single(x => x.Kind == EntityKind.Card && x.Fields.TryGetValue("vars/InstanceID", out var value) && value.AsText() == physical.InstanceID).Id;
        retrievalMachine.Resume(retrievalMachine.PendingChoice!.Id, SelectionEndReason.Confirmed, new[] { selectedId });
        Check(retrievalMachine.Advance(100).Kind == RuleAdvanceKind.Completed && retrievalMachine.Snapshot().Zones.Single(x => x.Kind == CardZoneKind.PendingCreation).Cards.Contains(selectedId),
            "confirmed retrieval program leaves explicit creation work");
        selected.GetComponentInParent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
        yield return Until(() => FightUI.cardItemList.Any(x => ReferenceEquals(x.dataConfig, physical)), "retrieved instance reaches hand");
        yield return Stable();
        var confirmed = Capture("confirmed");
        var confirmationDiff = repeat.State.Resume(repeat.Prompt!, SelectionEndReason.Confirmed, selectedId).ProjectCreationDrain().Differences(confirmed.DeckRetrieval());
        details["confirmationDifferences"] = confirmationDiff;
        Check(confirmationDiff.Count == 0 && FightUI.cardItemList.Any(x => ReferenceEquals(x.dataConfig, physical)) && !FightCardManager.Instance.cardList.Any(x => ReferenceEquals(x, physical)),
            "native retrieval confirmation projection");
        var requested = FightCardManager.Instance.cardList.First();
        var requestBefore = BattleCaptureRuntime.Capture().Snapshot;
        var requestPlayer = requestBefore.Entities.Single(x => x.Kind == EntityKind.Battle).Fields["localPlayer"].AsReference();
        var requestBattle = requestBefore.Entities.Single(x => x.Kind == EntityKind.Battle).Id;
        var requestId = CardId(requestBefore, requested.InstanceID);
        var predictedRequest = requestBefore.Fork();
        NativeRetrievalProgram.Primitives["native.cards.get-from-deck"](predictedRequest,
            new[] { StateValue.Reference(requestBattle), StateValue.Reference(requestPlayer), StateValue.References(new[] { requestId }) });
        ((ScriptExecutor)skill.dataConfig.scriptExecutor).GetCardFromDeck(requested);
        var requestedNative = BattleCaptureRuntime.Capture().Snapshot;
        Check(new[] { CardZoneKind.Draw, CardZoneKind.Discard, CardZoneKind.Hand, CardZoneKind.PendingCreation }.All(kind =>
            predictedRequest.Zones.Single(x => x.Kind == kind).Cards.SequenceEqual(requestedNative.Zones.Single(x => x.Kind == kind).Cards)),
            "retrieval request matches native zones before asynchronous creation");
        yield return Until(() => FightUI.cardItemList.Any(x => ReferenceEquals(x.dataConfig, requested)), "direct retrieval request drains");
        yield return Stable();
        yield return CoverageFixtures();
        stage = "manual capture page";
        var module = AuraToolModuleHost.Catalog.VisibleModules.Single(x => x.Descriptor.ModuleId == AuraToolModuleIds.BattleCapture);
        var settingsPage = module.CreateSettingsPage()!;
        settingsPage.Build(new AuraToolSettingsPageContext(UIManager.Instance.canvasTf)); settingsPage.Activate();
        yield return null;
        var page = GameObject.Find("AuraTools.BattleCapture");
        Check(page != null, "capture page is visible");
        var previousCount = Directory.GetFiles(BattleCaptureExport.DirectoryPath, "*.aurabattle.json").Length;
        var exportButton = page!.GetComponentsInChildren<Button>().Single(button => button.name == "ExportBattleState");
        exportButton.onClick.Invoke();
        Check(Directory.GetFiles(BattleCaptureExport.DirectoryPath, "*.aurabattle.json").Length == previousCount + 1, "battle capture page opens and exports");
        var rulesBefore = Directory.Exists(BattleRulesExport.DirectoryPath) ? Directory.GetFiles(BattleRulesExport.DirectoryPath, "*.aurarules").Length : 0;
        page.GetComponentsInChildren<Button>().Single(button => button.name == "ExportBattleRules").onClick.Invoke();
        Check(Directory.GetFiles(BattleRulesExport.DirectoryPath, "*.aurarules").Length == rulesBefore + 1, "rule catalogue page exports a candidate archive");
        yield return new WaitForEndOfFrame();
        CapturePage(page.GetComponentInParent<Canvas>().rootCanvas);
        page.transform.Find("Window/Header").GetChild(0).GetComponent<Button>().onClick.Invoke();
        yield return null;
        settingsPage.Deactivate(); settingsPage.Dispose();
        var reopened = module.CreateSettingsPage()!;
        reopened.Build(new AuraToolSettingsPageContext(UIManager.Instance.canvasTf)); reopened.Activate();
        yield return null;
        Check(GameObject.Find("AuraTools.BattleCapture").GetComponentsInChildren<Button>().Any(x => x.name == "ExportBattleState"), "capture page reopens");
        GameObject.Find("AuraTools.BattleCapture").transform.Find("Window/Header").GetChild(0).GetComponent<Button>().onClick.Invoke();
        yield return null;
        reopened.Deactivate(); reopened.Dispose();
        var battleIdentity = first.Snapshot.Execution.BattleId;
        yield return ExitCurrentBattle();
        yield return Battle();
        var nextBattle = Capture("next-battle");
        Check(nextBattle.Snapshot.Execution.BattleId != battleIdentity && nextBattle.Snapshot.Execution.RunId == first.Snapshot.Execution.RunId, "next battle has a fresh execution identity");
        var currentOrder = nextBattle.Snapshot.Entities.Single(x => x.Kind == EntityKind.Battle).Fields["statusOrder"].AsReferences();
        Check(currentOrder.All(id => !nextBattle.Snapshot.Entities.Single(x => x.Id == id).Fields["unit/destroyed"].AsBoolean()), "active battle roster is separate from retained destroyed unit references");
        Finish(null);
    }

    private IEnumerator CoverageFixtures()
    {
        stage = "controlled state coverage fixtures";
        var save = GameSaveManager.GetNowSave();
        var oldTags = save.HardTags.ToArray();
        var hadPrice = save.GameVars.TryGetValue("PriceMul", out var oldPrice);
        var hardId = Singleton<GameConfigManager>.Instance.GetTable(DataType.Hard).Getlines().First()["Id"];
        save.HardTags.Clear(); save.HardTags.Add(new DataConfig(hardId, DataType.Hard)); save.HardTags.Add(new DataConfig(hardId, DataType.Hard));
        save.GameVars["PriceMul"] = "1.125";
        FightPlayer.Instance.Status.AddBuff("buff_resilient", 3);
        yield return null;
        var difficulty = Capture("difficulty-buff-fixture");
        var adventure = difficulty.Snapshot.Entities.Single(x => x.Kind == EntityKind.Adventure);
        var tags = adventure.Fields["hardTags"].AsReferences();
        Check(tags.Count == 2 && tags[0] != tags[1] && adventure.Fields["save/gameVars/PriceMul"].AsText() == "1.125", "difficulty instances and game variables");
        Check(difficulty.Snapshot.Entities.Any(x => x.Kind == EntityKind.Buff && x.Fields.TryGetValue("BuffId", out var id) && id.AsText() == "buff_resilient" && x.Fields["level"].AsInt32() == 3), "native buff counters are captured");
        save.HardTags.Clear(); foreach (var tag in oldTags) save.HardTags.Add(tag);
        if (hadPrice) save.GameVars["PriceMul"] = oldPrice!; else save.GameVars.Remove("PriceMul");
        var created = Enumerable.Range(0, 1200).Select(_ => new DataConfig("card_1", DataType.Card)).ToArray();
        foreach (var card in created) FightCardManager.Instance.cardList.Add(card);
        var large = Capture("generated-card-fixture");
        var capturedDraw = large.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards;
        Check(capturedDraw.Count == FightCardManager.Instance.cardList.Count && capturedDraw.Distinct().Count() == capturedDraw.Count && capturedDraw.Count >= 1200,
            "generated cards retained without truncation");
        details["controlledLargeState"] = new { cards = capturedDraw.Count, entities = large.Snapshot.Entities.Count, bytes = Convert.FromBase64String(large.Document.SnapshotBase64).Length,
            large.Document.CaptureMilliseconds, naturalDistribution = false, includesSearch = false };
        foreach (var card in created) FightCardManager.Instance.cardList.Remove(card);
    }

    private void CapturePage(Canvas canvas)
    {
        var mode = canvas.renderMode; var worldCamera = canvas.worldCamera; var plane = canvas.planeDistance;
        var source = worldCamera != null ? worldCamera : Camera.main;
        var host = new GameObject("AuraBattleProbe.CaptureCamera"); var camera = host.AddComponent<Camera>();
        if (source != null) { camera.CopyFrom(source); camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation); }
        else { camera.orthographic = true; camera.orthographicSize = Screen.height * .5f; camera.transform.position = new Vector3(0, 0, -10); }
        camera.enabled = false; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black; camera.rect = new Rect(0, 0, 1, 1);
        foreach (var item in canvas.GetComponentsInChildren<Transform>(true)) camera.cullingMask |= 1 << item.gameObject.layer;
        var target = new RenderTexture(Screen.width, Screen.height, 24); target.Create(); var previous = RenderTexture.active;
        Texture2D? image = null;
        try
        {
            canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera;
            canvas.planeDistance = Mathf.Max(camera.nearClipPlane + 1, Mathf.Min(plane, camera.farClipPlane - 1)); Canvas.ForceUpdateCanvases();
            RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
            RenderTexture.active = target; image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); image.Apply();
            Check(image.GetPixels32().Count(x => x.r > 90 || x.g > 90 || x.b > 90) > 1000, "capture page has rendered pixels");
            File.WriteAllBytes(Path.Combine(Output, "capture-page.png"), image.EncodeToPNG());
        }
        finally
        {
            canvas.renderMode = mode; canvas.worldCamera = worldCamera; canvas.planeDistance = plane; Canvas.ForceUpdateCanvases();
            RenderTexture.active = previous; if (image != null) Destroy(image); target.Release(); Destroy(target); Destroy(host);
        }
    }

    private BattleCaptureResult Capture(string label)
        => WriteCapture(label, BattleCaptureRuntime.Capture());

    private BattleCaptureResult WriteCapture(string label, BattleCaptureResult capture)
    {
        var export = BattleCaptureExport.Write(capture);
        var document = JsonConvert.DeserializeObject<BattleCaptureDocument>(File.ReadAllText(export))!;
        var decoded = BattleCaptureExport.Verify(document);
        if (SnapshotDiff.Compare(capture.Snapshot, decoded).Count != 0) throw new InvalidOperationException("Export round trip changed state.");
        File.Copy(export, Path.Combine(Output, label + ".aurabattle.json"));
        details[label] = new { capture.Document.CaptureMilliseconds, entities = capture.Snapshot.Entities.Count, gaps = capture.Document.Gaps.Count,
            definitions = capture.Document.Definitions.Count, randomStreams = capture.Snapshot.RandomStreams.Count, aliases = capture.Snapshot.RandomAliases };
        if (!checks.Contains("diagnostic export integrity")) Check(!document.TrainingEligible && document.Blobs.Count > 0, "diagnostic export integrity");
        if (!checks.Contains("missing random pool is rejected"))
        {
            document.Blobs.Clear();
            var rejected = false;
            try { BattleCaptureExport.Verify(document); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "missing random pool is rejected");
        }
        return capture;
    }

    private IEnumerator Bootstrap(string careerId = "career_1", IReadOnlyList<string>? permanentDeck = null)
    {
        var achievements = AchievementRuntimeService.Instance;
        foreach (var name in new[] { "userStatsReceivedCallback", "userStatsStoredCallback", "userAchievementStoredCallback" })
        {
            var field = achievements.GetType().GetField(name, All); (field?.GetValue(achievements) as IDisposable)?.Dispose(); field?.SetValue(achievements, null);
        }
        achievements.GetType().GetField("steamStatsReady", All)?.SetValue(achievements, false);
        achievements.GetType().GetField("steamStatsRequested", All)?.SetValue(achievements, true);
        GameApp.STEAMBUILD = false; GameApp.OFFLINE = true; GameApp.Instance.ChangeTransportToKCP();
        // Explicit scenario setup replaces accidental dependence on the user's
        // play count/unlocks. This does not certify acquisition or eligibility.
        var account = Singleton<GameRuntimeData>.Instance;
        account.playCount = 1; account.UnLockDataConfigs.Add(careerId);
        details["controlledAccountSeed"] = new { playCount = 1, unlockedCareer = careerId, source = "empty-profile" };
        UIManager.Instance.GetUI<LanguageUseUI>("LanguageUseUI")?.Close();
        UIManager.Instance.GetUI<MainMenuUI>("MainMenuUI").Close();
        var chooser = UIManager.Instance.ShowUI<ModeChoiceUI>("ModeChoiceUI");
        ModeChoiceUI.beforeSave?.Remove("Normal"); chooser.NormalMode();
        yield return Until(() => PlayerManager.Instance != null && RoleTable.Instance != null && MapManager.Instance != null, "native offline lobby", 40);
        var entry = UIManager.Instance.GetUI<GameEntryUI>("GameEntryUI"); entry.ShowCareer();
        yield return Until(() => entry.showCareers.Any(x => x.dataConfig.data["Id"] == careerId), "native career choice");
        entry.ShowDetail(entry.showCareers.First(x => x.dataConfig.data["Id"] == careerId), "职业选择", true);
        yield return Until(() => RoleTable.Instance.Career?.data["Id"] == careerId, "selected career");
        GameSaveManager.GetNowSave().isCheat = true; RoleTable.Instance.IsStarted = true;
        RoleTable.Instance.cardList.Clear();
        foreach (var card in permanentDeck ?? OrdinaryReleaseFixture.Resolve(OrdinaryReleaseFixture.BaselineLevel).PermanentDeck)
            RoleTable.Instance.cardList.Add(new DataConfig(card, DataType.Card));
        entry.SetReady(true, PlayerManager.Instance.PlayerId); entry.StartGame();
        yield return Until(() => FightManager.Instance != null && UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") != null, "native adventure map", 45);
        level = Singleton<GameConfigManager>.Instance.GetTable(DataType.Level).Getlines().First(x => !x["Id"].StartsWith("*"))["Id"];
    }
    private IEnumerator Battle()
    {
        yield return AdventureMapReady();
        // This controlled fixture chooses its encounter directly. Match the
        // native map caller's UI teardown before issuing the battle command.
        UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI").Close();
        yield return Until(() => UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") == null, "map window closed before encounter");
        FightManager.Instance.ReadyToInit(level);
        yield return Until(() => FightManager.Instance.fightType == FightType.Player && FightPlayer.Instance?.Status != null && CardItem.canUse, "native player turn", 50);
        yield return Stable();
    }
    private IEnumerator Stable()
    {
        yield return Until(() => UIManager.Instance.GetUI<DeckUI>("DeckUI") == null && UIManager.Instance.GetUI<FightUI>("FightUI")?.createCardQueue.Count == 0, "stable interaction");
        yield return new WaitForSecondsRealtime(.5f);
        yield return Until(() => UIManager.Instance.GetUI<DeckUI>("DeckUI") == null && UIManager.Instance.GetUI<FightUI>("FightUI")?.createCardQueue.Count == 0 && !FightUI.InIEn, "native queues drained");
        if (Kind == "action" && details.ContainsKey("fontWarmupCompleted")) yield return Until(NativeYieldBoundaryAdmissible, "native finite presentation completion", 30);
    }
    private static bool NativeYieldBoundaryAdmissible()
    {
        var fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var queues = (Array)typeof(Cysharp.Threading.Tasks.PlayerLoopHelper).GetField("yielders", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        foreach (var queue in queues)
        {
            if (queue == null) continue; var type = queue.GetType();
            if ((bool)type.GetField("dequing", fields)!.GetValue(queue)! || (int)type.GetField("waitingListCount", fields)!.GetValue(queue)! != 0) return false;
            var actions = (Array)type.GetField("actionList", fields)!.GetValue(queue)!; var count = (int)type.GetField("actionListCount", fields)!.GetValue(queue)!;
            for (var i = 0; i < count; i++)
            {
                if (actions.GetValue(i) is not Delegate callback) return false;
                if (!NativePresentationRecipes.IsDisplayYield(callback.Method.Module.Assembly.GetName().Name!, callback.Method.DeclaringType!.FullName + "." + callback.Method.Name,
                    callback.Target?.GetType().FullName ?? "", callback.GetInvocationList().Length)) return false;
            }
        }
        return true;
    }
    private IEnumerator Until(Func<bool> condition, string name, float seconds = 20)
    {
        stage = name; var deadline = Time.realtimeSinceStartup + seconds;
        while (!condition())
        {
            if (Time.realtimeSinceStartup > deadline)
            {
                details["timeoutState"] = new { name, fightType = FightManager.Instance?.fightType.ToString(), CardItem.canUse, FightUI.InIEn,
                    fightUi = UIManager.Instance.GetUI<FightUI>("FightUI") != null, mapUi = UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") != null,
                    curtain = UIManager.Instance.GetUI<CurtainTurnUI>("CurtainTurnUI") != null, ink = UIManager.Instance.GetUI<InkTurnUI>("InkTurnUI") != null };
                throw new TimeoutException(name);
            }
            yield return null;
        }
    }
    private IEnumerator AdventureMapReady()
    {
        // Escape schedules TryChange, whose later map command can reset fightType
        // to None. Starting a new battle after a fixed delay races that command.
        yield return Until(() => FightManager.Instance.fightType == FightType.None &&
            UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") is MapSelectUI map && map.gameObject.activeInHierarchy &&
            UIManager.Instance.GetUI<CurtainTurnUI>("CurtainTurnUI") == null && UIManager.Instance.GetUI<InkTurnUI>("InkTurnUI") == null,
            "native adventure transition complete", 40);
    }
    private static string NativeInventory() => JsonConvert.SerializeObject(new
    {
        draw = FightCardManager.Instance.cardList.Select(x => new { x.InstanceID, vars = x.Vars.ToArray() }).ToArray(),
        hand = FightUI.cardItemList.Select(x => x.dataConfig.InstanceID).ToArray(), discard = FightCardManager.Instance.usedCardList.Select(x => x.InstanceID).ToArray(),
        cooldown = RoleTable.Instance.SkillTime.ToArray(), hp = FightPlayer.Instance.Status.CurHp,
        random = JsonUtility.ToJson(UnityEngine.Random.state)
    });
    private static RuleMachine StartNativeRetrieval(BattleSnapshot snapshot)
    {
        var adventure = snapshot.Entities.Single(x => x.Kind == EntityKind.Adventure);
        var battle = snapshot.Entities.Single(x => x.Kind == EntityKind.Battle);
        var skill = snapshot.Entities.Single(x => x.Kind == EntityKind.Card && x.Fields.TryGetValue("definitionId", out var id) && id.AsText() == "careercard_1");
        var player = battle.Fields["localPlayer"].AsReference();
        return RuleMachine.Start(snapshot, new[] { NativeRetrievalProgram.Program }, NativeRetrievalProgram.Program.Id, player,
            new[] { StateValue.Reference(adventure.Id), StateValue.Reference(battle.Id), StateValue.Reference(player), skill.Fields["executor"], StateValue.Boolean(true) },
            "native-retrieval-comparison", NativeRetrievalProgram.Primitives);
    }
    private void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
    private void Finish(string? error)
    {
        if (complete) return; complete = true;
        File.WriteAllText(Path.Combine(Output, "report.json"), JsonConvert.SerializeObject(new { success = error == null, scenario = "battle-" + Kind, trainingEligible = false, checks, details, error }, Formatting.Indented));
        Application.Quit(error == null ? 0 : 1);
    }
}
