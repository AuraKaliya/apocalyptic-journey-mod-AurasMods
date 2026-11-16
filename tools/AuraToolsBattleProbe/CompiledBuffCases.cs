using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator CompiledBuffCase()
    {
        stage = "shared host captured BUFF activation";
        var player = (StatusManager)FightPlayer.Instance.Status; player.AddBuff("buff_impregnable", 2); yield return Stable();
        var buff = (BuffItem)player.GetBuff("buff_impregnable"); buff.BuffProcess(false); yield return Stable();
        var before = Capture("compiled-buff-before"); var bytes = BattleRulesExport.Capture().Bytes;
        File.WriteAllBytes(Path.Combine(Output, "compiled-buff.aurarules"), bytes); var archive = RuleArchive.ReadCandidate(bytes);
        var environment = new NativeBattleEnvironment(before.Snapshot, archive, new Dictionary<string, NativeDamageType>());
        var model = before.Snapshot; var entity = model.Entities.Single(e => e.Kind == EntityKind.Buff && e.Fields["BuffId"].AsText() == "buff_impregnable"); var restores = 0;
        BattleSnapshot Predict(string label, string operation, params StateValue[] args)
        {
            var machine = environment.StartBuff(model, operation, entity.OwnerId, args); var steps = 0;
            while (true)
            {
                var progress = machine.Advance(9); steps += progress.Instructions; if (progress.Kind == RuleAdvanceKind.Completed) break;
                if (progress.Kind != RuleAdvanceKind.BudgetIncomplete || steps > 30000) throw new InvalidOperationException(progress.Kind + ":" + progress.Detail);
                machine = environment.RestoreProgram(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot()))); restores++;
            }
            Check(machine.Faults.Count == 0, "Shared BUFF host completes without hidden callback faults: " + label);
            var prediction = machine.Snapshot(); File.WriteAllBytes(Path.Combine(Output, "compiled-buff-predicted-" + label + ".aubs"), SnapshotCodec.Encode(prediction)); return prediction;
        }
        void Compare(BattleSnapshot prediction, string label)
        {
            var unit = prediction.Entities.Single(e => e.Id == entity.OwnerId); var source = player.InstanceId + "buff_impregnable";
            var contribution = prediction.Entities.Single(e => e.Id == unit.Fields["status/contributions/" + source].AsReference());
            Check(unit.Fields["status/dynamic/AttackedPercentDamage"].AsFloat32Bits() == StateValue.Float32(player.dynamicVariables["AttackedPercentDamage"]).AsFloat32Bits() &&
                contribution.Fields["count"].AsInt32() == player.dynamicVariablesLog[source].Count && player.dynamicVariablesLog[source].All(p => contribution.Fields["value/" + p.Key].AsFloat32Bits() == StateValue.Float32(p.Value).AsFloat32Bits()),
                "Shared BUFF host source contributions match bitwise: " + label);
            var actual = Capture("compiled-buff-" + label); var item = prediction.Entities.Single(e => e.Id == entity.Id); var observed = actual.Snapshot.Entities.Single(e => e.Id == entity.Id);
            Check(new[] { "level", "ui/isDirty", "ui/glow", "ui/levelText", "ui/tooltipAttached" }.All(key => SameValue(item.Fields[key], observed.Fields[key])), "Shared BUFF rendering and lifecycle fields match: " + label);
        }
        model = Predict("activated", "active", StateValue.Reference(entity.Id), StateValue.Boolean(true)); buff.BuffProcess(true); Compare(model, "activated");
        var actual = BattleCaptureRuntime.Capture();
        var nativeDelegate = actual.Snapshot.Entities.Single(e => e.Definition == "native:Delegate" && e.Fields["assembly"].AsText() == "AllScripts" && e.Fields["method"].AsText().Contains("buff_impregnable_ApplyScript+")).Id;
        var imported = actual.Snapshot.Fork(); CilCapturedHeap.ImportDelegate(imported, nativeDelegate, archive.Programs);
        var captured = CilHeap.Resolve(imported, nativeDelegate, archive.Programs.ToDictionary(p => p.Id));
        var predicted = model.Entities.Single(e => e.Definition == "cil:delegate/v1" && e.Fields["program"].AsText() == captured.Program.Id);
        var predictedClosure = model.Entities.Single(e => e.Id == predicted.Fields["target"].AsReference()); var capturedClosure = imported.Entities[captured.Target];
        Check(predictedClosure.Definition == capturedClosure.Definition && predictedClosure.Fields.Where(p => p.Key.StartsWith("field/", StringComparison.Ordinal)).All(p => SameValue(p.Value, capturedClosure.Fields[p.Key])),
            "Shared host generated closure preserves captured native receiver aliases");
        foreach (var level in new[] { 4, 1, 3 })
        {
            model = Predict("level-" + level, "set-level", StateValue.Reference(entity.Id), StateValue.Int32(level)); buff.buffConfig.Level = level; Compare(model, "level-" + level);
        }
        model = Predict("cleared", "clear", StateValue.Reference(entity.Id)); buff.ClearBuff(); Compare(model, "cleared");
        yield return Until(() => buff == null, "compiled BUFF destruction");
        model = Predict("destroyed", "destroy", StateValue.Reference(entity.Id));
        Check(model.Entities.Single(e => e.Id == entity.Id).Fields["destroyed"].AsBoolean(), "Shared BUFF host consumes its deferred destruction");
        details["compiledBuff"] = new { restores, host = nameof(NativeBattleEnvironment), closureAliasesCompared = true,
            scope = "captured native activation, CIL closure, level callbacks, rendering fields and cleanup through production bindings" };
        yield return Stable();
    }
}
