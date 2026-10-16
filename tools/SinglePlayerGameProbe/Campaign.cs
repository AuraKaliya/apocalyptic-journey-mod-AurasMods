using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Data.Save;
using Terrias.Dll.Hooks;
using Terrias.Dll.Hooks.Ui;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using UnityEngine;
using UnityEngine.UI;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private readonly List<object> journey = new();
    private IEnumerator Campaign()
    {
        if (Kind.StartsWith("solar", StringComparison.Ordinal))
        {
            yield return Mode();
            if (Kind == "solar-campaign-key")
                RoleTable.Instance.cardList.Add(new DataConfig(TerriasIds.BlazingCrownCollapseCardId, DataType.Card));
        }
        else if (Kind == "normal-campaign") yield return Bootstrap("career_1", keepNativeDeck: true);
        else yield return Bootstrap("career_1", chooser =>
        {
            var save = EndlessSeaRunLauncher.CreateSave(); GameSaveManager.Select(save);
            typeof(EndlessSeaRunLauncher).GetMethod("LaunchSelectedSave", All)!.Invoke(null, new object[] { chooser, save });
        }, true);
        if (Kind == "endless-campaign")
        {
            yield return Until(() => GameObject.Find("TerriasEndlessSeaIntroBoard") != null,
                "native Endless opening theme board", 30);
            var intro = GameObject.Find("TerriasEndlessSeaIntroBoard");
            var theme = intro.GetComponentsInChildren<Button>()
                .First(button => button.name.StartsWith("Theme_", StringComparison.Ordinal) && button.interactable);
            theme.onClick.Invoke();
            yield return Until(() => intro == null, "native Endless theme selection commits", 25);
            Check(GameSaveManager.GetValue<string>(TerriasIds.EndlessSeaStarterDeckAppliedKey) == "1"
                && RoleTable.Instance.cardList.Count == EndlessSeaStarterDeckCatalog.DeckSize,
                "native Endless opening theme commits its declared starter deck");
        }
        details["journey"] = journey;
        details["fixtureConditions"] = "Actual native map selection, events, rewards and settlement. Battle-only HP/mana and a legal attack are controlled to verify route completion, not balance. The key-card branch explicitly seeds its required adventure card.";
        var victories = 0; var claimedMilestone = false; var evacuated = false;
        for (var step = 0; step < 1000; step++)
        {
            stage = "native campaign step " + step;
            if (step % 20 == 0)
                System.IO.File.WriteAllText(System.IO.Path.Combine(Output, "campaign-progress.json"),
                    Newtonsoft.Json.JsonConvert.SerializeObject(new { step, stage, victories, claimedMilestone,
                        level = MapManager.Instance?.Level, journey, details,
                        nativeMapState = new { connected = Mirror.NetworkClient.isConnected,
                            eventWait = MapManager.Instance == null ? null : Read(MapManager.Instance, "eventWait"),
                            eventDone = MapManager.Instance == null ? null : Read(MapManager.Instance, "eventDone"),
                            breakObject = GameApp.Instance.breakObj != null,
                            eventObject = UIManager.Instance.Find("EventUI") != null,
                            shopObject = UIManager.Instance.Find("ShopUI") != null,
                            treeObject = UIManager.Instance.Find("DestinyTreeUI") != null },
                        windows = UnityEngine.Object.FindObjectsByType<UIBase>(FindObjectsSortMode.None)
                            .Where(window => window.gameObject.activeInHierarchy).Select(window => window.GetType().Name).ToArray()
                    }, Newtonsoft.Json.Formatting.Indented));
            var exit = UIManager.Instance.GetUI<GameExitUI>("GameExitUI");
            if (exit != null && exit.gameObject.activeInHierarchy)
            {
                Check(!GameExitUI.loss, "native campaign reaches successful settlement: " + Kind);
                if (Kind == "endless-campaign") Check(claimedMilestone && evacuated,
                    "native Endless route claims its second-floor milestone and evacuates");
                Check(victories > 0, "native campaign wins actual routed battles: " + Kind);
                details["completedBattles"] = victories;
                details["settlementLevel"] = MapManager.Instance?.Level ?? -1;
                GameSaveManager.UpdateRoles(RoleTable.Instance); GameSaveManager.Save();
                Check(SaveInfo.Load(GameSaveManager.GetNowSave().Name) != null,
                    "native campaign settlement state persists to disk: " + Kind);
                yield return Screenshot("campaign-settlement");
                yield break;
            }
            if (Ready())
            {
                var battleId = FightManager.Instance.level;
                for (var round = 0; round < 8 && Ready(); round++)
                {
                    foreach (var enemy in EnemyManager.Instance.enemyList.Where(enemy => enemy != null && enemy.Status.CurHp > 0)) enemy.Status.CurHp = 1;
                    FightPlayer.Instance.Status.MaxHp = 50000; FightPlayer.Instance.Status.CurHp = 50000;
                    var attempts = 0;
                    while (Ready() && EnemyManager.Instance.enemyList.Any(enemy => enemy != null && enemy.Status.CurHp > 0) && attempts++ < 15)
                    {
                        yield return Play("card_1");
                        yield return SettleCampaignAction();
                    }
                    var combat = new { battleId, round, attempts, fight = FightManager.Instance.fightType.ToString(),
                        enemies = EnemyManager.Instance.enemyList.Where(enemy => enemy != null).Select(enemy => new {
                            id = enemy.Status.InstanceId, hp = enemy.Status.CurHp, defend = enemy.Status.Defend,
                            state = enemy.Status.state.ToString(), variables = enemy.Status.dynamicVariables,
                            buffs = enemy.Status.effectList.Select(buff => buff.data["Id"]).ToArray() }).ToArray(),
                        selection = new { FightUI.InIEn, FightUI.SelectType, FightUI.SpecialCount, selected = FightUI.SelectedCard.Count } };
                    details["lastCampaignCombat"] = combat;
                    System.IO.File.WriteAllText(System.IO.Path.Combine(Output, "combat-progress.json"),
                        Newtonsoft.Json.JsonConvert.SerializeObject(combat, Newtonsoft.Json.Formatting.Indented));
                    if (!Ready()) break;
                    UIManager.Instance.GetUI<FightUI>("FightUI").onChangeTurnBtn();
                    yield return Until(() => FightManager.Instance.fightType != FightType.Player, "native campaign enemy turn", 25);
                    yield return Until(() => Ready() || FightManager.Instance.fightType is FightType.Win or FightType.None,
                        "native campaign next turn or victory", 60);
                }
                yield return Until(() => FightManager.Instance.fightType is FightType.Win or FightType.None,
                    "native routed battle victory", 35);
                victories++; journey.Add(new { kind = "native-victory", battleId, victories, level = MapManager.Instance?.Level ?? -1 });
                yield return new WaitForSecondsRealtime(1);
                continue;
            }
            var rewards = UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI");
            if (rewards != null && rewards.gameObject.activeInHierarchy)
            {
                var close = rewards.transform.Find("Window Manager/Close")?.GetComponent<Michsky.MUIP.ButtonManager>();
                if (close != null) close.onClick.Invoke();
                yield return new WaitForSecondsRealtime(.7f); continue;
            }
            var dialogue = UIManager.Instance.GetUI<DialogueUI>("DialogueUI");
            var shop = UnityEngine.Object.FindObjectsByType<ShopUI>(FindObjectsSortMode.None)
                .FirstOrDefault(window => window.gameObject.activeInHierarchy);
            if (shop != null && shop.gameObject.activeInHierarchy)
            {
                shop.transform.Find("ExitButton").GetComponent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
                journey.Add(new { kind = "native-shop-exit", level = MapManager.Instance?.Level ?? -1 });
                yield return new WaitForSecondsRealtime(.7f); continue;
            }
            if (dialogue != null && dialogue.gameObject.activeInHierarchy)
            {
                var choice = dialogue.GetComponentsInChildren<Michsky.MUIP.ButtonManager>()
                    .FirstOrDefault(button => button.gameObject.activeInHierarchy && Read(button, "isInteractable") is not false
                        && button.name.StartsWith("Choice", StringComparison.OrdinalIgnoreCase));
                if (choice != null) choice.onClick.Invoke();
                else dialogue.transform.Find("Content/trigger")?.GetComponent<Button>()?.onClick.Invoke();
                yield return new WaitForSecondsRealtime(.4f); continue;
            }
            var eventUi = UIManager.Instance.GetUI<EventUI>("EventUI");
            if (eventUi != null && eventUi.gameObject.activeInHierarchy)
            {
                var option = eventUi.GetComponentsInChildren<Michsky.MUIP.ButtonManager>()
                    .FirstOrDefault(button => button.gameObject.activeInHierarchy && Read(button, "isInteractable") is not false
                        && button.name.StartsWith("option", StringComparison.OrdinalIgnoreCase));
                if (option != null) option.onClick.Invoke();
                journey.Add(new { kind = "native-event-option", option = option?.name ?? "pending", level = MapManager.Instance?.Level ?? -1 });
                yield return new WaitForSecondsRealtime(.7f); continue;
            }
            var rest = UnityEngine.Object.FindObjectsByType<BreaksUI>(FindObjectsSortMode.None)
                .FirstOrDefault(window => window.gameObject.activeInHierarchy);
            if (rest != null)
            {
                rest.Close();
                journey.Add(new { kind = "native-rest-exit", level = MapManager.Instance?.Level ?? -1 });
                yield return new WaitForSecondsRealtime(.7f); continue;
            }
            var milestone = GameObject.Find("Terrias_EndlessAbyssMilestoneRewardPanel");
            if (milestone != null)
            {
                var option = milestone.transform.Find("Surface/Content/Choice-other-dimension-card")?.GetComponent<Button>();
                if (option == null) option = milestone.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == "Choice-other-dimension-card");
                Check(option != null && option.interactable, "native Endless milestone exposes its available card reward");
                option!.onClick.Invoke(); ButtonWithLabel(milestone, "确定").onClick.Invoke();
                yield return Until(() => !EndlessAbyssMilestoneRewardPanel.IsOpen, "native milestone reward commit", 25);
                claimedMilestone = true; journey.Add(new { kind = "native-milestone-claim", floor = EndlessSeaModeRuntime.CurrentFloor() });
                Check(!EndlessAbyssMilestoneRewardService.CanClaim(EndlessSeaModeRuntime.CurrentFloor()),
                    "native Endless milestone cannot be claimed twice");
                continue;
            }
            var shock = GameObject.Find("Terrias_EndlessAbyssShockPanel");
            if (shock != null)
            {
                var options = shock.GetComponentsInChildren<Button>()
                    .Where(button => button.name.StartsWith("Choice-", StringComparison.Ordinal) && button.interactable)
                    .OrderByDescending(button => button.name == "Choice-increase-gaze")
                    .Take(EndlessAbyssGazeService.RequiredShockChoices()).ToArray();
                foreach (var option in options) option.onClick.Invoke();
                var confirm = ButtonWithLabel(shock, "确定");
                Check(confirm.interactable, "native Endless shock selection satisfies its declared quota");
                confirm.onClick.Invoke();
                yield return Until(() => !EndlessAbyssShockPanel.IsOpen, "native Endless shock commit", 25);
                continue;
            }
            var map = UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI");
            if (map != null && map.gameObject.activeInHierarchy && Read(map, "isCloseing") is not true
                && UIManager.Instance.GetUI<CurtainTurnUI>("CurtainTurnUI") == null)
            {
                if (Kind == "endless-campaign" && EndlessSeaModeRuntime.CurrentFloor() >= 2 && claimedMilestone)
                {
                    EndlessAbyssEvacuationRuntime.RequestFromToolbar();
                    yield return new WaitForSecondsRealtime(.5f);
                    var confirmation = UnityEngine.Object.FindObjectsByType<Michsky.MUIP.ButtonManager>(FindObjectsSortMode.None)
                        .FirstOrDefault(button => button.gameObject.activeInHierarchy && button.GetComponentsInChildren<TMPro.TMP_Text>().Any(text => text.text == "撤离"));
                    Check(confirmation != null, "native Endless evacuation opens its real confirmation control");
                    confirmation!.onClick.Invoke(); evacuated = true;
                    yield return new WaitForSecondsRealtime(1); continue;
                }
                var slots = map.transform.Find("Map/NodeContent");
                var nodes = map.GetNodes();
                // The native finale renders six decorations around two fixed
                // nodes. Its existing data is confirmed without a deck edit.
                if (slots != null && nodes.Length == slots.childCount)
                {
                    foreach (Transform slot in slots)
                    {
                        if (slot.GetComponentsInChildren<MapItem>().Any(item => item.node?.data != null)) continue;
                        var available = map.transform.Find("MapSelect").GetComponentsInChildren<MapItem>()
                            .FirstOrDefault(item => item.node?.data != null && item.gameObject.activeInHierarchy);
                        var target = slot.GetComponent<SwapContentIdentity>() ?? slot.GetComponentInChildren<SwapContentIdentity>();
                        if (available != null && target != null) available.AddToList(target);
                    }
                    map.SetNodes();
                    nodes = map.GetNodes();
                }
                if (nodes.All(node => node.data != null))
                {
                    journey.Add(new { kind = "native-map-confirm", level = MapManager.Instance?.Level ?? -1,
                        nodes = nodes.Select(node => node.data["NodeId"]).ToArray(), floor = Kind == "endless-campaign" ? EndlessSeaModeRuntime.CurrentFloor() : 0 });
                    map.transform.Find("Next").GetComponent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
                    yield return Until(() => map == null || !map.gameObject.activeInHierarchy || Read(map, "isCloseing") is true,
                        "native map accepts route confirmation", 25);
                    yield return new WaitForSecondsRealtime(1); continue;
                }
                details["unfilledMapSlots"] = nodes.Select(node => node.data == null ? "null" : node.data["NodeId"]).ToArray();
            }
            yield return new WaitForSecondsRealtime(.5f);
        }
        details["activeNativeWindows"] = UnityEngine.Object.FindObjectsByType<UIBase>(FindObjectsSortMode.None)
            .Where(window => window.gameObject.activeInHierarchy).Select(window => window.GetType().Name).ToArray();
        throw new InvalidOperationException("Native campaign did not reach its settlement within the bounded route.");
    }

    private IEnumerator SettleCampaignAction()
    {
        var deadline = Time.realtimeSinceStartup + 60;
        while (!Ready() && FightManager.Instance.fightType is not (FightType.Win or FightType.None))
        {
            var fight = UIManager.Instance.GetUI<FightUI>("FightUI");
            if (FightUI.InIEn && fight?.instance != null)
            {
                var item = FightUI.cardItemList.FirstOrDefault(card => card != null && card.enabled
                    && !FightUI.SelectedCard.Contains(card)
                    && !(card.Tags.Contains("Froze") && FightUI.SelectType is "Burn" or "Throw"));
                if (item != null && FightUI.SpecialCount > 0)
                    typeof(CardItem).GetMethod("HandleSelectModeClick", All)!.Invoke(item, new object[] {
                        new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
                        { button = UnityEngine.EventSystems.PointerEventData.InputButton.Left } });
                var confirm = fight.ConfirmButton;
                if (confirm != null && confirm.gameObject.activeInHierarchy)
                    confirm.GetComponent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
                journey.Add(new { kind = "native-combat-selection", type = FightUI.SelectType });
            }
            if (Time.realtimeSinceStartup >= deadline)
            {
                yield return Screenshot("campaign-action-timeout");
                throw new InvalidOperationException("Native action did not settle: selection=" + FightUI.SelectType
                    + ", InIEn=" + FightUI.InIEn + ", required=" + FightUI.SpecialCount);
            }
            yield return new WaitForSecondsRealtime(.2f);
        }
    }

    private IEnumerator SolarLegacySettlement()
    {
        yield return Mode();
        var manager = MapManager.Instance.ModeMapManager as NormalMapManager;
        Check(manager != null, "native Solar legacy fixture owns its normal-map adapter");
        manager!.Level = 30;
        GameSaveManager.SetLevel(30);
        manager.MapItemInit(UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI"));
        yield return Until(() => UIManager.Instance.GetUI<GameExitUI>("GameExitUI") != null,
            "native Solar legacy terminal save settlement", 30);
        Check(!GameExitUI.loss && manager.Level <= 32,
            "native Solar legacy terminal state settles before stale map indices are materialized");
        details["fixtureConditions"] = "An owned prepared save is assigned the supported legacy terminal level, then the original MapItemInit hook is invoked. User saves are not modified.";
    }
}
