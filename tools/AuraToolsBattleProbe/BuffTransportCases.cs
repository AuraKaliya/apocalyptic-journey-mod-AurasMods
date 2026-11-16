using System;
using System.Collections;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Fight.ObjTarget;
using HarmonyLib;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private static bool holdTransportQueue;
    private static bool TransportQueuePrefix() => !holdTransportQueue;
    private IEnumerator BuffTransportCase()
    {
        stage = "BUFF target command transport";
        var player = (StatusManager)FightPlayer.Instance.Status;
        var existing = player.GetBuff("buff_impregnable") as BuffItem;
        if (existing != null) { existing.ClearBuff(); yield return Until(() => existing == null, "transport starting BUFF cleanup"); }
        player.AddBuff("buff_impregnable", 2); yield return Stable();
        var buff = (BuffItem)player.GetBuff("buff_impregnable"); var executor = (ScriptExecutor)buff.buffConfig.dataConfig.scriptExecutor;
        var fight = FightManager.Instance; var queueMethod = typeof(FightManager).GetMethod("ProcessQueuedEvents", All)!;
        var pause = new Harmony("aura.acceptance.buff-transport-queue"); holdTransportQueue = true;
        pause.Patch(queueMethod, prefix: new HarmonyMethod(typeof(Probe).GetMethod(nameof(TransportQueuePrefix), All)!));
        try
        {
            var before = Capture("transport-before"); var archiveBytes = BattleRulesExport.Capture().Bytes; File.WriteAllBytes(Path.Combine(Output, "buff-transport.aurarules"), archiveBytes);
            var archive = RuleArchive.ReadCandidate(archiveBytes); var environment = new NativeBattleEnvironment(before.Snapshot, archive, new System.Collections.Generic.Dictionary<string, NativeDamageType>());
            var owner = before.Snapshot.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["localPlayer"].AsReference();
            var capturedMirror = before.Snapshot.Entities.Single(e => e.Id == owner).Fields["status/mirrorConfig"].AsReference();
            Check(before.Snapshot.Entities.Single(e => e.Id == capturedMirror).Kind == EntityKind.StateBlock, "Mirror execution configuration is not classified as a playable card");
            var buffEntity = before.Snapshot.Entities.Single(e => e.Kind == EntityKind.Buff && e.Fields["BuffId"].AsText() == "buff_impregnable");
            var config = before.Snapshot.Entities.Single(e => e.Id == buffEntity.Fields["config"].AsReference()); var exec = config.Fields["executor"].AsReference();
            var queuedState = before.Snapshot.Fork(); var originalStatus = queuedState.Entities[exec].Fields["status"];
            queuedState.Entities[exec] = queuedState.Entities[exec].WithField("status", StateValue.Reference(owner));
            NativeBuffTransport.Read(archive).Send(queuedState, exec, "buff_impregnable", "-1");
            queuedState.Entities[exec] = queuedState.Entities[exec].WithField("status", originalStatus);
            var queued = queuedState.Build(); File.WriteAllBytes(Path.Combine(Output, "predicted-buff-transport-queued.aubs"), SnapshotCodec.Encode(queued));
            fight.CmdSendEvent("AddBuff", player.InstanceId, player.InstanceId, "buff_impregnable", ObjTargetBase.SerializeConfigData(buff.buffConfig.dataConfig.data), "buff_impregnable", "-1");
            yield return Until(() => ((ICollection)typeof(FightManager).GetField("targetList", All)!.GetValue(fight)).Count == 1, "target command arrival");
            var actualQueued = Capture("transport-queued");
            var queue = queued.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["pending/targetList/records"].AsReferences();
            var actualQueue = actualQueued.Snapshot.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["pending/targetList/records"].AsReferences();
            Check(queue.Count == 1 && actualQueue.Count == 1 && buff.buffConfig.Level == 2, "Native target command has a durable receiver queue before applying BUFF");
            var expectedCommand = queued.Entities.Single(e => e.Id == queue[0]); var actualCommand = actualQueued.Snapshot.Entities.Single(e => e.Id == actualQueue[0]);
            Check(expectedCommand.Fields.Count == actualCommand.Fields.Count, "Native target command field inventory matches without omitted fields");
            foreach (var field in expectedCommand.Fields)
            {
                Check(actualCommand.Fields.TryGetValue(field.Key, out var value) && SameValue(field.Value, value), "Native target command field matches: " + field.Key);
            }
            var machine = environment.StartBuff(queued, "transport-drain", owner); var restores = 0; var steps = 0;
            while (true)
            {
                var result = machine.Advance(7); steps += result.Instructions; if (result.Kind == RuleAdvanceKind.Completed) break;
                if (result.Kind != RuleAdvanceKind.BudgetIncomplete || steps > 50000) throw new InvalidOperationException(result.Kind + ":" + result.Detail);
                machine = environment.RestoreProgram(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot()))); restores++;
            }
            var predicted = machine.Snapshot(); File.WriteAllBytes(Path.Combine(Output, "predicted-buff-transport-drained.aubs"), SnapshotCodec.Encode(predicted));
            holdTransportQueue = false; queueMethod.Invoke(fight, null);
            var actual = Capture("transport-drained");
            Check(machine.Faults.Count == 0 && predicted.Entities.Single(e => e.Id == buffEntity.Id).Fields["level"].AsInt32() == buff.buffConfig.Level && buff.buffConfig.Level == 1,
                "Saved receiver executes captured native BUFF callbacks and applies exactly once");
            var mirrorConfig = predicted.Entities.Single(e => e.Id == owner).Fields["status/mirrorConfig"].AsReference();
            var mirror = predicted.Entities.Single(e => e.Id == mirrorConfig).Fields["executor"].AsReference();
            var expectedMirror = predicted.Entities.Single(e => e.Id == mirror); var actualMirror = actual.Snapshot.Entities.Single(e => e.Id == mirror);
            var expectedList = predicted.Entities.Single(e => e.Id == expectedMirror.Fields["ObjectList"].AsReference()); var actualList = actual.Snapshot.Entities.Single(e => e.Id == actualMirror.Fields["ObjectList"].AsReference());
            Check(SameValue(expectedMirror.Fields["status"], actualMirror.Fields["status"]) && SameValue(expectedList.Fields["items"], actualList.Fields["items"]) && SameValue(expectedList.Fields["version"], actualList.Fields["version"]),
                "Receiver restores mirror status and target-list contents with exact native mutation version");
            Check(predicted.Entities.Single(e => e.Id == mirrorConfig).Definition == actual.Snapshot.Entities.Single(e => e.Id == mirrorConfig).Definition, "Receiver replaces effective data while retaining mirror configuration identity");
            Check(predicted.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["pending/processingTargetList/count"].AsInt32() == 0 &&
                actual.Snapshot.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["pending/processingTargetList/count"].AsInt32() == 0, "Receiver processing queue drains");
            details["buffTransport"] = new { restores, scope = "real CmdSendEvent and local TargetEnqueueEvent, command payload, captured native callbacks and mirror restoration; other-client worlds remain unsupported" };
        }
        finally { holdTransportQueue = false; pause.Unpatch(queueMethod, HarmonyPatchType.Prefix, pause.Id); }
        buff.ClearBuff(); yield return Until(() => buff == null, "transport BUFF cleanup"); yield return Stable();
    }
    private static bool SameValue(StateValue expected, StateValue actual) => expected.Kind == actual.Kind && (expected.Kind switch {
        StateValueKind.Boolean => expected.AsBoolean() == actual.AsBoolean(), StateValueKind.Int32 => expected.AsInt32() == actual.AsInt32(), StateValueKind.Int64 => expected.AsInt64() == actual.AsInt64(),
        StateValueKind.Text or StateValueKind.Symbol => expected.AsText() == actual.AsText(), StateValueKind.EntityReference => expected.AsReference() == actual.AsReference(),
        StateValueKind.ReferenceList => expected.AsReferences().SequenceEqual(actual.AsReferences()), StateValueKind.Float64=>expected.AsFloat64Bits()==actual.AsFloat64Bits(), StateValueKind.Float32 => expected.AsFloat32Bits() == actual.AsFloat32Bits(), _ => false
    });
}
