using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using UnityEngine;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator BuffCreationCase()
    {
        stage = "independent BUFF construction and merge";
        var player = (StatusManager)FightPlayer.Instance.Status;
        var existing = player.GetBuff("buff_impregnable") as BuffItem;
        if (existing != null) { existing.ClearBuff(); yield return Until(() => existing == null, "remove fixture starting BUFF"); }
        yield return Stable();
        var exported = BattleRulesExport.Capture(); File.WriteAllBytes(Path.Combine(Output, "buff-creation.aurarules"), exported.Bytes);
        var archive = RuleArchive.ReadCandidate(exported.Bytes);
        var before = Capture("buff-create-before"); var snapshot = before.Snapshot;
        var environment = new NativeBattleEnvironment(snapshot, archive, new Dictionary<string, NativeDamageType>());
        var owner = snapshot.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["localPlayer"].AsReference();
        var restores = 0;
        BattleSnapshot Predict(string label, string operation, params StateValue[] args)
        {
            var source = SnapshotCodec.SemanticFingerprint(snapshot);
            var machine = environment.StartBuff(snapshot, operation, owner, args); var steps = 0;
            while (true)
            {
                var result = machine.Advance(3); steps += result.Instructions;
                if (result.Kind == RuleAdvanceKind.Completed) break;
                if (result.Kind != RuleAdvanceKind.BudgetIncomplete || steps > 50000) throw new InvalidOperationException(result.Kind + ":" + result.Detail);
                machine = environment.RestoreProgram(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot()))); restores++;
            }
            Check(machine.Faults.Count == 0 && SnapshotCodec.SemanticFingerprint(snapshot) == source, "BUFF prediction preserves source and has no swallowed callback fault: " + label);
            var predicted = machine.Snapshot(); File.WriteAllBytes(Path.Combine(Output, "predicted-buff-" + label + ".aubs"), SnapshotCodec.Encode(predicted)); return predicted;
        }
        void Compare(BattleSnapshot predicted, BattleCaptureResult actual, string label)
        {
            var expectedUnit = predicted.Entities.Single(e => e.Id == owner); var actualUnit = actual.Snapshot.Entities.Single(e => e.Id == owner);
            Check(expectedUnit.Fields["status/dynamic/AttackedPercentDamage"].AsFloat32Bits() == actualUnit.Fields["status/dynamic/AttackedPercentDamage"].AsFloat32Bits(), "BUFF dynamic contribution bitwise comparison: " + label);
            var expectedOrder = expectedUnit.Fields["buffs"].AsReferences().Select(id => predicted.Entities.Single(e => e.Id == id).Fields["BuffId"].AsText());
            var actualOrder = actualUnit.Fields["buffs"].AsReferences().Select(id => actual.Snapshot.Entities.Single(e => e.Id == id).Fields["BuffId"].AsText());
            Check(expectedOrder.SequenceEqual(actualOrder) && predicted.Entities.Single(e => e.Id == expectedUnit.Fields["buffBar/dictionary"].AsReference()).Fields["layout"].AsText() ==
                actual.Snapshot.Entities.Single(e => e.Id == actualUnit.Fields["buffBar/dictionary"].AsReference()).Fields["layout"].AsText(), "BUFF dictionary order and reusable slots match: " + label);
        }
        var created = Predict("created", "status-add", StateValue.Reference(owner), StateValue.Text("buff_impregnable"), StateValue.Int32(2));
        player.AddBuff("buff_impregnable", 2);
        var nativeBuff = (BuffItem)player.GetBuff("buff_impregnable"); var actualCreated = Capture("buff-created-immediate");
        Compare(created, actualCreated, "create");
        var modelBuff = created.Entities.Single(e => e.Kind == EntityKind.Buff && e.Fields["BuffId"].AsText() == "buff_impregnable");
        var actualBuff = actualCreated.Snapshot.Entities.Single(e => e.Kind == EntityKind.Buff && e.Fields["BuffId"].AsText() == "buff_impregnable");
        foreach (var key in new[] { "ui/iconPresent", "ui/materialPresent", "ui/glowPresent", "ui/glow", "ui/levelPresent", "ui/levelText", "ui/tooltipAttached", "ui/effectsSubscribed", "ui/sortingPresent" })
            Check(SameValue(modelBuff.Fields[key], actualBuff.Fields[key]), "Shared BUFF host predicts native presentation state: " + key);
        foreach (var key in new[] { "level", "UpperBound", "ReducePerTurn", "ReducePerUse", "ReducePerAttacked" }) Check(modelBuff.Fields[key].AsInt32() == actualBuff.Fields[key].AsInt32(), "Constructed BUFF field matches native: " + key);
        var modelConfig = created.Entities.Single(e => e.Id == modelBuff.Fields["config"].AsReference()); var actualConfig = actualCreated.Snapshot.Entities.Single(e => e.Id == actualBuff.Fields["config"].AsReference());
        var variables = modelConfig.Fields.Where(p => p.Key.StartsWith("vars/", StringComparison.Ordinal) && p.Key != "vars/InstanceID").ToArray();
        Check(variables.Length == actualConfig.Fields.Count(p => p.Key.StartsWith("vars/", StringComparison.Ordinal) && p.Key != "vars/InstanceID") && variables.All(p => p.Value.AsText() == actualConfig.Fields[p.Key].AsText()), "Constructor variables match; fresh opaque GUID identities are compared separately");
        var modelExec = created.Entities.Single(e => e.Id == modelConfig.Fields["executor"].AsReference()); var actualExec = actualCreated.Snapshot.Entities.Single(e => e.Id == actualConfig.Fields["executor"].AsReference());
        Check(modelExec.Fields["Self"].AsReference() == owner && actualExec.Fields["Self"].AsReference() == owner && modelExec.Fields["Target"].AsReference() == actualExec.Fields["Target"].AsReference() &&
            created.Entities.Single(e => e.Id == modelExec.Fields["ObjectList"].AsReference()).Fields["version"].AsInt32() == actualCreated.Snapshot.Entities.Single(e => e.Id == actualExec.Fields["ObjectList"].AsReference()).Fields["version"].AsInt32(), "New executor aliases and target-list mutation version match native");
        var originalConfig = nativeBuff.buffConfig.dataConfig; var originalGuid = originalConfig.InstanceID;
        snapshot = created;
        foreach (var amount in new[] { 5, -2 })
        {
            var label = "merge-" + amount; var prediction = Predict(label, "status-add", StateValue.Reference(owner), StateValue.Text("buff_impregnable"), StateValue.Int32(amount));
            player.AddBuff("buff_impregnable", amount); var actual = Capture("buff-" + label); Compare(prediction, actual, label);
            Check(ReferenceEquals(originalConfig, nativeBuff.buffConfig.dataConfig) && originalGuid == nativeBuff.buffConfig.dataConfig.InstanceID &&
                prediction.Entities.Single(e => e.Id == modelBuff.Id).Fields["level"].AsInt32() == nativeBuff.buffConfig.Level, "Merge preserves physical BUFF and config identity: " + label);
            snapshot = prediction;
        }
        var sourcePrediction = Predict("source-add", "script-add", StateValue.Reference(modelExec.Id), StateValue.Text("buff_impregnable"), StateValue.Text("-1"));
        var observationOwner = new object(); var sourceCount = 0; var scriptCount = 0; object[]? firstArguments = null; var argumentAlias = true; var separateConfig = false;
        var nativeExecutor = (ScriptExecutor)originalConfig.scriptExecutor;
        Singleton<EventCenter>.Instance.AddEventListener<ScriptExecuteData>("ScriptExecute" + player.InstanceId, data => {
            if (data.MethodName != "AddBuff") return;
            scriptCount++; if (firstArguments == null) firstArguments = data.Arguments; else argumentAlias &= ReferenceEquals(firstArguments, data.Arguments);
        }, observationOwner);
        Singleton<EventCenter>.Instance.AddEventListener<AddBuffData>("AddBuff" + player.InstanceId, data => {
            sourceCount++; separateConfig = !ReferenceEquals(data.data, originalConfig) && data.fromId == player.InstanceId && data.toId == player.InstanceId && data.dataFromid == "buff_impregnable";
        }, observationOwner);
        try { nativeExecutor.AddBuff("buff_impregnable", "-1"); }
        finally { Singleton<EventCenter>.Instance.Clear(observationOwner); }
        Compare(sourcePrediction, Capture("buff-source-add-immediate"), "source-add");
        Check(scriptCount == 2 && sourceCount == 1 && argumentAlias && separateConfig, "Native AddBuff emits self/target ScriptExecute with a shared argument array and a separate source config");
        Check(sourcePrediction.Entities.Single(e => e.Id == modelBuff.Id).Fields["level"].AsInt32() == nativeBuff.buffConfig.Level &&
            sourcePrediction.Entities.Single(e => e.Id == modelExec.Id).Fields["status"].AsReference() == 0 && nativeExecutor.status == null,
            "Saved AddBuff source/target path matches native merge and finally cleanup");
        snapshot = sourcePrediction;

        // Register nonempty native observers on a real BUFF executor. Cleanup uses the
        // production subscription representation; no synthetic count reset substitutes it.
        nativeExecutor.WatchRoleTable("Money", (Action)(() => { }));
        nativeExecutor.WatchRoleTable("Money", (Action<int>)(_ => { }));
        var withWatchers = Capture("buff-nonempty-watchers");
        var actualExecutorId = withWatchers.Snapshot.Entities.Single(e => e.Id == actualConfig.Id).Fields["executor"].AsReference();
        var repeatedWatchers = BattleCaptureRuntime.Capture();
        Check(withWatchers.Snapshot.Entities.Single(e => e.Id == actualExecutorId).Fields["handlers/items"].AsReferences().SequenceEqual(
            repeatedWatchers.Snapshot.Entities.Single(e => e.Id == actualExecutorId).Fields["handlers/items"].AsReferences()) &&
            withWatchers.Snapshot.Entities.Single(e => e.Kind == EntityKind.Adventure).Fields[NativeRoleWatchers.Subscriptions].AsReferences().SequenceEqual(
            repeatedWatchers.Snapshot.Entities.Single(e => e.Kind == EntityKind.Adventure).Fields[NativeRoleWatchers.Subscriptions].AsReferences()), "Repeated capture preserves observer and subscription identities");
        var watcherState = withWatchers.Snapshot.Fork(); NativeRoleWatchers.Clear(watcherState, actualExecutorId);
        nativeExecutor.Clear(); var clearedWatchers = Capture("buff-watchers-cleared");
        Check(withWatchers.Snapshot.Entities.Single(e => e.Id == actualExecutorId).Fields["handlers/count"].AsInt32() == 2 &&
            watcherState.Entities[actualExecutorId].Fields["handlers/items"].AsReferences().Count == 0 && clearedWatchers.Snapshot.Entities.Single(e => e.Id == actualExecutorId).Fields["handlers/count"].AsInt32() == 0,
            "Nonempty native PropertyWatcher handlers are captured and drained");
        Check(watcherState.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields[NativeRoleWatchers.Subscriptions].AsReferences().SequenceEqual(
            clearedWatchers.Snapshot.Entities.Single(e => e.Kind == EntityKind.Adventure).Fields[NativeRoleWatchers.Subscriptions].AsReferences()),
            "PropertyWatcher cleanup preserves the exact remaining native subscription order");
        var clearing = Predict("clear", "clear", StateValue.Reference(modelBuff.Id)); nativeBuff.ClearBuff(); var actualClear = Capture("buff-clear-immediate"); Compare(clearing, actualClear, "clear");
        snapshot = clearing; var destroyed = Predict("destroy", "destroy", StateValue.Reference(modelBuff.Id));
        yield return Until(() => nativeBuff == null, "new BUFF deferred destruction");
        Check(destroyed.Entities.Single(e => e.Id == modelBuff.Id).Fields["destroyed"].AsBoolean() && destroyed.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["rule/buff/destroy"].AsReferences().Count == 0,
            "Deferred BUFF destruction drains its saved successor queue");
        details["buffCreation"] = new { restores, source = "native BuffItem creation is predicted before calling StatusManager.AddBuff", scope = "product battle host creation/merge/source/lifecycle and captured rendering state", commandRecords = destroyed.Entities.Count(e => e.Definition == NativeCommandQueue.Definition) };
        yield return Stable();
    }
}
