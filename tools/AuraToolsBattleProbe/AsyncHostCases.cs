using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private void AsyncHostCase()
    {
        var captured = BattleCaptureRuntime.Capture();
        var inventory = captured.Document.AsyncInventory!;
        File.WriteAllText(Path.Combine(Output, "async-inventory.json"), JsonConvert.SerializeObject(inventory, Formatting.Indented));
        Check(inventory != null && inventory.Runners.Count > 0 && !inventory.Executable && inventory.Blockers.Count > 0,
            "native asynchronous topology is captured with explicit unresolved continuation domains");
        Check(inventory!.Version == 4 && inventory.Coroutines != null && inventory.ConfigCancellationGraphRoot > 0 && inventory.Graph.Nodes.Count >= inventory.Tasks.Count && inventory.Tasks.All(t => t.GraphRoot > 0) &&
            inventory.Graph.Nodes.SelectMany(n => n.References.Values).Where(id => id > 0).All(id => inventory.Graph.Nodes.Any(n => n.Id == id)) &&
            inventory.Graph.Nodes.Any(n => n.Type.Contains("CancellationTokenSource")) && inventory.Graph.Nodes.Any(n => n.Callbacks.Count > 0),
            "live async capture retains continuation targets awaiter references and cancellation identities without executing them");
        var proof = new List<object>(); var checks = 0;
        foreach (var kind in new[] { NativeDelayKind.Scaled, NativeDelayKind.Unscaled, NativeDelayKind.Frames, NativeDelayKind.NextFrame })
        foreach (var sameFrame in new[] { false, true })
        foreach (var cancel in new[] { false, true })
        foreach (var duration in kind == NativeDelayKind.NextFrame ? new[] { 0 } : new[] { 0, 1, 200 })
        {
            var state = captured.Snapshot.Fork(); var owner = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id;
            var clock = new NativeFrameClock(Time.frameCount, Time.deltaTime, Time.unscaledDeltaTime);
            var initialFrame = sameFrame ? clock.Frame : clock.Frame - 1;
            var name = kind == NativeDelayKind.Scaled ? "DelayPromise" : kind == NativeDelayKind.Unscaled ? "DelayIgnoreTimeScalePromise" : kind == NativeDelayKind.Frames ? "DelayFramePromise" : "NextFramePromise";
            var type = typeof(UniTask).GetNestedType(name, BindingFlags.NonPublic)!;
            // Isolated promise bodies use real Unity clocks, without installing fixture work in the game's global runners.
            var native = Activator.CreateInstance(type, true)!;
            void Set(string field, object value) => type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(native, value);
            object Get(string field) => type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(native)!;
            Set(kind == NativeDelayKind.NextFrame ? "frameCount" : "initialFrame", initialFrame);
            if (kind != NativeDelayKind.NextFrame) Set(kind == NativeDelayKind.Frames ? "delayFrameCount" : kind == NativeDelayKind.Scaled ? "delayTimeSpan" : "delayFrameTimeSpan",
                kind == NativeDelayKind.Frames ? (object)duration : duration / 1000f);
            Set("cancellationToken", new CancellationToken(cancel));
            var promise = NativeDelayPromise.Create(state, owner, kind, initialFrame, duration / 1000f, duration);
            var id = promise;
            var nativeCallbacks = 0;
            type.GetMethod("OnCompleted")!.Invoke(native, new object?[] { (Action<object>)(_ => nativeCallbacks++), null, (short)0 });
            var expected = NativeDelayPromise.MoveNext(state, promise, clock, cancel);
            state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
            var keep = ((IPlayerLoopItem)native).MoveNext();
            var status = (UniTaskStatus)type.GetMethod("UnsafeGetStatus")!.Invoke(native, null)!;
            var actual = status == UniTaskStatus.Pending ? NativeDelayResult.Waiting : status == UniTaskStatus.Canceled ? NativeDelayResult.Cancelled : NativeDelayResult.Succeeded;
            if (keep != (expected == NativeDelayResult.Waiting) || actual != expected || nativeCallbacks != (keep ? 0 : 1))
                throw new InvalidOperationException("Native promise completion differs: " + name);
            if (kind == NativeDelayKind.Frames)
            {
                if ((int)Get("currentFrameCount") != state.Entities[id].Fields["currentFrameCount"].AsInt32()) throw new InvalidOperationException("Frame counter differs");
            }
            else if (kind != NativeDelayKind.NextFrame && BitConverter.ToInt32(BitConverter.GetBytes((float)Get("elapsed")), 0) != state.Entities[id].Fields["elapsed"].AsFloat32Bits())
                throw new InvalidOperationException("Native float elapsed bits differ");
            proof.Add(new { kind = kind.ToString(), sameFrame, cancel, duration, result = expected.ToString(), nativeCallbacks }); checks++;
        }
        File.WriteAllText(Path.Combine(Output, "async-delay-diff.json"), JsonConvert.SerializeObject(new { differences = 0, cases = proof }, Formatting.Indented));
        details["nativeDelayChecks"] = checks;
        Check(checks == 40, "four native promise types match actual frame clocks, cancellation, zero-delay and completion delivery");
    }
}
