using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using AuraShared.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator OrdinaryReleaseCase(OrdinaryReleaseFixture fixture)
    {
        yield return Until(() => Singleton<GameConfigManager>.Instance.isFontWarmup, "native font warmup", 180);
        DisablePointerInput();
        details["fontWarmupCompleted"] = true;
        details["ordinaryFixtureLevel"] = fixture.Level;
        if (fixture.Variant != null) details["ordinaryFixtureVariant"] = fixture.Variant;
        Check(RoleTable.Instance.cardList.Select(card => card.data["Id"]).SequenceEqual(fixture.PermanentDeck),
            "ordinary fixture has the reviewed permanent deck");
        yield return Stable();
        var damage = new Dictionary<string, NativeDamageType>();
        foreach (var name in new[] { "Normal", "True", "Dot", "Heal" })
        {
            var asset = ResourceLoader.Load<CustomDamageType>("Configs/DamageType/" + name);
            damage.Add(name, new NativeDamageType(asset.ignoreDefend, asset.CanUseTough, asset.popUpType));
        }
        details["damageAssets"] = damage;
        var archive = BattleRulesExport.Capture().Bytes;
        File.WriteAllBytes(Path.Combine(Output, "action-catalogue.aurarules"), archive);
        var initial = Capture("ordinary-start");
        var battle = initial.Snapshot.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        Check(battle.Fields["fight/level"].AsText() == level && battle.Fields["enemy/levelNote"].AsText() == "普通" &&
            EnemyManager.Instance.enemyList.Select(enemy => enemy.dataConfig.data["Id"]).SequenceEqual(fixture.Enemies),
            "ordinary encounter initialized");
        var startRules = RuleArchive.ReadCandidate(archive);
        var admitted = NativeBattleWorldImport.Import(initial.Snapshot, startRules, JObject.FromObject(initial.Document.AsyncInventory!), initial.Document.Blobs);
        Check(admitted.Boundary == DecisionBoundary.Action, "ordinary start admits the ready player decision");
        Check(battle.Fields["lifecycle/playerRoundStartingSubscribers"].AsInt32() == 0, "round lifecycle router has no gameplay subscribers");
        if (!battle.Fields["achievement/retrievalSkillHooksExact"].AsBoolean())
            throw new InvalidOperationException(battle.Fields["achievement/retrievalSkillHookBlocker"].AsText());
        Check(true, "retrieval achievement hooks match native routes");
        var beforeAchievement = Singleton<GameRuntimeData>.Instance.Gain["achievement_witch_skill"];
        var skill = Skill("careercard_1");
        var skillId = battle.Fields["skills"].AsReferences().Single();
        var inputs = new JArray();
        var observations = new JArray();
        using (var clock = new NativeFrameTrace(limit: 32768))
        {
            JObject Input(string op)
            {
                var row = new JObject { ["operation"] = op, ["phaseIndex"] = clock.Samples.Count };
                inputs.Add(row);
                return row;
            }
            void Observe(string label)
            {
                Capture(label);
                observations.Add(new JObject { ["name"] = label, ["phaseIndex"] = clock.Samples.Count });
            }

            stage = "ordinary retrieval";
            Input("skill")["skill"] = skillId;
            skill.TrueUse();
            yield return Choice();
            yield return null;
            Check(beforeAchievement == 0 && Singleton<GameRuntimeData>.Instance.Gain["achievement_witch_skill"] == 1,
                "native retrieval awards skill progress before the choice resolves");
            Observe("ordinary-retrieval-open");
            Input("close-selection");
            UIManager.Instance.GetUI<DeckUI>("DeckUI").Close();
            yield return Stable();
            yield return new WaitForSecondsRealtime(.2f);
            Check(RoleTable.Instance.SkillTime["careercard_1"] == 0 && Singleton<GameRuntimeData>.Instance.Gain["achievement_witch_skill"] == 1,
                "native retrieval cancelled and retried");
            Observe("ordinary-retrieval-cancelled");

            Input("skill")["skill"] = skillId;
            skill.TrueUse();
            yield return Choice();
            var opened = UIManager.Instance.GetUI<DeckUI>("DeckUI");
            var wanted = FightUI.cardItemList.OfType<AttackCardItem>().Any() ? "card_2" : "card_1";
            if (fixture.HasDrawCard && FightCardManager.Instance.cardList.Any(card => card.data["Id"] == OrdinaryReleaseFixture.DrawCard))
                wanted = OrdinaryReleaseFixture.DrawCard;
            var view = opened.GetComponentsInChildren<DisplayCard>().First(card => card.dataConfig != null &&
                card.gameObject.activeInHierarchy && card.dataConfig.data["Id"] == wanted);
            var physical = view.dataConfig;
            Input("choose-card")["card"] = CardId(initial.Snapshot, physical.InstanceID);
            view.GetComponentInParent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
            yield return Until(() => FightUI.cardItemList.Any(card => ReferenceEquals(card.dataConfig, physical)), "ordinary retrieval creates the selected card");
            yield return Stable();
            Check(!FightCardManager.Instance.cardList.Contains(physical) && !skill.TryUse(), "native retrieval reached the same physical card");
            Observe("ordinary-retrieval-confirmed");

            if (fixture.HasDrawCard)
            {
                stage = "ordinary draw and consume";
                var manager = FightCardManager.Instance;
                var item = FightUI.cardItemList.OfType<CommonCardItem>().Single(card =>
                    card.dataConfig.data["Id"] == OrdinaryReleaseFixture.DrawCard);
                var consumed = item.dataConfig;
                var drawn = manager.cardList.Reverse().Take(2).ToArray();
                var expectedDraw = manager.cardList.Take(manager.cardList.Count - 2).ToArray();
                var hand = FightUI.cardItemList.Where(card => card != item).Select(card => card.dataConfig).ToArray();
                var energy = FightPlayer.Instance.CurPowerCount;
                Check(drawn.Length == 2 && manager.FightcardList.Contains(consumed), "native draw starts with two available ordered cards");
                Observe("ordinary-before-draw-card");
                var action = Input("play");
                action["card"] = CardId(initial.Snapshot, consumed.InstanceID);
                action["target"] = battle.Fields["localPlayer"].AsReference();
                item.UseCardDirectly();
                yield return Until(() => item == null && drawn.All(card => FightUI.cardItemList.Any(view => ReferenceEquals(view.dataConfig, card))),
                    "native draw and consume settle", 30);
                yield return Stable();
                Check(FightUI.cardItemList.Select(card => card.dataConfig).SequenceEqual(hand.Concat(drawn)) &&
                    manager.cardList.SequenceEqual(expectedDraw) && FightPlayer.Instance.CurPowerCount == energy,
                    "native draw card adds two ordered physical cards at zero cost");
                Check(!manager.FightcardList.Contains(consumed) && !manager.usedCardList.Contains(consumed) &&
                    RoleTable.Instance.cardList.Contains(consumed), "native consumed card leaves the battle and stays in the permanent deck");
                Observe("ordinary-after-draw-card");
            }

            stage = "complete ordinary encounter with native actions";
            var defenceObserved = false;
            var attackObserved = false;
            var deathObserved = false;
            var evergreenApplied = false;
            var evergreenTicked = false;
            for (var round = 0; round < 12 && EnemyManager.enemyCount > 0; round++)
            {
                var player = FightPlayer.Instance;
                while (EnemyManager.enemyCount > 0 && CardItem.canUse && player.CurPowerCount > 0)
                {
                    var cards = FightUI.cardItemList.Where(card => card != null && card.enabled).ToArray();
                    var attack = cards.OfType<AttackCardItem>().FirstOrDefault();
                    if (fixture.HasEvergreen && !evergreenTicked && attackObserved)
                    {
                        var enemy = EnemyManager.Instance.enemyList.Single().Status;
                        if (enemy.CurHp < enemy.MaxHp || enemy.CurHp <= 18) attack = null;
                    }
                    var defence = cards.OfType<CommonCardItem>().Skip(round == 0 ? 1 : 0).FirstOrDefault();
                    CardItem? chosen = !defenceObserved && defence != null ? defence : (CardItem?)attack ?? defence;
                    if (chosen == null) break;
                    if (chosen is AttackCardItem && !attackObserved) Observe("ordinary-before-targeted-attack");
                    else if (chosen is CommonCardItem && !defenceObserved) Observe("ordinary-before-defence");
                    var row = Input("play");
                    row["card"] = CardId(initial.Snapshot, chosen.dataConfig.InstanceID);
                    if (chosen is AttackCardItem aimed)
                    {
                        var target = EnemyManager.Instance.enemyList.Last().Status;
                        var targetId = initial.Snapshot.Entities.Single(entity => entity.Kind == EntityKind.Unit &&
                            entity.Fields["unit/InstanceId"].AsText() == target.InstanceId).Id;
                        row["target"] = targetId;
                        typeof(AttackCardItem).GetField("hitEnemy", All)!.SetValue(aimed, target);
                        aimed.scriptExecutor.Target = target;
                        aimed.TrueUse();
                    }
                    else
                    {
                        row["target"] = battle.Fields["localPlayer"].AsReference();
                        ((CommonCardItem)chosen).UseCardDirectly();
                    }
                    yield return Until(() => chosen == null || EnemyManager.enemyCount == 0, "ordinary card use completes");
                    if (EnemyManager.enemyCount == 0 || FightManager.Instance.fightType == FightType.None) break;
                    yield return Until(() => CardItem.canUse && !FightUI.InIEn && !UIManager.Instance.GetUI<FightUI>("FightUI").NowAnimation, "ordinary next action");
                    yield return Stable();
                    if (chosen is AttackCardItem && !attackObserved) { attackObserved = true; Observe("ordinary-targeted-attack"); }
                    else if (chosen is CommonCardItem && !defenceObserved) { defenceObserved = true; Observe("ordinary-defence"); }
                    if (!fixture.HasEvergreen && !deathObserved && EnemyManager.enemyCount == 1)
                    {
                        deathObserved = true;
                        Observe("ordinary-first-death");
                    }
                }
                if (EnemyManager.enemyCount == 0 || FightManager.Instance.fightType == FightType.None) break;
                var actor = fixture.HasEvergreen ? EnemyManager.Instance.enemyList.Single() : null;
                var beforeLevel = actor == null ? 0 : EvergreenLevel(actor);
                var beforeHp = actor?.Status.CurHp ?? 0;
                var canObserveTick = actor != null && !evergreenTicked && beforeLevel > 1 &&
                    beforeHp < actor.Status.MaxHp && !PlansEvergreen(actor);
                if (canObserveTick) Observe("ordinary-evergreen-before-tick");
                if (round == 0) Observe("ordinary-before-first-turn-end");
                Input("end-turn");
                FightManager.Instance.TurnEnd();
                yield return Until(() => !CardItem.canUse || FightManager.Instance.fightType != FightType.Player, "ordinary player submits turn");
                yield return Until(() => FightManager.Instance.fightType == FightType.Player && CardItem.canUse &&
                    FightPlayer.Instance != null && FightUI.cardItemList.Count > 0, "ordinary next player round", 35);
                yield return Stable();
                if (round == 0) Observe("ordinary-next-player-turn");
                if (actor != null)
                {
                    var afterLevel = EvergreenLevel(actor);
                    if (!evergreenApplied && beforeLevel == 0 && afterLevel > 0)
                    {
                        evergreenApplied = true;
                        Observe("ordinary-evergreen-applied");
                    }
                    if (canObserveTick)
                    {
                        Check(afterLevel == beforeLevel - 1 && actor.Status.CurHp == Math.Min(actor.Status.MaxHp, beforeHp + beforeLevel),
                            "native evergreen heals before reducing its stack");
                        evergreenTicked = true;
                        Observe("ordinary-evergreen-after-tick");
                    }
                }
            }
            // FightType.None is set before ResetStates completes. Use the same
            // finalized host boundary which BattleCaptureRuntime retains for settlement.
            yield return Until(() => FightManager.Instance.fightType == FightType.None && AuraBattleLifecycleStateRuntime.Current.SessionId == 0 &&
                UIManager.Instance.GetUI<FightUI>("FightUI") is FightUI winningUi &&
                typeof(FightUI).GetField("isWin", All)!.GetValue(winningUi) is true &&
                typeof(FightUI).GetField("ShowReward", All)!.GetValue(winningUi) is true, "ordinary victory before native reward claim", 25);
            clock.Dispose();
            var terminal = Capture("ordinary-terminal");
            Check(terminal.Snapshot.Boundary == DecisionBoundary.BattleSettlement &&
                terminal.Snapshot.Execution.BattleId == initial.Snapshot.Execution.BattleId && attackObserved && defenceObserved &&
                (fixture.HasEvergreen ? evergreenApplied && evergreenTicked : deathObserved) &&
                inputs.Any(row => (string?)row["operation"] == "end-turn") && EnemyManager.enemyCount == 0,
                "native ordinary battle reached victory before rewards");
            foreach (var observation in observations)
            {
                var name = (string)observation["name"]! + ".aurabattle.json";
                observation["sha256"] = OrdinaryCaptureHash(name);
            }
            RecordWorldTransition("ordinary-complete", "ordinary-complete", "ordinary-start", "ordinary-terminal", clock,
                new JObject { ["inputs"] = inputs, ["observations"] = observations });
        }
        stage = "ordinary native escape handback";
        yield return Until(() => UIManager.Instance.GetUI<FightUI>("FightUI") == null &&
            UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI") != null, "native owns rewards after the victory", 45);
        UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI").transform.Find("Window Manager/Close")
            .GetComponent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
        yield return AdventureMapReady();
        yield return Battle();
        DisablePointerInput();
        yield return Stable();
        var second = Capture("ordinary-handback-start");
        Check(second.Snapshot.Execution.RunId == initial.Snapshot.Execution.RunId &&
            second.Snapshot.Execution.BattleId != initial.Snapshot.Execution.BattleId, "ordinary next native encounter has a fresh epoch");
        using var handback = new NativeFrameTrace();
        var fight = UIManager.Instance.GetUI<FightUI>("FightUI");
        fight.Burning("1", "1");
        yield return Until(() => FightUI.InIEn && FightUI.cardItemList.Any(card => card.enabled && !card.Tags.Contains("Froze")), "native hand window opens");
        var offered = FightUI.cardItemList.First(card => card.enabled && !card.Tags.Contains("Froze"));
        var offeredId = CardId(second.Snapshot, offered.dataConfig.InstanceID);
        offered.OnRightClick(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left });
        yield return Until(() => FightUI.SelectedCard.Contains(offered), "native hand window owns the selection");
        DisablePointerInput();
        yield return null;
        yield return null;
        var window = Capture("ordinary-handback-hand-window");
        Check(window.Snapshot.Frames.Any(frame => frame.Program == NativeHandSelectionImport.CapturedProgram),
            "native hand selection is observed before handing control back");
        fight.Yes();
        yield return Until(() => offered == null && !FightUI.InIEn && CardItem.canUse, "native confirms its hand selection", 30);
        yield return Stable();
        var confirmed = Capture("ordinary-handback-hand-confirmed");
        Check(confirmed.Snapshot.Zones.Single(zone => zone.Kind == CardZoneKind.Hand).Cards.All(id => id != offeredId),
            "native hand selection retains control and consumes its selected card");
        yield return ExitCurrentBattle();
        handback.Dispose();
        var escaped = WriteCapture("ordinary-handback-map", BattleCaptureRuntime.CaptureAdventure());
        Check(escaped.Snapshot.Execution.RunId == second.Snapshot.Execution.RunId &&
            UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") != null && UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI") == null,
            "native escape returned control to the map");
        RecordWorldTransition("ordinary-handback", "ordinary-handback", "ordinary-handback-start", "ordinary-handback-map", handback,
            new JObject { ["handWindow"] = OrdinaryCaptureFile("ordinary-handback-hand-window"), ["handConfirmed"] = OrdinaryCaptureFile("ordinary-handback-hand-confirmed"),
                ["handCard"] = offeredId });

        yield return Battle();
        if (fixture.HasEvergreen) yield return OrdinaryEvergreenExpiryCase();
        yield return OrdinaryDefeatCase(fixture);
    }

    private static int EvergreenLevel(Enemy enemy) => enemy.Status.GetBuff(OrdinaryReleaseFixture.Evergreen)?.buffConfig.Level ?? 0;

    private static bool PlansEvergreen(Enemy enemy) => enemy.ActionCards.Any(card =>
        card.dataConfig.data["Id"] == OrdinaryReleaseFixture.EvergreenIntent);

    private IEnumerator OrdinaryEvergreenExpiryCase()
    {
        var enemy = EnemyManager.Instance.enemyList.Single();
        for (var round = 0; round < 3 && PlansEvergreen(enemy); round++)
            yield return EndNativeOrdinaryRound();
        Check(!PlansEvergreen(enemy), "expiry starts with native cooldown withholding evergreen intent");
        var owner = (StatusManager)enemy.Status;
        if (owner.GetBuff(OrdinaryReleaseFixture.Evergreen) is BuffItem existing)
        {
            existing.ClearBuff();
            yield return Until(() => owner.GetBuff(OrdinaryReleaseFixture.Evergreen) == null, "prepare expiry fixture buff");
        }
        // The one-stack state precedes recording. The subsequent heal and clear use the native turn.
        owner.curHp = owner.MaxHp - 2;
        FightManager.Instance.statusData[owner.InstanceId] = new StatusDataTransfer(owner);
        owner.AddBuff(OrdinaryReleaseFixture.Evergreen, 1);
        yield return Stable();
        yield return Until(NativeYieldBoundaryAdmissible, "ordinary evergreen expiry start has a drained yield queue", 30);
        Check(EvergreenLevel(enemy) == 1, "expiry starts with one native evergreen stack");
        Capture("ordinary-evergreen-expiry-start");
        using var clock = new NativeFrameTrace();
        yield return EndNativeOrdinaryRound();
        clock.Dispose();
        Check(owner.GetBuff(OrdinaryReleaseFixture.Evergreen) == null && owner.CurHp == owner.MaxHp - 1,
            "native evergreen heals on its last turn and clears");
        Capture("ordinary-evergreen-expiry-end");
        RecordWorldTransition("ordinary-evergreen-expiry", "ordinary-evergreen-expiry", "ordinary-evergreen-expiry-start",
            "ordinary-evergreen-expiry-end", clock, new JObject
            {
                ["inputs"] = new JArray(new JObject { ["operation"] = "end-turn", ["phaseIndex"] = 0 })
            });
    }

    private IEnumerator EndNativeOrdinaryRound()
    {
        FightManager.Instance.TurnEnd();
        yield return Until(() => !CardItem.canUse || FightManager.Instance.fightType != FightType.Player, "ordinary player submits turn");
        yield return Until(() => FightManager.Instance.fightType == FightType.Player && CardItem.canUse &&
            FightPlayer.Instance != null && FightUI.cardItemList.Count > 0, "ordinary next player round", 35);
        yield return Stable();
    }

    private IEnumerator OrdinaryDefeatCase(OrdinaryReleaseFixture fixture)
    {
        stage = "ordinary defeat fixture";
        var player = (StatusManager)FightPlayer.Instance.Status;
        // Seed a legal low-HP starting boundary. All damage and the loss itself come from native enemy turns.
        player.curHp = 1;
        RoleTable.Instance.san = 1;
        FightManager.Instance.statusData[player.InstanceId] = new StatusDataTransfer(player);
        yield return Stable();
        if (fixture.HasEvergreen)
            yield return Until(NativeYieldBoundaryAdmissible, "ordinary defeat start has a drained yield queue", 30);
        var source = Capture("ordinary-defeat-start");
        Check(source.Snapshot.Entities.Single(entity => entity.Id == source.Snapshot.Entities
            .Single(value => value.Kind == EntityKind.Battle).Fields["localPlayer"].AsReference())
            .Fields["status/curHp"].AsInt32() == 1, "ordinary defeat starts at a low health player decision");
        var inputs = new JArray();
        using var clock = new NativeFrameTrace();
        for (var round = 0; round < 4 && UIManager.Instance.GetUI<GameExitUI>("GameExitUI") == null; round++)
        {
            inputs.Add(new JObject { ["operation"] = "end-turn", ["phaseIndex"] = clock.Samples.Count });
            FightManager.Instance.TurnEnd();
            yield return Until(() => !CardItem.canUse || FightManager.Instance.fightType != FightType.Player, "ordinary defeat submits turn");
            yield return Until(() => UIManager.Instance.GetUI<GameExitUI>("GameExitUI") != null ||
                FightManager.Instance.fightType == FightType.Player && CardItem.canUse, "ordinary defeat advances enemy intents", 40);
            if (UIManager.Instance.GetUI<GameExitUI>("GameExitUI") == null) yield return Stable();
        }
        yield return Until(() => FightManager.Instance.fightType == FightType.None &&
            UIManager.Instance.GetUI<GameExitUI>("GameExitUI") != null && UIManager.Instance.GetUI<FightUI>("FightUI") == null &&
            AuraBattleLifecycleStateRuntime.Current.SessionId == 0, "ordinary defeat finalizes and opens native exit", 30);
        yield return null;
        clock.Dispose();
        var outcome = WriteCapture("ordinary-defeat-exit", BattleCaptureRuntime.CaptureAdventure());
        var role = outcome.Snapshot.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        var terminal = outcome.Snapshot.Entities.Single(entity => entity.Id == role.Fields["adventure/terminal"].AsReference());
        Check(outcome.Snapshot.Execution.RunId == source.Snapshot.Execution.RunId &&
            terminal.Fields["outcome"].AsText() == OutcomeKind.AdventureDefeated.ToString() &&
            UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI") == null, "ordinary enemy turn reaches the native defeat exit");
        RecordWorldTransition("ordinary-defeat", "ordinary-defeat", "ordinary-defeat-start", "ordinary-defeat-exit", clock,
            new JObject { ["inputs"] = inputs });
    }

    private JObject OrdinaryCaptureFile(string label)
    {
        var name = label + ".aurabattle.json";
        return new JObject { ["path"] = name, ["sha256"] = OrdinaryCaptureHash(name) };
    }

    private string OrdinaryCaptureHash(string name)
    {
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(Path.Combine(Output, name)))).Replace("-", "").ToLowerInvariant();
    }
}
