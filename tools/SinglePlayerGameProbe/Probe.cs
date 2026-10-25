using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Data.Save;
using Newtonsoft.Json;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public static class Entry
{
    [ModInitialize]
    public static void Initialize(ModConfig config)
    {
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(value => value.StartsWith("-aura-singleplayer-", StringComparison.Ordinal) && value.Contains("="));
        if (argument == null) return;
        var separator = argument.IndexOf('=');
        var kind = argument.Substring("-aura-singleplayer-".Length, separator - "-aura-singleplayer-".Length);
        var output = Path.GetFullPath(argument.Substring(separator + 1));
        Aura.Testing.ProbeEnvironment.Initialize(output);
        var probe = new GameObject("Aura.SinglePlayerAcceptance").AddComponent<Probe>();
        probe.Output = output; probe.Kind = kind;
        UnityEngine.Object.DontDestroyOnLoad(probe.gameObject);
    }
}

public sealed partial class Probe : MonoBehaviour
{
    internal string Output = "", Kind = "";
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private readonly List<string> checks = new();
    private readonly List<string> failures = new();
    private readonly Dictionary<string, object> details = new();
    private bool complete, autoSelect;
    private float started, lastSelect;
    private string stage = "native catalog", level = "";
    private void Awake() { started = Time.realtimeSinceStartup; Application.runInBackground = true; }
    private void Start() => StartCoroutine(Guard());
    private void Update()
    {
        if (!complete && Time.realtimeSinceStartup - started > (Kind.Contains("campaign") ? 1800 : 800)) Finish("Timeout: " + stage);
        if (!autoSelect || Time.realtimeSinceStartup - lastSelect < .6f) return;
        var menu = UIManager.Instance?.GetUI<DeckUI>("DeckUI");
        var card = menu?.GetComponentsInChildren<DisplayCard>().FirstOrDefault(value => value.gameObject.activeInHierarchy);
        var button = card?.GetComponentInParent<Michsky.MUIP.ButtonManager>();
        if (button != null) { lastSelect = Time.realtimeSinceStartup; button.onClick.Invoke(); }
    }
    private IEnumerator Guard()
    {
        var pending = new Stack<IEnumerator>(); pending.Push(Run());
        while (!complete && pending.Count > 0)
        {
            object? current;
            try { if (!pending.Peek().MoveNext()) { pending.Pop(); continue; } current = pending.Peek().Current; }
            catch (Exception error) { Finish(stage + ": " + error); yield break; }
            if (current is IEnumerator nested) pending.Push(nested); else yield return current;
        }
    }
    private IEnumerator Run()
    {
        yield return Until(() => UIManager.Instance?.GetUI<MainMenuUI>("MainMenuUI") != null
            && AuraGameData.Shared.GameApi.AuraGameDataHostApi.IsNativeCatalogReady, "native catalog", 60);
        yield return new WaitForSecondsRealtime(1);
        switch (Kind)
        {
            case "random-role": case "random-role-network": yield return RandomRole(); break;
            case "chosen-partner": case "chosen-both": case "chosen-both-network": case "chosen-mixed-network":
                yield return ChosenMode(); break;
            case "content": yield return Content(); break;
            case "wuna": case "loneer": case "columbina": case "olimya": yield return Role(); break;
            case "replay": yield return Replay(); break;
            case "replay-legacy": yield return ReplayLegacy(); break;
            case "settings": yield return Settings(); break;
            case "tools-runtime": yield return ToolsRuntime(); break;
            case "rewards-feast": yield return RewardsAndFeast(); break;
            case "solar": case "endless": yield return Mode(); break;
            case "solar-bosses": yield return SolarBosses(); break;
            case "starter-matrix": yield return StarterMatrix(); break;
            case "starter-default": yield return StarterDefault(); break;
            case "normal-campaign": case "solar-campaign": case "solar-campaign-key": case "endless-campaign": yield return Campaign(); break;
            case "solar-legacy-settlement": yield return SolarLegacySettlement(); break;
            case "dimensional-mechanics": yield return DimensionalMechanics(); break;
            case "spirit-management": yield return SpiritManagement(); break;
            case "localization": yield return Localization(); break;
            case "localization-solar": yield return LocalizationMode(true); break;
            case "localization-endless": yield return LocalizationMode(false); break;
            default: throw new InvalidOperationException("Unknown single-player probe: " + Kind);
        }
        yield return Screenshot("final");
        Finish(null);
    }
    private IEnumerator Bootstrap(string careerId = "career_1", Action<ModeChoiceUI>? launch = null, bool keepNativeDeck = false)
    {
        stage = "isolated offline adventure";
        var achievements = AchievementRuntimeService.Instance;
        foreach (var name in new[] { "userStatsReceivedCallback", "userStatsStoredCallback", "userAchievementStoredCallback" })
        {
            var field = achievements.GetType().GetField(name, All);
            (field?.GetValue(achievements) as IDisposable)?.Dispose(); field?.SetValue(achievements, null);
        }
        achievements.GetType().GetField("steamStatsReady", All)?.SetValue(achievements, false);
        achievements.GetType().GetField("steamStatsRequested", All)?.SetValue(achievements, true);
        GameApp.STEAMBUILD = false; GameApp.OFFLINE = true; GameApp.Instance.ChangeTransportToKCP();
        UIManager.Instance.GetUI<MainMenuUI>("MainMenuUI")?.Close();
        var chooser = UIManager.Instance.ShowUI<ModeChoiceUI>("ModeChoiceUI");
        if (launch == null)
        {
            // This is a fresh-run fixture. Removing only the in-memory cached
            // candidate makes the native player entry create a new owned save.
            ModeChoiceUI.beforeSave?.Remove("Normal");
            chooser.NormalMode();
        }
        else launch(chooser);
        yield return Until(() => PlayerManager.Instance != null && RoleTable.Instance != null && MapManager.Instance != null, "offline lobby", 40);
        var entry = UIManager.Instance.GetUI<GameEntryUI>("GameEntryUI");
        // ChangeRole is a remote presentation receiver, not the native selector.
        entry.ShowCareer();
        yield return Until(() => entry.showCareers.Any(item => item.dataConfig.data["Id"] == careerId), "native career choice " + careerId);
        var choice = entry.showCareers.First(item => item.dataConfig.data["Id"] == careerId);
        entry.ShowDetail(choice, "职业选择", true);
        yield return Until(() => RoleTable.Instance.Career?.data["Id"] == careerId, "native role selection " + careerId, 20);
        GameSaveManager.GetNowSave().isCheat = true;
        if (!keepNativeDeck)
        {
            RoleTable.Instance.IsStarted = true;
            RoleTable.Instance.cardList.Clear();
            for (var i = 0; i < 12; i++) RoleTable.Instance.cardList.Add(new DataConfig(i % 2 == 0 ? "card_1" : "card_2", DataType.Card));
        }
        entry.SetReady(true, PlayerManager.Instance.PlayerId); entry.StartGame();
        yield return Until(() => FightManager.Instance != null && UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") != null, "adventure map", 45);
        level = Singleton<GameConfigManager>.Instance.GetTable(DataType.Level).Getlines()
            .First(row => !row["Id"].Contains("Terrias") && !row["Id"].StartsWith("*"))["Id"];
        details["latestBootstrap"] = new { expected = careerId, actual = PlayerApi.GetCurrentCareerId(), started = RoleTable.Instance.IsStarted };
        Check(PlayerApi.GetCurrentCareerId() == careerId, "native adventure retains the selected career");
    }
    private IEnumerator Battle(string? id = null)
    {
        FightManager.Instance.ReadyToInit(id ?? level);
        yield return Until(Ready, "native player turn", 50);
        yield return Settle();
    }
    private IEnumerator ExitBattle()
    {
        FightManager.Instance.ChangeUnit(FightType.Escape);
        yield return Until(() => FightManager.Instance.fightType == FightType.None && UIManager.Instance.GetUI<FightUI>("FightUI") == null, "native battle teardown", 40);
        yield return new WaitForSecondsRealtime(1);
        Check(!AuraShared.Core.AuraBattleLifecycleStateRuntime.AcceptsCombatPresentation, "battle teardown closes combat presentation");
    }
    private static bool Ready() => FightManager.Instance != null && FightManager.Instance.fightType == FightType.Player
        && FightPlayer.Instance?.Status != null && CardItem.canUse && AuraShared.Core.AuraBattleLifecycleStateRuntime.AcceptsCombatPresentation;
    private IEnumerator Until(Func<bool> condition, string name, float timeout = 20)
    {
        stage = name; var deadline = Time.realtimeSinceStartup + timeout;
        while (!condition())
        {
            if (Time.realtimeSinceStartup > deadline)
            {
                details["timeoutState"] = new { name, fight=FightManager.Instance?.fightType.ToString(),
                    phase=AuraShared.Core.AuraBattleLifecycleStateRuntime.CurrentPhase.ToString(),
                    canUse=CardItem.canUse, hp=FightPlayer.Instance?.Status?.CurHp,
                    roleDead=RoleTable.Instance?.isDead, hand=FightUI.cardItemList.Count,
                    queue=UIManager.Instance?.GetUI<FightUI>("FightUI")?.createCardQueue.Count,
                    timeScale=Time.timeScale };
                throw new InvalidOperationException("Timeout: " + name);
            }
            yield return null;
        }
    }
    private IEnumerator Settle()
    {
        yield return new WaitForSecondsRealtime(.6f);
        yield return Until(() => UIManager.Instance.GetUI<FightUI>("FightUI") == null
            || UIManager.Instance.GetUI<FightUI>("FightUI").createCardQueue.Count == 0, "card queue drain");
        yield return null;
    }
    private IEnumerator Play(string id, IStatusManager? target = null)
    {
        yield return Until(Ready, "ready to use " + id);
        if (FightUI.cardItemList.Count >= UIManager.Instance.GetUI<FightUI>("FightUI").CardTopCount - 1)
        {
            foreach (var hand in FightUI.cardItemList.ToArray()) hand.InternalThrow(false);
            yield return Settle();
        }
        FightPlayer.Instance.CurPowerCount = 30;
        var config = new DataConfig(id, DataType.Card);
        FightCardManager.Instance.cardList.Add(config); config.scriptExecutor.Self = FightPlayer.Instance.Status;
        ((ScriptExecutor)config.scriptExecutor).GetCardFromDeck(config);
        yield return Until(() => FightUI.cardItemList.Any(card => card.dataConfig.InstanceID == config.InstanceID), "draw " + id);
        if (Kind.Contains("campaign"))
        {
            yield return Settle();
            yield return SettleCampaignAction();
            yield return Until(Ready, "native campaign target selection after draw", 30);
        }
        var view = FightUI.cardItemList.First(card => card.dataConfig.InstanceID == config.InstanceID);
        config.scriptExecutor.Target = target ?? EnemyManager.Instance.enemyList
            .FirstOrDefault(enemy => enemy != null && enemy.Status.CurHp > 0)?.Status;
        if (view is AttackCardItem)
            typeof(AttackCardItem).GetField("hitEnemy", All)!.SetValue(view, config.scriptExecutor.Target);
        view.DataUpdate();
        Check(view.dataConfig.Vars["Usable"] == "1", "native card is usable: " + id);
        ((CommonCardItem)view).TrueUse();
        yield return Settle();
        if (Kind.Contains("campaign")) yield return SettleCampaignAction();
        if (Kind.Contains("campaign") && FightUI.cardItemList.Any(card => card.dataConfig.InstanceID == config.InstanceID))
        {
            details["lastRetainedCard"] = new { id, tags = view.Tags.ToArray(), vars = config.Vars,
                hasUse = Read(view, "hasUse"), fight = FightManager.Instance.fightType.ToString(),
                FightUI.InIEn, FightUI.SelectType, power = FightPlayer.Instance.CurPowerCount,
                target = config.scriptExecutor.Target?.InstanceId, script = config.data["UseScript"],
                lastNativeCard = FightUI.LastCard?.InstanceID, expectedCard = config.InstanceID,
                sameView = FightUI.cardItemList.Any(card => ReferenceEquals(card, view)),
                playerState = FightPlayer.Instance.Status.state.ToString() };
            File.WriteAllText(Path.Combine(Output, "retained-card.json"), JsonConvert.SerializeObject(details["lastRetainedCard"], Formatting.Indented));
            yield return Screenshot("retained-card");
        }
        if (Kind.Contains("campaign"))
            Check(FightUI.LastCard?.InstanceID == config.InstanceID, "native campaign card commits through the original use path: " + id);
        else Check(!FightUI.cardItemList.Any(card => card.dataConfig.InstanceID == config.InstanceID), "native card commits and leaves the hand: " + id);
    }
    private IEnumerator UseSkill(string id)
    {
        yield return Until(Ready, "ready to use native skill " + id);
        var skill = UnityEngine.Object.FindObjectsByType<SkillItem>(FindObjectsSortMode.None)
            .First(item => item.dataConfig != null && item.dataConfig.data["Id"] == id);
        var enemy = EnemyManager.Instance.enemyList.First(item => item != null && item.Status.CurHp > 0);
        // Supply the selected native target as a fixture input. TrueUse owns
        // permission checks, use script, cooldown notification and presentation.
        typeof(SkillItem).GetField("hitEnemy", All)!.SetValue(skill, enemy.Status);
        Check(skill.TryUse(), "native skill control accepts use: " + id);
        skill.TrueUse(); yield return Settle();
        yield return Until(Ready, "native skill settlement " + id, 25);
    }
    private IEnumerator Screenshot(string name)
    {
        var path = Path.Combine(Output, name + ".png");
        yield return new WaitForEndOfFrame();
        var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
            .Where(canvas=>canvas.isRootCanvas && canvas.isActiveAndEnabled).ToArray();
        var saved = canvases.Select(canvas=>(canvas,canvas.renderMode,canvas.worldCamera,canvas.planeDistance)).ToArray();
        var host = new GameObject("SinglePlayerProbe.CaptureCamera");
        var camera = host.AddComponent<Camera>();
        var source = Camera.main;
        if(source!=null){camera.CopyFrom(source);camera.transform.SetPositionAndRotation(source.transform.position,source.transform.rotation);}
        else {camera.orthographic=true;camera.orthographicSize=Screen.height*.5f;camera.transform.position=new Vector3(0,0,-10);}
        camera.enabled=false;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
        camera.rect=new Rect(0,0,1,1);camera.cullingMask=-1;
        var target = new RenderTexture(Screen.width,Screen.height,24);target.Create();
        var previous = RenderTexture.active;
        Texture2D? texture = null;
        try
        {
            foreach(var canvas in canvases.Where(canvas=>canvas.renderMode!=RenderMode.WorldSpace))
            {
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;
                canvas.planeDistance=Mathf.Max(camera.nearClipPlane+1,Mathf.Min(canvas.planeDistance,camera.farClipPlane-1));
            }
            Canvas.ForceUpdateCanvases();
            RenderPipeline.SubmitRenderRequest(camera,new UniversalRenderPipeline.SingleCameraRequest{destination=target});
            RenderTexture.active=target;
            texture=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            texture.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);texture.Apply();
            Check(texture.GetPixels32().Count(pixel=>pixel.r>90||pixel.g>90||pixel.b>90)>1000,"native screenshot contains visible rendered pixels: "+name);
            File.WriteAllBytes(path, texture.EncodeToPNG());
        }
        finally
        {
            foreach(var item in saved){item.canvas.renderMode=item.renderMode;item.canvas.worldCamera=item.worldCamera;item.canvas.planeDistance=item.planeDistance;}
            Canvas.ForceUpdateCanvases();RenderTexture.active=previous;
            if(texture!=null)UnityEngine.Object.Destroy(texture);
            target.Release();UnityEngine.Object.Destroy(target);UnityEngine.Object.Destroy(host);
        }
        Check(File.Exists(path), "native screenshot readback: " + name);
    }
    private void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
    private void Observe(bool condition, string name) { if (condition) checks.Add(name); else failures.Add(name); }
    private static Type Tools(string name) => typeof(AuraToolsExp.Dll.Entry).Assembly.GetType("AuraToolsExp.Dll.Features." + name, true)!;
    private static object? Read(object target, string name)
    {
        var type = target as Type ?? target.GetType(); var instance = target is Type ? null : target;
        return type.GetProperty(name, All)?.GetValue(instance) ?? type.GetField(name, All)?.GetValue(instance);
    }
    private static object? Call(object target, string name, params object?[] values)
    {
        var type = target as Type ?? target.GetType();
        var method = type.GetMethods(All).Single(value => value.Name == name && value.GetParameters().Length == values.Length);
        return method.Invoke(target is Type ? null : target, values);
    }
    private void Finish(string? error)
    {
        if (complete) return; complete = true;
        File.WriteAllText(Path.Combine(Output, "report.json"), JsonConvert.SerializeObject(new
        {
            success = error == null && failures.Count == 0, scenario = Kind, checks, failures, stage, error, details,
            excluded = Kind == "random-role-network" ? new[] { "steam-relay", "physical-input" }
                : new[] { "remote-network", "subjective-balance", "physical-input" },
            evidence = "Isolated native game; the report lists exact production operations and outcomes. Initial fixture state and terminal lifecycle signals are distinguished from player journey coverage."
        }, Formatting.Indented));
        Application.Quit(error == null && failures.Count == 0 ? 0 : 1);
    }
}
