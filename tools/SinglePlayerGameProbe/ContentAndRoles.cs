using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Data.Save;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using UnityEngine;
using Witch;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private IEnumerator Content()
    {
        var inventory = new Dictionary<string, object>();
        foreach (var type in new[] { DataType.Card, DataType.Buff, DataType.Relic, DataType.CardPack, DataType.Career, DataType.RoleData, DataType.Event, DataType.Level, DataType.Map })
        {
            var rows = Singleton<GameConfigManager>.Instance.GetTable(type).Getlines()
                .Where(row => row["Id"].StartsWith("Terrias_", StringComparison.Ordinal) || type == DataType.Event && row["Id"].StartsWith("Sub_solar_memory", StringComparison.Ordinal)).ToArray();
            var visited = new List<string>(); var decoded = new List<string>();
            foreach (var row in rows)
            {
                stage = "native content " + type + ":" + row["Id"];
                var config = new DataConfig(row["Id"], type);
                yield return Until(() => !config.isCompiling, stage + " compilation", 10);
                Check(config.Type == type && config.data["Id"] == row["Id"], "native identity " + type + ":" + row["Id"]);
                if (type == DataType.Card || type == DataType.Buff || type == DataType.Relic)
                {
                    config.scriptExecutor.RunScript("InitScript");
                    if (row.TryGetValue("UseScript", out var use) && !string.IsNullOrWhiteSpace(use))
                        Check(config.scriptExecutor.ScriptDict.ContainsKey("UseScript"), "native use binding " + row["Id"]);
                }
                if (row.TryGetValue("Icon", out var icon) && !string.IsNullOrWhiteSpace(icon))
                {
                    Check(TerriasResourceCache.Load<Sprite>(icon) != null, "native icon decodes " + row["Id"]); decoded.Add(row["Id"]);
                }
                visited.Add(row["Id"]); yield return null;
            }
            inventory[type.ToString()] = new { count = visited.Count, visited, decoded };
            if (type == DataType.Card) Check(visited.Count == 100, "all 100 current Terrias cards load in the native catalog");
            if (type == DataType.Buff) Check(visited.Count == 58, "all 58 current Terrias buffs load in the native catalog");
            if (type == DataType.Relic) Check(visited.Count == 18, "all 18 current Terrias relics load in the native catalog");
            if (type == DataType.CardPack) Check(visited.Count == 6, "all 6 current Terrias packs load in the native catalog");
        }
        details["inventory"] = inventory;
        details["coverage"] = "Native DataConfig construction, initialization, delegate binding and image decode for every delivered content identity; effect combinations belong to battle cases.";
    }
    private IEnumerator Role()
    {
        autoSelect = true;
        var career = "Terrias_" + Kind + "_" + Kind;
        yield return Bootstrap(career);
        yield return Battle();
        Check(PolymorphStateStore.IsEffectiveCombatRoleFor(FightPlayer.Instance.Status, Kind), "native battle uses the selected role: " + Kind);
        foreach (var enemy in EnemyManager.Instance.enemyList.Where(value => value != null))
        { enemy.Status.MaxHp = 10000; enemy.Status.CurHp = 10000; }
        var owner = FightPlayer.Instance.Status;
        if (Kind == "wuna")
        {
            Check(PlayerApi.GetGameVar(TerriasIds.WunaActive) == "1", "Wuna native career initialization registers the passive");
            yield return UseSkill(TerriasIds.WunaWhiteSunPrayerCardId);
            Check(PlayerApi.GetSkillTime(TerriasIds.WunaWhiteSunPrayerCardId) == 5, "Wuna prayer commits the five-turn cooldown");
            Check(FightUI.cardItemList.Any(card => card.dataConfig.data["Id"] == TerriasIds.WunaCoronationTokenCardId), "Wuna prayer grants its coronation card through the native hand");
            owner.AddBuff(TerriasIds.Ember, 40);
            yield return UseSkill("Terrias_wuna_wuna_grave_song");
            Check(PlayerApi.GetSkillTime("Terrias_wuna_wuna_grave_song") == 4, "Wuna grave song commits the four-turn cooldown");
            Check(BuffApi.Level(owner, TerriasIds.Ember) == 0 && BuffApi.Level(owner, TerriasIds.EmberCloak) > 0, "Wuna grave song consumes ember and applies its cloak");
        }
        else if (Kind == "loneer")
        {
            var state = LoneerCombatStateStore.Get(owner);
            Check(state != null && state.Initialized, "Loneer native battle initializes the miracle state");
            yield return UseSkill(TerriasIds.LoneerMorningPrayerSkillCardId);
            Check(PlayerApi.GetSkillTime(TerriasIds.LoneerMorningPrayerSkillCardId) == 2, "Loneer prayer commits its two-turn cooldown");
            Check(LoneerCombatStateStore.Get(owner)?.GuidanceCardId?.Length > 0, "Loneer native choice commits a guidance card");
            details["miracle"] = LoneerCombatStateStore.Get(owner)!;
        }
        else if (Kind == "columbina")
        {
            yield return UseSkill(TerriasIds.ColumbinaEternalTideCardId);
            Check(BuffApi.Level(owner, TerriasIds.GravityRipple) == 20 && PlayerApi.GetSkillTime(TerriasIds.ColumbinaEternalTideCardId) == 3, "Columbina tide grants twenty ripple and the three-turn cooldown");
            var health = EnemyManager.Instance.enemyList.Where(value => value != null).Sum(value => value.Status.CurHp);
            yield return UseSkill(TerriasIds.ColumbinaHomesicknessCardId);
            Check(PlayerApi.GetSkillTime(TerriasIds.ColumbinaHomesicknessCardId) == 7, "Columbina homesickness commits its seven-turn cooldown");
            Check(EnemyManager.Instance.enemyList.Where(value => value != null).Sum(value => value.Status.CurHp) < health, "Columbina homesickness deals native opposing-side damage");
        }
        else
        {
            yield return UseSkill(OlimyaIds.GoldenTouch);
            Check(EnemyManager.Instance.enemyList.Any(enemy => enemy != null && BuffApi.Level(enemy.Status, OlimyaIds.Goldenized) > 0), "Olimya golden touch changes the actual enemy state");
            Check(PlayerApi.GetSkillTime(OlimyaIds.GoldenTouch) == 3, "Olimya golden touch commits its three-turn cooldown");
        }
        yield return Screenshot("role-combat");
        GameSaveManager.UpdateRoles(RoleTable.Instance); GameSaveManager.Save();
        var loaded = SaveInfo.Load(GameSaveManager.GetNowSave().Name);
        Check(loaded.roleTable[RoleTable.Instance.Id].Career.data["Id"] == career, "native disk save reload retains the role: " + Kind);
        yield return ExitBattle();
        yield return Battle();
        Check(PolymorphStateStore.IsEffectiveCombatRoleFor(FightPlayer.Instance.Status, Kind), "next native battle restores the role: " + Kind);
        yield return ExitBattle();
    }
}
