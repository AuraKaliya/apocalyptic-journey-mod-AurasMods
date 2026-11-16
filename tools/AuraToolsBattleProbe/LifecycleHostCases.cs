using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator LifecycleHostCase(RuleArchiveCandidate catalogue, IReadOnlyDictionary<string, NativeDamageType> types)
    {
        yield return StateCommandHostCase(catalogue, types);
        stage = "shared host lethal hit and delayed resurrection";
        var enemy = (StatusManager)EnemyManager.Instance.enemyList.First().Status;
        enemy.curHp = 5; enemy.maxHp = 100; enemy.defend = 0;
        enemy.dynamicVariables["liveCount"] = 1; enemy.dynamicVariables["MaxChangeHp"] = 1; enemy.dynamicVariables["thisHP"] = 0;
        enemy.DamageFilter.Clear();
        FightManager.Instance.statusData[enemy.InstanceId] = new StatusDataTransfer(enemy, FightManager.Instance.statusData[enemy.InstanceId].Version);
        yield return Stable();
        var before = Capture("lifecycle-before"); var snapshot = before.Snapshot;
        var owner = snapshot.Entities.Single(e => e.Kind == EntityKind.Unit && e.Fields["unit/InstanceId"].AsText() == enemy.InstanceId).Id;
        var initialFingerprint = SnapshotCodec.SemanticFingerprint(snapshot);
        using var frameTrace = new NativeFrameTrace();
        enemy.Hit(20, "True", "aura-fixture", FightPlayer.Instance.InstanceId);
        yield return Until(() => enemy.curHp > 0 && !enemy.isResurrecting && enemy.state == IStatusManager.State.Default, "native delayed resurrection", 20);
        yield return Stable();
        var after = Capture("lifecycle-after");
        frameTrace.Dispose(); Check(!frameTrace.Overflowed, "complete resurrection frame input trace");
        File.WriteAllText(Path.Combine(Output, "lifecycle-frames.json"), JsonConvert.SerializeObject(frameTrace.Samples, Formatting.Indented));
        RecordWorldTransition("lifecycle", "hit", "lifecycle-before", "lifecycle-after", frameTrace,
            new Newtonsoft.Json.Linq.JObject { ["owner"] = owner, ["amount"] = 20, ["damageType"] = "True", ["sourceDefinition"] = "aura-fixture", ["sourceUnit"] = FightPlayer.Instance.InstanceId });
        yield return EnemyDeathHostCase(catalogue, types);
    }

    private IEnumerator StateCommandHostCase(RuleArchiveCandidate catalogue, IReadOnlyDictionary<string, NativeDamageType> types)
    {
        Check(new Fight.ActionCommand.State().Reliable, "native State command uses reliable action transport");
        var enemy = (StatusManager)EnemyManager.Instance.enemyList.First().Status; 
        foreach (var value in new[] { IStatusManager.State.NoAction, IStatusManager.State.Default })
        {
            stage = "native state command " + value;
            var before = Capture("state-command-before-" + value); var snapshot = before.Snapshot;
            var owner = snapshot.Entities.Single(e => e.Kind == EntityKind.Unit && e.Fields["unit/InstanceId"].AsText() == enemy.InstanceId).Id;
            using var frameTrace = new NativeFrameTrace();
            enemy.ChangeState(value); yield return Stable(); var after = Capture("state-command-after-" + value);
            frameTrace.Dispose(); Check(!frameTrace.Overflowed, "complete state command frame input trace");
            RecordWorldTransition("state-" + value, "state", "state-command-before-" + value, "state-command-after-" + value, frameTrace,
                new Newtonsoft.Json.Linq.JObject { ["owner"] = owner, ["value"] = (long)value });

        }
    }

    private IEnumerator EnemyDeathHostCase(RuleArchiveCandidate catalogue, IReadOnlyDictionary<string, NativeDamageType> types)
    {
        stage = "shared host final enemy death and delayed destruction";
        if (EnemyManager.Instance.enemyList.Count < 2) throw new InvalidOperationException("Final-death fixture needs a surviving enemy to keep the battle open.");
        var enemy = (StatusManager)EnemyManager.Instance.enemyList.First().Status;
        enemy.curHp = 5; enemy.maxHp = 100; enemy.defend = 0; enemy.dynamicVariables["liveCount"] = 0;
        FightManager.Instance.statusData[enemy.InstanceId] = new StatusDataTransfer(enemy, FightManager.Instance.statusData[enemy.InstanceId].Version);
        yield return Stable();
        var before = Capture("enemy-death-before"); var snapshot = before.Snapshot;
        var owner = snapshot.Entities.Single(e => e.Kind == EntityKind.Unit && e.Fields["unit/InstanceId"].AsText() == enemy.InstanceId).Id;
        using var frameTrace = new NativeFrameTrace();
        enemy.Hit(20, "True", "aura-fixture", FightPlayer.Instance.InstanceId);
        yield return Until(() => enemy == null, "native enemy delayed destruction", 30); yield return Stable();
        var after = Capture("enemy-death-after");
        frameTrace.Dispose(); Check(!frameTrace.Overflowed, "complete enemy destruction frame input trace");
        File.WriteAllText(Path.Combine(Output, "enemy-death-frames.json"), JsonConvert.SerializeObject(frameTrace.Samples, Formatting.Indented));
        RecordWorldTransition("enemy-death", "hit", "enemy-death-before", "enemy-death-after", frameTrace,
            new Newtonsoft.Json.Linq.JObject { ["owner"] = owner, ["amount"] = 20, ["damageType"] = "True", ["sourceDefinition"] = "aura-fixture", ["sourceUnit"] = FightPlayer.Instance.InstanceId });

    }
}
