using System;
using System.Collections;
using System.Linq;
using AuraToolsExp.Dll.Config;
using UnityEngine;
using UnityEngine.UI;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private IEnumerator RewardsAndFeast()
    {
        AuraToolsConfigService.MatchExperience.Feast.Enabled = true;
        AuraToolsConfigService.MatchExperience.Feast.MaxBatchCount = 10;
        AuraToolsConfigService.MatchExperience.CardRefresh.Enabled = true;
        AuraToolsConfigService.MatchExperience.MatchRecords.Enabled = true;
        AuraToolsConfigService.MatchExperience.MatchRecords.Statistics.Enabled = true;
        AuraToolsConfigService.SaveMatchExperience();
        yield return Bootstrap();
        var foodId = Singleton<GameConfigManager>.Instance.GetTable(DataType.Food).Getlines().First(row => !row["Id"].StartsWith("*"))["Id"];
        var foodConfig = new DataConfig(foodId, DataType.Food);
        var hpPerFood = int.Parse(foodConfig.data["HPPercent"]) * 2;
        var maximum = RoleTable.Instance.MaxSan;
        var foods = new FoodItem[4];
        for (var index = 0; index < foods.Length; index++)
        {
            var root = new GameObject("Aura.AcceptanceFood." + index, typeof(SpriteRenderer));
            var food = root.AddComponent<FoodItem>();
            food.BaseId = foodId; food.spriteRenderer = root.GetComponent<SpriteRenderer>();
            var control = new GameObject("EatFood", typeof(RectTransform), typeof(Button)); control.transform.SetParent(root.transform);
            food.button = control.GetComponent<Button>(); food.SceneItem = GameApp.Instance.NowBackground;
            foods[index] = food;
        }
        // Native Start initializes each real production component once.
        yield return null; yield return null;
        foods[0].button.onClick.Invoke();
        yield return Until(() => foods.All(food => food == null), "native feast consumes the remaining food components", 25);
        Check(RoleTable.Instance.MaxSan == maximum + hpPerFood * 4, "native feast applies each food effect exactly once");
        checks.Add("native feast consumes the remaining food components");
        yield return Battle();
        var deckBefore = RoleTable.Instance.cardList.Count + RoleTable.Instance.UnCardList.Count;
        foreach (var enemy in EnemyManager.Instance.enemyList.Where(enemy => enemy != null)) enemy.Status.CurHp = 1;
        var count = 0;
        while (EnemyManager.Instance.enemyList.Any(enemy => enemy != null && enemy.Status.CurHp > 0) && count++ < 12)
            yield return Play("card_1");
        yield return Until(() => UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI") != null, "native battle victory reward window", 45);
        Check(FightManager.Instance.fightType == FightType.None || FightManager.Instance.fightType == FightType.Win,
            "native damage completes the battle and reaches victory rewards");
        var rewards = UIManager.Instance.GetUI<BattleRewardsUI>("BattleRewardsUI");
        var existing = rewards.itemList.GetComponentsInChildren<Michsky.MUIP.ButtonManager>().Select(button => button.GetInstanceID()).ToArray();
        rewards.RandomSetCard(); yield return null;
        var cardReward = rewards.itemList.GetComponentsInChildren<Michsky.MUIP.ButtonManager>().First(button => !existing.Contains(button.GetInstanceID()));
        cardReward.onClick.Invoke();
        yield return Until(() => UIManager.Instance.GetUI<CardChoiceUI>("CardChoiceUI") != null, "native reward card choice");
        var choice = UIManager.Instance.GetUI<CardChoiceUI>("CardChoiceUI");
        yield return new WaitForSecondsRealtime(1);
        var before = choice.GetComponentsInChildren<CardChoiceItem>().Select(item => item.GetInstanceID()).ToArray();
        var refresh = choice.GetComponentsInChildren<Michsky.MUIP.ButtonManager>().First(button => button.name == "AuraToolsCardRefreshButton");
        refresh.onClick.Invoke(); yield return new WaitForSecondsRealtime(1);
        var after = choice.GetComponentsInChildren<CardChoiceItem>().ToArray();
        Check(after.Length == 3 && after.All(item => !before.Contains(item.GetInstanceID())), "native reward refresh replaces all three production card choices");
        yield return Until(() => Read(after[0], "canClick") is bool ready && ready, "native refreshed choice becomes selectable");
        after[0].GetComponent<Button>().onClick.Invoke();
        yield return Until(() => RoleTable.Instance.cardList.Count + RoleTable.Instance.UnCardList.Count > deckBefore, "native refreshed reward commits to the adventure deck", 20);
        Check(RoleTable.Instance.cardList.Count + RoleTable.Instance.UnCardList.Count == deckBefore + 1, "native refreshed reward grants exactly one adventure card");
        var ledger = Read(Tools("DamageMeter.AuraToolsDamageMeterRuntime"), "Ledger");
        details["damageLedger"] = ledger!;
        Check(ledger != null, "native damage statistics owns the completed battle ledger");
        yield return Screenshot("native-rewards");
    }
}
