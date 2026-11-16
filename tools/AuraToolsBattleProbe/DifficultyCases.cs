using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Data.Save;
using UnityEngine;
using Witch;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator DifficultyCase()
    {
        var initial = Capture("difficulty-before");
        details["difficultyContractAssertions"] = DifficultyScenario.Verify(initial.Snapshot);
        var inventoryBefore = NativeInventory();
        var catalogue = BattleRulesExport.Capture();
        var catalogueAgain = BattleRulesExport.Capture();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(Output, "effective-catalogue.aurarules"), catalogue.Bytes);
        var candidate = RuleArchive.ReadCandidate(catalogue.Bytes);
        Check(catalogue.Bytes.SequenceEqual(catalogueAgain.Bytes) && NativeInventory() == inventoryBefore && !candidate.TrainingEligible,
            "effective rule catalogue is deterministic read-only and candidate only");
        Check(catalogue.DefinitionCount > 1000 && catalogue.ScriptBindingCount >= 3285 && catalogue.LoweredProgramCount > NativeDifficultyPrograms.Programs.Count,
            "full native catalogue retains unresolved scripts and lowered difficulty programs");
        details["effectiveCatalogue"] = new { catalogue.DefinitionCount, catalogue.ScriptBindingCount, catalogue.LoweredProgramCount, candidate.UniverseHash, bytes = catalogue.Bytes.Length };
        yield return LiteralProgramComparison(initial.Snapshot, candidate);
        var originals = GameSaveManager.GetNowSave().GameVars.ToArray();
        var rows = Singleton<GameConfigManager>.Instance.GetTable(DataType.Hard).Getlines().ToArray();
        var nativeIds = rows.Select(x => x["Id"]).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var mappedIds = NativeDifficultyPrograms.Programs.Where(x => x.Id.EndsWith("/UseScript", StringComparison.Ordinal))
            .Select(x => x.Id.Substring("native:".Length).Split('/')[0]).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Check(nativeIds.SequenceEqual(mappedIds), "all native difficulty UseScript entries are present");
        var differences = new List<string>();
        try
        {
            // Existing values, absent values, integer extremes and decimal formatting.
            // Each native run goes through DataConfig's actual script dispatch.
            foreach (var cultureName in new[] { CultureInfo.CurrentCulture.Name, "fr-FR" }.Distinct())
            {
                var previousCulture = CultureInfo.CurrentCulture;
                try
                {
                    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
                    GameSaveManager.GetNowSave().GameVars.Clear();
                    foreach (var pair in originals) GameSaveManager.GetNowSave().GameVars[pair.Key] = pair.Value;
                    foreach (var key in new[] { "普通", "普通事件", "精英", "建筑" }) GameSaveManager.GetNowSave().GameVars[key] = (-.125f).ToString(CultureInfo.CurrentCulture);
                    GameSaveManager.GetNowSave().GameVars.Remove("ExDeleteDes");
                    GameSaveManager.GetNowSave().GameVars["EXEnemyHp"] = "2147483647";
                    var start = BattleCaptureRuntime.Capture().Snapshot;
                    var adventure = start.Entities.Single(x => x.Kind == EntityKind.Adventure);
                    var order = mappedIds.Select(x => int.Parse(x.Substring(5), CultureInfo.InvariantCulture)).ToArray();
                    var entry = NativeDifficultyPrograms.ComposeUse(order.Concat(order.Reverse()).Concat(new[] { 9, 9, 9, 10, 10, 10 }));
                    var machine = RuleMachine.Start(start, NativeDifficultyPrograms.Programs.Concat(new[] { entry }), entry.Id, adventure.Id,
                        new[] { StateValue.Reference(adventure.Id) }, "native-difficulty-comparison", NativeDifficultyPrograms.Primitives);
                    var result = machine.Advance(4096);
                    if (result.Kind != RuleAdvanceKind.Completed) throw new InvalidOperationException(result.Detail);
                    foreach (var number in order.Concat(order.Reverse()).Concat(new[] { 9, 9, 9, 10, 10, 10 }))
                    {
                        var config = new DataConfig("Hard_" + number, DataType.Hard);
                        config.scriptExecutor.Self = FightPlayer.Instance.Status;
                        config.scriptExecutor.RunScript("UseScript");
                    }
                    yield return null;
                    var expected = machine.Snapshot().Entities.Single(x => x.Id == adventure.Id).Fields;
                    foreach (var pair in GameSaveManager.GetNowSave().GameVars)
                        if (!expected.TryGetValue(NativeDifficultyPrograms.GameVarPrefix + pair.Key, out var value) || value.AsText() != pair.Value)
                            differences.Add(cultureName + "/" + pair.Key + ":" + pair.Value);
                    foreach (var key in expected.Keys.Where(x => x.StartsWith(NativeDifficultyPrograms.GameVarPrefix, StringComparison.Ordinal)))
                        if (!GameSaveManager.GetNowSave().GameVars.ContainsKey(key.Substring(NativeDifficultyPrograms.GameVarPrefix.Length))) differences.Add("missing:" + key);
                }
                finally { CultureInfo.CurrentCulture = previousCulture; }
            }
        }
        finally
        {
            GameSaveManager.GetNowSave().GameVars.Clear();
            foreach (var pair in originals) GameSaveManager.GetNowSave().GameVars[pair.Key] = pair.Value;
        }
        details["difficultyDifferences"] = differences;
        Check(differences.Count == 0, "native difficulty programs match ordered repeated instances and cultures");
        var growthSamples = new List<object>();
        foreach (var difficulty in new[] { 0, 1, 2, 20, 21, 120, 121 })
            for (var layer = 0; layer <= 48; layer++)
            {
                var expected = NativeEnemyGrowth.MapPositive(layer, difficulty);
                var actual = Globals.MapEnemyPositiveFunc(layer, difficulty);
                if (StateValue.Float32(expected).AsFloat32Bits() != StateValue.Float32(actual).AsFloat32Bits())
                    throw new InvalidOperationException("Native map growth differs at " + layer + "/" + difficulty);
            }
        Check(true, "343 native map growth values match exact float bits");
        var normal = MapManager.Instance.ModeMapManager;
        var levelField = normal.GetType().GetField("_level", All) ?? throw new InvalidOperationException("Native normal-map level field missing.");
        var originalLevel = levelField.GetValue(normal);
        var enemyDefinition = EnemyManager.Instance.enemyList.First().data["Id"];
        try
        {
            foreach (var layer in new[] { 1, 6, 12, 13, 17, 18, 24, 25, 30 })
            {
                levelField.SetValue(normal, layer);
                GameSaveManager.GetNowSave().GameVars["EXEnemyAtk"] = "30";
                GameSaveManager.GetNowSave().GameVars["EXEnemyHp"] = "20";
                GameSaveManager.GetNowSave().GameVars["HighExHp"] = "100";
                var id = EnemyManager.Instance.AddEnemy(enemyDefinition);
                var enemy = EnemyManager.Instance.enemyList.Single(x => x.InstanceId == id);
                int Read(string field) => int.Parse(enemy.data[field], CultureInfo.InvariantCulture);
                var enemyLevel = enemy.data.TryGetValue("Level", out var printedLevel) && int.TryParse(printedLevel, out var parsed) ? parsed : 0;
                var expected = NativeEnemyGrowth.Compute(Read("Attack"), Read("Defend"), Read("Hp"), Read("ActionCount"),
                    FightManager.Instance.SumOfEnemyPositive, FightManager.Instance.EnemyHp, layer, GameEntryUI.playerCount, 30, 20, 100,
                    Commands.DebugAdjustEnemyGrowthLevelCount(NativeEnemyGrowth.GrowthCount(layer, enemyLevel)),
                    Commands.DebugGetEnemyAttackMultiplier(enemy), Commands.DebugGetEnemyHpMultiplier(enemy));
                growthSamples.Add(new { layer, enemyLevel, expected.Attack, expected.Defence, expected.MaxHp, actualAttack = enemy.Attack, actualDefence = enemy.Defend, actualHp = enemy.MaxHp,
                    printedAttack = Read("Attack"), printedDefence = Read("Defend"), printedHp = Read("Hp"), actions = Read("ActionCount"), players = GameEntryUI.playerCount,
                    positiveBits = StateValue.Float32(FightManager.Instance.SumOfEnemyPositive).AsFloat32Bits(), extraHpBits = StateValue.Float32(FightManager.Instance.EnemyHp).AsFloat32Bits(),
                    growthBits = StateValue.Float32(Commands.DebugAdjustEnemyGrowthLevelCount(NativeEnemyGrowth.GrowthCount(layer, enemyLevel))).AsFloat32Bits(),
                    debugAttackBits = StateValue.Float32(Commands.DebugGetEnemyAttackMultiplier(enemy)).AsFloat32Bits(), debugHpBits = StateValue.Float32(Commands.DebugGetEnemyHpMultiplier(enemy)).AsFloat32Bits() });
                if (expected.Attack != enemy.Attack || expected.Defence != enemy.Defend || expected.MaxHp != enemy.MaxHp || expected.Actions != enemy.MaxActionCount)
                    throw new InvalidOperationException("Native enemy creation differs at layer " + layer);
                yield return null;
            }
        }
        finally
        {
            levelField.SetValue(normal, originalLevel);
            GameSaveManager.GetNowSave().GameVars.Clear();
            foreach (var pair in originals) GameSaveManager.GetNowSave().GameVars[pair.Key] = pair.Value;
            details["nativeEnemyGrowthSamples"] = growthSamples;
            System.IO.File.WriteAllText(System.IO.Path.Combine(Output, "native-growth-golden.json"), Newtonsoft.Json.JsonConvert.SerializeObject(growthSamples, Newtonsoft.Json.Formatting.Indented));
        }
        Check(true, "native enemy creation matches difficulty and layer boundaries");
        Capture("difficulty-restored");
    }
}
