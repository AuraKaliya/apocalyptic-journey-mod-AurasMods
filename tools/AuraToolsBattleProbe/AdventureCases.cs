using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using ButtonManager = Michsky.MUIP.ButtonManager;
using Newtonsoft.Json.Linq;
using UnityEngine.EventSystems;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator AdventureCase()
    {
        yield return Until(() => Singleton<GameConfigManager>.Instance.isFontWarmup, "native font warmup", 180);
        details["fontWarmupCompleted"] = true;
        DisablePointerInput();
        var damage = new Dictionary<string, NativeDamageType>();
        foreach (var name in new[] { "Normal", "True", "Dot", "Heal" })
        {
            var asset = ResourceLoader.Load<CustomDamageType>("Configs/DamageType/" + name);
            damage.Add(name, new NativeDamageType(asset.ignoreDefend, asset.CanUseTough, asset.popUpType));
        }
        details["damageAssets"] = damage;
        var archive = BattleRulesExport.Capture().Bytes;
        File.WriteAllBytes(Path.Combine(Output, "action-catalogue.aurarules"), archive);
        var rules = RuleArchive.ReadCandidate(archive);
        var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
        stage = "select and burn native card";
        ui.Burning("1", "1");
        yield return Until(() => FightUI.InIEn && FightUI.cardItemList.Any(c => c.enabled && !c.Tags.Contains("Froze")), "native burn options");
        var item = FightUI.cardItemList.First(c => c.enabled && !c.Tags.Contains("Froze"));
        var physical = item.dataConfig.InstanceID;
        item.OnRightClick(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left });
        yield return Until(() => FightUI.SelectedCard.Contains(item) && item.enabled, "burn selection view ready");
        DisablePointerInput();
        yield return null;
        yield return null;
        var captured = BattleCaptureRuntime.Capture();
        var admitted = NativeAdventureWorldImport.Import(captured.Snapshot, rules, JObject.FromObject(captured.Document.AsyncInventory!), captured.Document.Blobs);
        Check(NativeCoroutineState.Choices(admitted.Fork()).Count == 1, "isolated burn input is an admissible owned selection");
        var before = WriteCapture("before-burn", captured);
        var selected = before.Snapshot.Entities.Single(e => e.Kind == EntityKind.Card && e.Fields["vars/InstanceID"].AsText() == physical).Id;
        using (var trace = new NativeFrameTrace())
        {
            ui.Yes();
            yield return Until(() => !FightUI.InIEn && CardItem.canUse && item == null, "burn effect drained", 30);
            yield return Stable();
            trace.Dispose();
            var result = Capture("after-burn");
            Check(result.Snapshot.Zones.Single(z => z.Kind == CardZoneKind.Hand).Cards.All(id => id != selected), "confirmed native selection removes the selected card from hand");
            RecordWorldTransition("adventure-burn", "burn-confirm", "before-burn", "after-burn", trace, new JObject { ["card"] = selected });
        }

        stage = "settle native battle";
        var enemies = EnemyManager.Instance.enemyList.ToArray();
        var units = before.Snapshot.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["roster/enemies"].AsReferences();
        Check(units.Count == enemies.Length && units.Count > 0, "fixture encounter has a captured native enemy roster");
        using (var trace = new NativeFrameTrace())
        {
            var hits = new JArray();
            var source = FightPlayer.Instance.InstanceId;
            for (var i = 0; i < enemies.Length; i++)
            {
                var count = enemies.Length - i - 1;
                hits.Add(new JObject { ["phaseIndex"] = trace.Samples.Count, ["unit"] = units[i] });
                ((StatusManager)enemies[i].Status).Hit(200, "Normal", "aura-fixture", FightPlayer.Instance.InstanceId);
                yield return Until(() => EnemyManager.enemyCount == count, "native enemy finalization");
            }
            yield return Until(() => FightManager.Instance.fightType == FightType.None && FightPlayer.Instance == null && UIManager.Instance.GetUI<FightUI>("FightUI") == null &&
                UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI") is BattleRewardsUI panel && MoneyButtons(panel).Any(), "native victory and rewards", 45);
            yield return null;
            trace.Dispose();
            WriteCapture("before-reward", BattleCaptureRuntime.CaptureAdventure());
            RecordWorldTransition("adventure-victory", "fight-win", "after-burn", "before-reward", trace,
                new JObject { ["hits"] = hits, ["damage"] = 200, ["source"] = source });
        }

        stage = "collect native gold reward";
        var rewards = UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI");
        var gold = MoneyButtons(rewards).Single();
        var money = (int)RoleTable.Instance.Money;
        using (var trace = new NativeFrameTrace())
        {
            gold.onClick.Invoke();
            yield return Until(() => gold == null, "native gold reward view drains");
            trace.Dispose();
            WriteCapture("after-reward", BattleCaptureRuntime.CaptureAdventure());
            Check((int)RoleTable.Instance.Money > money && !MoneyButtons(rewards).Any(), "native gold claim writes money and consumes the offered reward");
            RecordWorldTransition("adventure-gold", "reward-money", "before-reward", "after-reward", trace, new JObject());
        }

        stage = "return to map and initialize the next native battle";
        using (var trace = new NativeFrameTrace())
        {
            rewards.transform.Find("Window Manager/Close").GetComponent<ButtonManager>().onClick.Invoke();
            yield return AdventureMapReady();
            WriteCapture("after-reward-close", BattleCaptureRuntime.CaptureAdventure());
            var map = UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI");
            map.Close();
            yield return Until(() => UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") == null, "native map view closes before the observed encounter");
            var encounterAt = trace.Samples.Count;
            using var random = new NativeFightRandomTrace();
            FightManager.Instance.ReadyToInit(level);
            yield return Until(() => FightManager.Instance.fightType == FightType.Player && FightPlayer.Instance?.Status != null && CardItem.canUse,
                "native next player turn", 50);
            yield return Stable();
            var nextUi = UIManager.Instance.GetUI<FightUI>("FightUI");
            var initialRandom = random.RequireState(nextUi);
            trace.Dispose();
            var result = Capture("next-adventure-battle");
            Check(result.Snapshot.Execution.RunId == before.Snapshot.Execution.RunId && result.Snapshot.Execution.BattleId != before.Snapshot.Execution.BattleId, "native next initialization preserves the run and opens a new battle");
            RecordWorldTransition("adventure-next", "reward-close-next", "after-reward", "next-adventure-battle", trace,
                new JObject { ["level"] = level, ["encounterAt"] = encounterAt, ["uiRandomState"] = new JArray(initialRandom) });
        }
    }

    private static IEnumerable<ButtonManager> MoneyButtons(BattleRewardsUI panel) =>
        panel.GetComponentsInChildren<PointUse>(false).Where(item => item.RewardType == "Money")
            .Select(item => item.GetComponent<ButtonManager>());
}
