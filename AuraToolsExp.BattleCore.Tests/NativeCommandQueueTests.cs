using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class NativeCommandQueueTests
{
    internal static int Run(BattleSnapshot source)
    {
        var checks = 0;
        void Check(bool result, string why) { if (!result) throw new InvalidOperationException(why); checks++; }
        var s = source.Fork(); s.Frames.Clear(); s.Boundary = DecisionBoundary.Action;
        s.Entities[2] = s.Entities[2].WithField("transport/sender", StateValue.Text("player")); s.Entities[5] = s.Entities[5].WithField("unit/InstanceId", StateValue.Text("player"));
        var ids = Enumerable.Range(0, 256).Select(i => NativeCommandQueue.Enqueue(s, "CurHp", 5, new Dictionary<string, StateValue> { ["value"] = StateValue.Int32(i) })).ToArray();
        s = SnapshotCodec.Decode(SnapshotCodec.Encode(s.Build())).Fork();
        Check(NativeCommandQueue.Read(s).SequenceEqual(ids) && s.Entities[2].Fields.Count < 1024, "Large command queues survive serialization without flattening payloads into the battle entity");
        var rejected = false; try { NativeCommandQueue.Complete(s, ids[1]); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected && NativeCommandQueue.Read(s).Count == 256, "A later command cannot acknowledge an earlier obligation");
        foreach (var id in ids) NativeCommandQueue.Complete(s, id);
        Check(NativeCommandQueue.Read(s).Count == 0 && ids.All(id => s.Entities[id].Fields["completed"].AsBoolean()), "Delivery completion is explicit before unreachable records are collected");
        foreach (var id in new long[] { 50000, 50001 }) s.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "cycle", 0, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["other"] = StateValue.Reference(id == 50000 ? 50001 : 50000) });
        s.Frames.Add(new ContinuationFrame(1, "held", 0, 2, "action", new Dictionary<string, StateValue> { ["pending"] = StateValue.Reference(50000) }, new Dictionary<string, StateValue>()));
        s.Boundary = DecisionBoundary.PostAction; NativeSnapshotReachability.Collect(s);
        Check(s.Entities.ContainsKey(50000) && s.Entities.ContainsKey(50001) && ids.All(id => !s.Entities.ContainsKey(id)), "A suspended frame keeps its cyclic capture graph while consumed commands are reclaimed");
        s.Frames.Clear(); s.Boundary = DecisionBoundary.Action; NativeSnapshotReachability.Collect(s);
        Check(!s.Entities.ContainsKey(50000) && !s.Entities.ContainsKey(50001) && s.Entities[4].Fields["cil/nextObject"].AsInt64() > 50001, "Completed cyclic objects are reclaimed without reusing their identities");
        SnapshotCodec.Decode(SnapshotCodec.Encode(s.Build())); checks++;
        return checks;
    }
}
