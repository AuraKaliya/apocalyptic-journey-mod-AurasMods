using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

/// <summary>Advance sampled phases whose admitted queues have neither tasks nor callbacks.</summary>
internal static class OrdinaryIdlePhases
{
    private static readonly Dictionary<string, RulePrimitive> Primitives = NativeFrameSchedule.Bindings
        .Concat(NativeAsyncPrograms.Bind(_ => throw new InvalidOperationException("An idle phase cannot dispatch a program."))
            .Where(pair => pair.Key is "native.async.yield-begin" or "native.async.yield-next" or "native.async.runner-begin" or "native.async.runner-next"))
        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    internal static bool TryAdvance(SnapshotBuilder state, JToken sample)
    {
        var phase = (string)sample["phase"]!;
        if (phase == "Update" || state.Frames.Count != 0) return false;
        var schedule = state.Entities[NativeFrameSchedule.Find(state)];
        var queues = schedule.Fields["queues"].AsReferences().Where(id => state.Entities[id].Fields["timing"].AsText() == phase)
            .Select(id => state.Entities[id]).ToArray();
        if (queues.Length == 0 || queues.Any(queue => !Empty(queue))) return false;

        var clockFrame = StateValue.Int32((int)sample["frame"]!);
        StateValue Float(string name) => StateValue.Float32Bits((int)sample[name]!);
        var delta = Float("deltaBits");
        var unscaled = Float("unscaledBits");
        var scheduleRef = StateValue.Reference(schedule.Id);
        Primitives["native.frame.begin"](state, new[] { scheduleRef, StateValue.Text(phase),
            StateValue.Int64(checked(schedule.Fields["tick"].AsInt64() + 1)), clockFrame, delta, unscaled });
        while (Primitives["native.frame.next"](state, new[] { scheduleRef })!.AsReference() is long id && id != 0)
        {
            var queue = StateValue.Reference(id);
            var family = state.Entities[id].Definition == NativeContinuationQueue.Definition ? "yield" : "runner";
            Primitives["native.async." + family + "-begin"](state, new[] { queue, clockFrame, delta, unscaled });
            if (Primitives["native.async." + family + "-next"](state, new[] { queue })!.AsReference() != 0)
                throw new InvalidOperationException("An idle ordinary phase unexpectedly acquired work.");
            Primitives["native.frame.complete"](state, new[] { scheduleRef, queue });
        }
        Primitives["native.frame.finish"](state, new[] { scheduleRef });
        var battle = state.Entities.Values.Single(entity => entity.Kind == EntityKind.Battle);
        state.Entities[battle.Id] = battle.WithField("clock/frame", clockFrame)
            .WithField("clock/scaledTime", Float("scaledTimeBits")).WithField("clock/unscaledTime", Float("unscaledTimeBits"));
        if (NativeCoroutineState.Registered(state).Count != 0)
        {
            // The event VM allocates one frame for the entry, one for the schedule and one per queue.
            const string key = "rule/coroutine-next-frame";
            var control = state.Entities.Values.Single(entity => entity.Kind == EntityKind.ControlBudget);
            var current = control.Fields.TryGetValue(key, out var saved) ? Math.Max(2, saved.AsInt64()) : 2;
            state.Entities[control.Id] = control.WithField(key, StateValue.Int64(checked(current + 2 + queues.Length)));
        }
        return true;
    }

    private static bool Empty(StateEntity queue) => queue.Definition switch
    {
        NativeContinuationQueue.Definition => !queue.Fields["running"].AsBoolean() &&
            queue.Fields["pending"].AsReference() == 0 && queue.Fields["actionCount"].AsInt32() == 0 &&
            queue.Fields["waitingCount"].AsInt32() == 0 && queue.Fields["actions"].AsReferences().All(id => id == 0) &&
            queue.Fields["waiting"].AsReferences().All(id => id == 0),
        NativePlayerLoop.Definition => queue.Fields["phase"].AsText() == "idle" && queue.Fields["pending"].AsReference() == 0 &&
            queue.Fields["tail"].AsInt32() == 0 && queue.Fields["queue"].AsReferences().Count == 0 &&
            queue.Fields["slots"].AsReferences().All(id => id == 0),
        _ => false
    };

    internal static BattleSnapshot Finish(SnapshotBuilder state)
    {
        state.Boundary = NativeBattleBoundary.Read(state);
        NativeSnapshotReachability.Collect(state);
        return state.Build();
    }
}
