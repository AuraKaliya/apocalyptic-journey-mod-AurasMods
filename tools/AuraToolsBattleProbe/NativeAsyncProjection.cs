using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

/// <summary>Compare native wait semantics independently of CLR/IR continuation storage layouts.</summary>
internal static class NativeAsyncProjection
{
    internal static SortedDictionary<string, string> Project(BattleSnapshot snapshot)
    {
        var state = snapshot.Fork(); var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        var suspended = new Dictionary<long, string>();
        var awaited = new HashSet<long>();
        foreach (var id in NativeCoroutineState.Registered(state))
        {
            var task = state.Entities[id];
            if (task.Fields["phase"].AsText() == "Succeeded")
            {
                if (task.Fields["frames"].AsReferences().Count != 0 || task.Fields["awaiter"].AsReference() != 0 || task.Fields[NativeTaskCompletion.Prefix + "unhandled"].AsBoolean() ||
                    NativeTaskCompletion.Status(state, id, NativeTaskCompletion.Version(state, id)) != NativeTaskStatus.Succeeded)
                    throw new InvalidOperationException("A completed adapter task still owns pending work.");
                continue; // Completed handles are retained for GetResult, not active native waits.
            }
            if (task.Fields["phase"].AsText() != "waiting" || task.Fields["blocksDecision"].AsBoolean()) throw new NotSupportedException("A foreground or active coroutine cannot be called a ready boundary.");
            var waiter = state.Entities[task.Fields["awaiter"].AsReference()];
            var awaitedSource = waiter.Fields["source"].AsReference();
            if (waiter.Fields["token"].AsInt32() != NativeTaskCompletion.Version(state, awaitedSource)) throw new InvalidOperationException("A live awaiter has a stale source token.");
            awaited.Add(awaitedSource);
            var program = task.Fields["program"].AsText();
            var role = program == NativeTurnCardPrograms.All.Single(p => p.Id == NativeTurnCardPrograms.Prefix + "creation-loop").ContinuationKey ? "creation" :
                program == NativeAmbientPrograms.All.Single(p => p.Id == NativeAmbientPrograms.Prefix + "bored-loop").ContinuationKey ? "bored" : program == NativeAmbientPrograms.All.Single(p => p.Id == NativeAmbientPrograms.Prefix + "chat-loop").ContinuationKey ? "chat" :
                throw new NotSupportedException("Unclassified ready-boundary continuation: " + program);
            suspended.Add(waiter.Fields["source"].AsReference(), role);
        }
        foreach (var runner in state.Entities.Values.Where(e => e.Definition == NativePlayerLoop.Definition).OrderBy(e => e.Fields["timing"].AsText(), StringComparer.Ordinal))
        {
            var prefix = "runner/" + runner.Fields["timing"].AsText();
            if (runner.Fields["phase"].AsText() != "idle" || runner.Fields["queue"].AsReferences().Count != 0) throw new InvalidOperationException("A runner is not drained.");
            var slots = runner.Fields["slots"].AsReferences().Take(runner.Fields["tail"].AsInt32()).ToArray(); result[prefix + "/count"] = slots.Length.ToString();
            for (var i = 0; i < slots.Length; i++)
            {
                if (slots[i] == 0) throw new NotSupportedException("A drained runner retains a vacant active slot.");
                var promise = state.Entities[slots[i]]; var owner = state.Entities[promise.OwnerId]; var path = prefix + "/" + i + "/";
                var role = suspended.TryGetValue(promise.Id, out var saved) ? saved : owner.Definition == "aura:imported-continuation/v1" || owner.Definition == NativeRoleWatchers.TopBarContext ? owner.Fields["kind"].AsText() : throw new NotSupportedException("Unowned native wait.");
                result[path + "role"] = role; result[path + "status"] = NativeTaskCompletion.Status(state, promise.Id, NativeTaskCompletion.Version(state, promise.Id)).ToString();
                if (!suspended.ContainsKey(promise.Id) && owner.Fields["token"].AsInt32() != NativeTaskCompletion.Version(state, promise.Id)) throw new InvalidOperationException("Imported continuation has a stale source token.");
                // Generation numbers are names scoped to physical sources. Native
                // EffectSound/hover leases advance free generations without game
                // effects; compare valid source/token relationships, not their age.
                result[path + "lease"] = "current-generation";
                foreach (var key in new[] { "kind", "initialFrame", "elapsed", "seconds", "frames", "currentFrameCount" })
                    if (promise.Fields.TryGetValue(key, out var value)) result[path + key] = Scalar(value);
                if (promise.Definition != NativeDelayPromise.Definition && promise.Definition != NativeWaitPromise.Definition) throw new NotSupportedException("Unknown active promise.");
                var cancel = promise.Fields.TryGetValue("cancellation", out var cancellation) ? cancellation.AsReference() : 0;
                result[path + "cancelled"] = cancel != 0 && state.Entities[cancel].Fields["requested"].AsBoolean() ? "true" : "false";
            }
        }
        foreach (var queue in state.Entities.Values.Where(e => e.Definition == NativeContinuationQueue.Definition))
            if (queue.Fields["running"].AsBoolean() || queue.Fields["actionCount"].AsInt32() != 0 || queue.Fields["waitingCount"].AsInt32() != 0)
                throw new NotSupportedException("A Yield queue still owns work at the ready boundary.");
        foreach (var pool in state.Entities.Values.Where(e => e.Definition == NativeTaskPool.Definition))
        {
            var versions = new List<short>(); var seen = new HashSet<long>();
            for (var id = pool.Fields["root"].AsReference(); id != 0; id = state.Entities[id].Fields["task/poolNext"].AsReference())
            {
                if (!seen.Add(id) || awaited.Contains(id)) throw new InvalidOperationException("A free pool node is cyclic or still awaited.");
                var node = state.Entities[id];
                if (node.Fields[NativeTaskCompletion.Prefix + "continuation"].AsReference() != 0 || node.Fields[NativeTaskCompletion.Prefix + "completedCount"].AsInt32() != 0)
                    throw new InvalidOperationException("A free pool node has not been reset.");
                versions.Add(NativeTaskCompletion.Version(state, id));
            }
            if (versions.Count != pool.Fields["size"].AsInt32() || pool.Fields["gate"].AsInt32() != 0) throw new InvalidOperationException("Unstable task pool.");
            result["pool/" + pool.Fields["type"].AsText()] = "free:" + versions.Count + "/maximum:" + pool.Fields["maximum"].AsInt32();
        }
        foreach (var key in new[] { "flow/destroyToken", "flow/configToken", "flow/chatToken", "flow/boredToken" })
            if (battle.Fields.TryGetValue(key, out var reference))
                foreach (var field in new[] { "requested", "disposed" }) result[key + "/" + field] = Scalar(state.Entities[reference.AsReference()].Fields[field]);
        result["round/order"] = string.Join(",", battle.Fields["turn/resumeOrder"].AsReferences().Select(id => state.Entities[id].Fields["unit/InstanceId"].AsText()));
        result["round/index"] = Scalar(battle.Fields["turn/resumeIndex"]);
        return result;
    }
    private static string Scalar(StateValue value) => value.Kind switch {
        StateValueKind.Boolean => "bool:" + value.AsBoolean(), StateValueKind.Int32 => "i4:" + value.AsInt32(), StateValueKind.Int64 => "i8:" + value.AsInt64(),
        StateValueKind.Float32 => "f4:" + value.AsFloat32Bits(), StateValueKind.Float64 => "f8:" + value.AsFloat64Bits(), _ => "text:" + value.AsText() };
}
