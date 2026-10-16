using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AuraShared.Core;
using Data.Save;
using Newtonsoft.Json;
using Terrias.Dll.GameApi;
using Terrias.Dll.Contracts;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using Terrias.Dll.Network;
using UnityEngine;
using Witch;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;

namespace SpiritGameProbe;

public static class Entry
{
    [ModInitialize]
    public static void Initialize(ModConfig config)
    {
        const string flag = "-aura-spirit-probe=";
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(value => value.StartsWith(flag, StringComparison.Ordinal));
        if (argument == null) return;
        var output = Path.GetFullPath(argument.Substring(flag.Length));
        Aura.Testing.ProbeEnvironment.Initialize(output);
        var probe = new GameObject("Aura.SpiritAcceptance").AddComponent<Probe>();
        probe.Output = output;
        UnityEngine.Object.DontDestroyOnLoad(probe.gameObject);
    }
}

public sealed class Probe : MonoBehaviour
{
    internal string Output = "";
    private readonly List<string> checks = new();
    private bool complete;
    private float started;
    private string stage = "catalog";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private void Awake() { started = Time.realtimeSinceStartup; Application.runInBackground = true; }
    private void Start() => StartCoroutine(Guard());
    private void Update() { if (!complete && Time.realtimeSinceStartup - started > 420) Finish("Timed out: " + stage); }
    private IEnumerator Guard()
    {
        var stack = new Stack<IEnumerator>(); stack.Push(Run());
        while (!complete && stack.Count > 0)
        {
            object? current;
            try { if (!stack.Peek().MoveNext()) { stack.Pop(); continue; } current = stack.Peek().Current; }
            catch (Exception ex) { Finish(stage + ": " + ex); yield break; }
            if (current is IEnumerator nested) stack.Push(nested); else yield return current;
        }
    }

    private IEnumerator Run()
    {
        yield return Until(() => UIManager.Instance?.GetUI<MainMenuUI>("MainMenuUI") != null
            && AuraGameData.Shared.GameApi.AuraGameDataHostApi.IsNativeCatalogReady, "native catalog", 60);
        var achievements = AchievementRuntimeService.Instance;
        foreach (var name in new[] { "userStatsReceivedCallback", "userStatsStoredCallback", "userAchievementStoredCallback" })
        {
            var field = achievements.GetType().GetField(name, PrivateInstance);
            (field?.GetValue(achievements) as IDisposable)?.Dispose(); field?.SetValue(achievements, null);
        }
        achievements.GetType().GetField("steamStatsReady", PrivateInstance)?.SetValue(achievements, false);
        achievements.GetType().GetField("steamStatsRequested", PrivateInstance)?.SetValue(achievements, true);
        GameApp.STEAMBUILD = false; GameApp.OFFLINE = true;
        GameApp.Instance.ChangeTransportToKCP();
        UIManager.Instance.GetUI<MainMenuUI>("MainMenuUI").Close();
        UIManager.Instance.ShowUI<ModeChoiceUI>("ModeChoiceUI").CreateNewSave("Normal");
        yield return Until(() => PlayerManager.Instance != null && RoleTable.Instance != null && MapManager.Instance != null, "offline lobby", 40);
        var entry = UIManager.Instance.GetUI<GameEntryUI>("GameEntryUI");
        GameEntryUI.career = new DataConfig("career_1", DataType.Career);
        RoleTable.Instance.Career = GameEntryUI.career;
        RoleTable.Instance.IsStarted = true;
        RoleTable.Instance.cardList.Clear();
        for (var i = 0; i < 12; i++) RoleTable.Instance.cardList.Add(new DataConfig(i % 2 == 0 ? "card_1" : "card_2", DataType.Card));
        GameSaveManager.GetNowSave().isCheat = true;

        var eligibility = EnemyCatalogApi.InspectConfiguredProfile("base-game", "enemy_10009", "enemy_10009", "native-acceptance");
        Check(eligibility.Eligible && eligibility.Snapshot != null, "reported Spirit species resolves in the current native catalog");
        var captured = SpiritCollectionApi.RecordCapture(eligibility.Snapshot!, "spirit-probe-capture", 60);
        Check(captured.Success && captured.Instance != null, "capture record commits to the isolated Spirit collection");
        var uid = captured.Instance!.SpiritUid;
        var count = SpiritCollectionApi.Collection().Instances.Count;
        var duplicateCapture = SpiritCollectionApi.RecordCapture(eligibility.Snapshot!, "spirit-probe-capture", 60);
        Check(duplicateCapture.Success && duplicateCapture.Instance?.SpiritUid == uid
            && SpiritCollectionApi.Collection().Instances.Count == count, "capture receipts do not duplicate collection entries");
        Check(SpiritCollectionService.SetDefaultParty(new[] { uid }, uid), "fixture selects its owned Spirit in the default party");
        SpiritCollectionApi.BeginAdventure();
        Check(SpiritCollectionApi.SetActiveForAdventure(uid), "fixture selects its captured Spirit in the current adventure");
        Check(SpiritCollectionApi.CurrentParty().ActiveSpiritUid == uid, "adventure party preserves the selected Spirit identity");
        entry.SetReady(true, PlayerManager.Instance.PlayerId); entry.StartGame();
        yield return Until(() => FightManager.Instance != null && UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") != null, "adventure map", 40);
        var level = Singleton<GameConfigManager>.Instance.GetTable(DataType.Level).Getlines()
            .First(row => !row["Id"].Contains("Terrias") && !row["Id"].StartsWith("*"))["Id"];
        FightManager.Instance.ReadyToInit(level);
        yield return Until(Ready, "first player turn", 45);
        yield return Settle();
        var owner = FightPlayer.Instance.Status;
        var ownerId = owner.InstanceId;
        var permanentDeck = AdventureDeckIdentity();
        Check(SpiritCards().Count() == 1, "battle opening creates exactly one deployment card");
        var deploymentCard = SpiritCards().Single();
        Check(SpiritCardFactory.TryRead(deploymentCard.dataConfig, out var deployment, out _)
            && deployment.SpiritUid == uid, "deployment card carries the selected frozen snapshot");
        Check(deploymentCard.Tags.Contains("Retain") && deploymentCard.Tags.Contains("Burnout"), "Spirit deployment card uses native retain and burnout");
        yield return Play(deploymentCard);
        var active = SpiritStateStore.Active().Single();
        Check(active.Snapshot.SpiritUid == uid && active.OwnerStatusId == ownerId, "summon binds the original Spirit to its owner");
        Check(!string.IsNullOrWhiteSpace(active.Spirit.ExecutionRoutePlayerId), "summoned Spirit has an authoritative execution route");
        Check(RouteCount(active.StatusId) == 1, "native owner map registers the Spirit exactly once");
        Check(WithdrawCards().Count() == 1, "summon creates exactly one withdraw card after local and RPC handling");
        var staleLive = Snapshot(active.Spirit);
        var retiredId = active.StatusId;
        var spiritStatus = active.Spirit.Status;
        spiritStatus.MaxHp = Math.Max(100, spiritStatus.MaxHp);
        spiritStatus.CurHp = 37; spiritStatus.Defend = 11;
        spiritStatus.AddBuff("buff_extraordinary", 5);
        var battle = CompanionBattleStateStore.Find(active.StatusId)!;
        var executable = CompanionIntentResolver.IntentsFor(battle, CompanionIntentTendency.Attack)
            .Concat(CompanionIntentResolver.IntentsFor(battle, CompanionIntentTendency.Defense)).ToArray();
        Check(executable.Length > 0 && executable.All(intent => deployment.EquippedIntentIds.Contains(intent.Id)),
            "native Spirit intent pools contain only equipped abilities");
        battle.Stats.SetCurrentMagic(Math.Min(2, battle.Stats.MaxMagic));
        battle.StartCooldown(deployment.EquippedIntentIds.First(), 2);
        battle.ApplyPassiveState(new Dictionary<string, int> { ["acceptance-counter"] = 3 });
        var expected = ReturnState(active);
        yield return Play(WithdrawCards().Single());
        Check(SpiritStateStore.Active().Count == 0 && CompanionBattleStateStore.Find(retiredId) == null,
            "withdraw removes the live Spirit and its battle state");
        Check(RouteCount(retiredId) == 0 && !FightManager.Instance.statuses.ContainsKey(retiredId),
            "withdraw clears native owner and status registrations");
        Check(SpiritCards().Count() == 1, "native withdraw returns exactly one Spirit card to hand");
        var returned = SpiritCards().Single();
        Check(SpiritCardFactory.TryRead(returned.dataConfig, out var returnedDeployment, out _)
            && returnedDeployment.SpiritUid == uid && returnedDeployment.PayloadHash == deployment.PayloadHash,
            "returned card preserves the frozen deployment identity and integrity");
        Check(SpiritCardFactory.ReadExchangeCount(returned.dataConfig) == 1, "withdraw increments the next summon cost once");
        File.WriteAllText(Path.Combine(Output, "returned-card.json"), JsonConvert.SerializeObject(new
        {
            exchange = SpiritCardFactory.ReadExchangeCount(returned.dataConfig),
            cost = DictionaryUtil.Get(returned.dataConfig.Vars, "TotalExCost"),
            battleState = SpiritCardFactory.ReadBattleState(returned.dataConfig)
        }, Formatting.Indented));
        CheckState(SpiritCardFactory.ReadBattleState(returned.dataConfig), expected, "returned card");
        SpiritSummonService.ApplyNetworkState(staleLive, "SpiritProbe.StaleAfterWithdraw");
        yield return Settle();
        Check(SpiritStateStore.Active().Count == 0, "late live snapshot cannot resurrect a withdrawn Spirit");
        yield return Play(returned);
        Check(FightPlayer.Instance.CurPowerCount == 29, "returned card pays the increased native mana cost");
        active = SpiritStateStore.Active().Single();
        Check(active.Snapshot.SpiritUid == uid && active.ExchangeCount == 1, "returned card summons the same Spirit again");
        CheckState(ReturnState(active), expected, "resummoned Spirit");
        Check(WithdrawCards().Count() == 1, "resummoning grants a fresh withdraw card without duplicates");

        var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
        CombatCardApi.TryDrawPlayerCards(Math.Max(0, ui.CardTopCount - FightUI.cardItemList.Count), "SpiritProbe.FillHand");
        yield return Settle();
        Check(FightUI.cardItemList.Count >= ui.CardTopCount, "fixture reaches the native hand limit");
        const string token = "spirit-probe-withdraw-duplicate";
        var replay = new SpiritCompanionSnapshot
        {
            ProtocolVersion = CompanionAuthorityService.ProjectionProtocolVersion,
            BattleEpoch = CompanionAuthorityService.BattleEpoch, Accepted = true, ReturnedCardOnly = true,
            Token = token, Deployment = active.Snapshot.Clone(), ReturnedDeployment = active.Snapshot.Clone(),
            OwnerStatusId = active.OwnerStatusId, OwnerPlayerId = active.OwnerPlayerId,
            ExecutionRoutePlayerId = active.Spirit.ExecutionRoutePlayerId, StatusId = active.StatusId,
            Generation = active.Generation, ReturnedExchangeCount = 2,
            ReturnedBattleState = ReturnState(active), CardGrantEventId = token + ":withdraw"
        };
        var sender = (TerriasRpcSender)typeof(TerriasRpcAuthorityRuntime)
            .GetMethod("CreateLocalServerSender", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { "SpiritProbe" })!;
        SpiritWithdrawService.ResolveNetworkWithdraw(ownerId, token, sender, replay.ProtocolVersion, replay.BattleEpoch);
        SpiritWithdrawService.ResolveNetworkWithdraw(ownerId, token, sender, replay.ProtocolVersion, replay.BattleEpoch);
        SpiritSummonService.ApplyNetworkState(replay, "SpiritProbe.DuplicateReply");
        yield return Settle();
        Check(SpiritCards().Count() == 0 && SpiritSummonService.HasPendingCardReturns
            && !FightCardManager.Instance.cardList.Any(SpiritCardFactory.IsSpiritCard),
            "full-hand return stays pending without leaking a card into the draw pile");
        var ordinary = FightUI.cardItemList.First(card => DictionaryUtil.Get(card.dataConfig.data, "Id") == "card_2");
        yield return Play(ordinary);
        SpiritSummonService.ApplyNetworkState(replay, "SpiritProbe.DuplicateAfterDelivery");
        yield return Settle();
        Check(SpiritCards().Count() == 1, "full hand and duplicate withdraw messages still return one card");
        Check(!SpiritSummonService.HasPendingCardReturns, "playing a card drains the pending return without advancing the turn");
        Check(SpiritCardFactory.ReadExchangeCount(SpiritCards().Single().dataConfig) == 2, "repeated withdrawal increments cost only once per operation");
        Check(SpiritStateStore.Active().Count == 0, "return-only replies never create a live Spirit");
        yield return Play(SpiritCards().Single());
        active = SpiritStateStore.Active().Single();
        var staleBeforeDeath = Snapshot(active.Spirit);
        retiredId = active.StatusId;
        var nativeBody = active.Spirit.transform.Find("body")?.GetComponent<SpriteRenderer>();
        File.WriteAllText(Path.Combine(Output, "death-presentation.json"), JsonConvert.SerializeObject(new
        {
            nativeBody = nativeBody != null, nativeSprite = nativeBody?.sprite != null,
            nativeDeathVfx = active.Spirit.transform.Find("死亡特效") != null
        }, Formatting.Indented));
        active.Spirit.Status.CurHp = 0;
        Action<SpiritState> failingObserver = _ => throw new InvalidOperationException("acceptance observer failure");
        SpiritStateStore.Retired += failingObserver;
        try { SpiritStateStore.RetireIfDead(active.Spirit.Status, "SpiritProbe.Death"); }
        finally { SpiritStateStore.Retired -= failingObserver; }
        yield return Settle();
        Check(SpiritStateStore.Active().Count == 0 && RouteCount(retiredId) == 0,
            "Spirit death clears active state and native routing");
        Check(!Resources.FindObjectsOfTypeAll<SpiritOtherObj>().Any(actor => actor != null && actor.gameObject.scene.IsValid() && actor.InstanceId == retiredId)
            && !Resources.FindObjectsOfTypeAll<SpriteRenderer>().Any(renderer => renderer != null && renderer.gameObject.scene.IsValid()
                && renderer.gameObject.name == "Terrias_SpiritVisualProxy:" + retiredId),
            "Spirit death releases its actor and visual proxy without native death VFX");
        Check(!FightManager.Instance.statuses.ContainsKey(retiredId)
            && CompanionBattleStateStore.Find(retiredId) == null, "retirement observer failure cannot interrupt final gameplay cleanup");
        SpiritSummonService.ApplyNetworkState(staleBeforeDeath, "SpiritProbe.StaleAfterDeath");
        yield return Settle();
        Check(SpiritStateStore.Active().Count == 0 && SpiritCards().Count() == 0,
            "death and late snapshots do not refund or resurrect a Spirit");
        Check(AdventureDeckIdentity() == permanentDeck, "transient Spirit cards never modify the adventure deck");
        File.WriteAllText(Path.Combine(Output, "returned-state.json"), JsonConvert.SerializeObject(expected, Formatting.Indented));
        File.WriteAllText(Path.Combine(Output, "return-reply.json"), JsonConvert.SerializeObject(replay, Formatting.Indented));
        FightManager.Instance.ChangeUnit(FightType.Escape);
        yield return Until(() => FightManager.Instance.fightType == FightType.None && UIManager.Instance.GetUI<FightUI>("FightUI") == null, "battle cleanup", 40);
        yield return new WaitForSecondsRealtime(1);
        Check(SpiritStateStore.Active().Count == 0 && CompanionBattleStateStore.Snapshot().Count == 0
            && !SpiritSummonService.HasPendingCardReturns,
            "battle end drains active companion state");
        FightManager.Instance.ReadyToInit(level);
        yield return Until(Ready, "next player turn", 45);
        yield return Settle();
        Check(SpiritCards().Count() == 1 && SpiritCardFactory.ReadExchangeCount(SpiritCards().Single().dataConfig) == 0,
            "next battle creates a fresh zero-cost deployment card");
        var fresh = SpiritCardFactory.ReadBattleState(SpiritCards().Single().dataConfig);
        Check(fresh.CurrentHp == fresh.MaxHp && fresh.CurrentDefend == 0, "next battle does not inherit withdrawn battle damage");
        SpiritSummonService.ApplyNetworkState(replay, "SpiritProbe.PreviousBattleReply");
        SpiritSummonService.FlushPendingCardReturns("SpiritProbe.NextBattleFlush");
        yield return Settle();
        Check(SpiritCards().Count() == 1 && SpiritStateStore.Active().Count == 0, "previous-battle replies cannot grant cards in the new battle");
        Finish(null);
    }

    private static IEnumerable<CardItem> SpiritCards() => FightUI.cardItemList.Where(card => card != null && SpiritCardFactory.IsSpiritCard(card.dataConfig));
    private static string AdventureDeckIdentity() => JsonConvert.SerializeObject(RoleTable.Instance.cardList
        .Select(card => new { card.InstanceID, id = DictionaryUtil.Get(card.data, "Id") }));
    private static IEnumerable<CardItem> WithdrawCards() => FightUI.cardItemList.Where(card => card != null
        && DictionaryUtil.Get(card.dataConfig.data, "Id") == TerriasIds.SpiritWithdrawCardId);
    private static int RouteCount(string id) => Singleton<TempDataManager>.Instance.RoleStatusMap.Values.Sum(ids => ids.Count(value => value == id));
    private static SpiritCompanionSnapshot Snapshot(SpiritOtherObj spirit) => (SpiritCompanionSnapshot)typeof(SpiritSummonService)
        .GetMethod("BuildSnapshot", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { spirit })!;
    private static SpiritCardBattleState ReturnState(SpiritState state)
    {
        var status = state.Spirit.Status;
        var result = SpiritCardBattleState.From(CompanionBattleStateStore.Find(state.StatusId));
        result.MaxHp = status.MaxHp; result.CurrentHp = status.CurHp; result.CurrentDefend = status.Defend;
        result.VisibleStatuses = SpiritVisibleStatusService.Capture(state.Spirit).Select(item => item.Clone()).ToList();
        return result;
    }
    private void CheckState(SpiritCardBattleState actual, SpiritCardBattleState expected, string where)
    {
        Check(actual.MaxHp == expected.MaxHp && actual.CurrentHp == expected.CurrentHp && actual.CurrentDefend == expected.CurrentDefend,
            where + " preserves health and shield");
        Check(actual.CurrentMagic == expected.CurrentMagic && actual.TurnIndex == expected.TurnIndex
            && JsonConvert.SerializeObject(actual.ReadyOnTurn) == JsonConvert.SerializeObject(expected.ReadyOnTurn),
            where + " preserves mana and cooldowns");
        Check(actual.PassiveState.TryGetValue("acceptance-counter", out var counter) && counter == 3,
            where + " preserves passive counters");
        Check(actual.VisibleStatuses.Any(value => value.Id == "buff_extraordinary" && value.Stacks == 5),
            where + " preserves live buff stacks");
    }
    private static bool Ready() => FightManager.Instance != null && FightManager.Instance.fightType == FightType.Player
        && FightPlayer.Instance?.Status != null && CardItem.canUse && AuraBattleLifecycleStateRuntime.AcceptsCombatPresentation;
    private IEnumerator Until(Func<bool> ready, string name, float timeout = 20)
    {
        stage = name;
        var deadline = Time.realtimeSinceStartup + timeout;
        while (!ready()) { if (Time.realtimeSinceStartup > deadline) throw new InvalidOperationException("Timeout: " + name); yield return null; }
    }
    private IEnumerator Settle()
    {
        yield return new WaitForSecondsRealtime(.8f);
        yield return Until(() => UIManager.Instance.GetUI<FightUI>("FightUI")?.createCardQueue.Count == 0, "native card queue");
        yield return null;
    }
    private IEnumerator Play(CardItem card)
    {
        yield return Until(Ready, "native Spirit card use");
        FightPlayer.Instance.CurPowerCount = 30;
        ((CommonCardItem)card).TrueUse();
        yield return Settle();
    }
    private void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
    private void Finish(string? error)
    {
        if (complete) return; complete = true;
        File.WriteAllText(Path.Combine(Output, "report.json"), JsonConvert.SerializeObject(new
        {
            success = error == null, checks, stage, error, product = typeof(Terrias.Dll.Entry).Assembly.Location,
            evidence = "Isolated current native host; real deployment/use/withdraw/resummon, host loopback, duplicate receipts, native state and owner maps, death and next battle. Separate remote clients and all management UI screens are not covered."
        }, Formatting.Indented));
        Application.Quit(error == null ? 0 : 1);
    }
}
