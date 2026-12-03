using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class NativeFrameBinding
{
    public NativeFrameBinding(string phase, long queue, bool continuationQueue)
    { Phase = Require.Text(phase, nameof(phase)); Queue = queue; ContinuationQueue = continuationQueue; }
    public string Phase { get; }
    public long Queue { get; }
    public bool ContinuationQueue { get; }
}

/// <summary>
/// One owner for the admitted UniTask queues and their sampled engine clock.
/// A phase input is explicit: FixedUpdate may repeat within a render frame.
/// Unity coroutine and tween domains must be admitted separately, never inferred from these queues.
/// </summary>
public static class NativeFrameSchedule
{
    public const string Definition = "aura:frame-schedule/v1";
    public const string RootField = "rule/async/frame-schedule";
    public const string Prefix = "native:framework/frame/";
    public static RuleProgram Program { get; } = Build();
    public static long Create(SnapshotBuilder state, long owner, NativeFrameClock initialClock, IEnumerable<NativeFrameBinding> bindings)
    {
        ValidateClock(initialClock);
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (!state.Entities.ContainsKey(owner) || battle.Fields.ContainsKey(RootField)) throw new InvalidOperationException("A frame schedule already owns this world or its owner is absent.");
        var values = bindings.ToArray();
        if (values.Length == 0 || values.Length > 128 || values.Select(x => x.Queue).Distinct().Count() != values.Length)
            throw new ArgumentException("A frame schedule requires distinct, bounded native queue bindings.");
        var known = new HashSet<long>(state.Entities.Values.Where(e => e.Definition == NativePlayerLoop.Definition || e.Definition == NativeContinuationQueue.Definition).Select(e => e.Id));
        if (!known.SetEquals(values.Select(x => x.Queue))) throw new NotSupportedException("Every admitted native runner and Yield queue must have a frame owner.");
        foreach (var binding in values)
        {
            var queue = state.Entities[binding.Queue];
            if (queue.Definition != (binding.ContinuationQueue ? NativeContinuationQueue.Definition : NativePlayerLoop.Definition) || queue.Fields["timing"].AsText() != binding.Phase)
                throw new ArgumentException("Native phase and queue binding differ.");
        }
        foreach (var phase in values.GroupBy(x => x.Phase))
        {
            if (phase.Count(x => x.ContinuationQueue) > 1 || phase.Count(x => !x.ContinuationQueue) > 1 ||
                phase.Count() == 2 && !phase.First().ContinuationQueue) throw new ArgumentException("UniTask Yield must precede its runner in the same phase.");
        }
        var id = CilHeap.Next(state);
        var fields = new Dictionary<string, StateValue> {
            ["universe"] = StateValue.Text(state.Rules.UniverseHash), ["encoding"] = StateValue.Text(state.Rules.EncodingHash), ["scenario"] = StateValue.Text(state.Rules.ScenarioHash),
            ["run"] = StateValue.Text(state.Execution.RunId), ["battle"] = StateValue.Text(state.Execution.BattleId), ["control"] = StateValue.Text(state.Execution.ControlSessionId),
            ["frame"] = StateValue.Int32(initialClock.Frame), ["delta"] = StateValue.Float32(initialClock.DeltaTime), ["unscaled"] = StateValue.Float32(initialClock.UnscaledDeltaTime),
            ["tick"] = StateValue.Int64(0), ["running"] = StateValue.Boolean(false), ["phase"] = StateValue.Text(""), ["index"] = StateValue.Int32(0),
            ["active"] = StateValue.Reference(0), ["count"] = StateValue.Int32(values.Length), ["queues"] = StateValue.References(values.Select(x => x.Queue)) };
        for (var i = 0; i < values.Length; i++)
        { fields["phase/" + i] = StateValue.Text(values[i].Phase); fields["yield/" + i] = StateValue.Boolean(values[i].ContinuationQueue); }
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, owner, StateLifetime.Continuation, fields);
        state.Entities[battle.Id] = battle.WithField(RootField, StateValue.Reference(id)); return id;
    }
    public static NativeFrameClock Clock(SnapshotBuilder state)
    {
        var row = Read(state, Find(state));
        return new NativeFrameClock(row.Fields["frame"].AsInt32(), row.Fields["delta"].AsFloat32(), row.Fields["unscaled"].AsFloat32());
    }
    public static long Find(SnapshotBuilder state)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (!battle.Fields.TryGetValue(RootField, out var root)) throw new NotSupportedException("No native phase schedule has been admitted.");
        return root.AsReference();
    }
    internal static void ValidateDispatch(SnapshotBuilder state, long queue, NativeFrameClock clock)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (!battle.Fields.ContainsKey(RootField)) return;
        var row = Read(state, Find(state));
        if (!row.Fields["running"].AsBoolean() || row.Fields["active"].AsReference() != queue || row.Fields["frame"].AsInt32() != clock.Frame ||
            row.Fields["delta"].AsFloat32Bits() != StateValue.Float32(clock.DeltaTime).AsFloat32Bits() || row.Fields["unscaled"].AsFloat32Bits() != StateValue.Float32(clock.UnscaledDeltaTime).AsFloat32Bits())
            throw new InvalidOperationException("Only the owning native frame phase may advance this queue and clock.");
    }
    private static StateEntity Read(SnapshotBuilder state, long schedule)
    {
        var row = state.Entities[schedule]; if (row.Definition != Definition) throw new NotSupportedException("Unknown frame schedule.");
        if (row.Fields["universe"].AsText() != state.Rules.UniverseHash || row.Fields["encoding"].AsText() != state.Rules.EncodingHash || row.Fields["scenario"].AsText() != state.Rules.ScenarioHash ||
            row.Fields["run"].AsText() != state.Execution.RunId || row.Fields["battle"].AsText() != state.Execution.BattleId || row.Fields["control"].AsText() != state.Execution.ControlSessionId)
            throw new InvalidOperationException("Frame schedule belongs to another rule set or execution session.");
        return row;
    }
    private static void ValidateClock(NativeFrameClock clock)
    {
        if (clock.Frame < 0 || clock.DeltaTime < 0 || float.IsNaN(clock.DeltaTime) || float.IsInfinity(clock.DeltaTime) ||
            clock.UnscaledDeltaTime < 0 || float.IsNaN(clock.UnscaledDeltaTime) || float.IsInfinity(clock.UnscaledDeltaTime)) throw new ArgumentException("Invalid sampled engine clock.");
    }
    private static RuleProgram Build() => new(Prefix + "phase", new[] { "schedule", "phase", "tick", "frame", "delta", "unscaled" }, new[] {
        new RuleInstruction(RuleCode.Invoke, key: "native.frame.begin", arguments: new[] { "schedule", "phase", "tick", "frame", "delta", "unscaled" }),
        new RuleInstruction(RuleCode.Constant, "nil", value: StateValue.Reference(0)),
        new RuleInstruction(RuleCode.Invoke, "queue", key: "native.frame.next", arguments: new[] { "schedule" }),
        new RuleInstruction(RuleCode.Equal, "done", "queue", "nil"), new RuleInstruction(RuleCode.Branch, input: "done", target: 9),
        new RuleInstruction(RuleCode.Invoke, "program", key: "native.frame.program", arguments: new[] { "schedule" }),
        new RuleInstruction(RuleCode.Event, key: "call", arguments: new[] { "program", "queue", "frame", "delta", "unscaled" }),
        new RuleInstruction(RuleCode.Invoke, key: "native.frame.complete", arguments: new[] { "schedule", "queue" }), new RuleInstruction(RuleCode.Jump, target: 2),
        new RuleInstruction(RuleCode.Invoke, key: "native.frame.finish", arguments: new[] { "schedule" }), new RuleInstruction(RuleCode.Return) });
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new[] { "begin", "next", "program", "complete", "finish" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.frame." + key, (state, args) => Apply(state, key, args)));
    private static StateValue? Apply(SnapshotBuilder state, string operation, IReadOnlyList<StateValue> args)
    {
        var id = args[0].AsReference(); var row = Read(state, id); var fields = row.Fields;
        switch (operation)
        {
            case "begin":
                var phase = args[1].AsText(); var tick = args[2].AsInt64(); var clock = new NativeFrameClock(args[3].AsInt32(), args[4].AsFloat32(), args[5].AsFloat32()); ValidateClock(clock);
                if (fields["running"].AsBoolean() || tick != checked(fields["tick"].AsInt64() + 1) || clock.Frame < fields["frame"].AsInt32()) throw new InvalidOperationException("Frame phase is duplicated, out of order or already active.");
                if (!Enumerable.Range(0, fields["count"].AsInt32()).Any(i => fields["phase/" + i].AsText() == phase)) throw new NotSupportedException("Unbound native PlayerLoop phase: " + phase);
                if (NativeTimedWork.Read(state).Count != 0) throw new NotSupportedException("Legacy timed work must migrate with the complete scene before native phase driving.");
                var known = state.Entities.Values.Where(e => e.Definition == NativePlayerLoop.Definition || e.Definition == NativeContinuationQueue.Definition).Select(e => e.Id);
                if (!new HashSet<long>(known).SetEquals(fields["queues"].AsReferences())) throw new NotSupportedException("Native queue ownership changed after phase admission.");
                var seenKey = "seen/" + phase;
                if (phase != "FixedUpdate" && phase != "LastFixedUpdate" && fields.TryGetValue(seenKey, out var seen) && seen.AsInt32() == clock.Frame)
                    throw new InvalidOperationException("A render-frame phase cannot be advanced twice.");
                state.Entities[id] = row.WithField("running", StateValue.Boolean(true)).WithField("phase", StateValue.Text(phase)).WithField("tick", StateValue.Int64(tick))
                    .WithField("frame", StateValue.Int32(clock.Frame)).WithField("delta", StateValue.Float32(clock.DeltaTime)).WithField("unscaled", StateValue.Float32(clock.UnscaledDeltaTime))
                    .WithField("index", StateValue.Int32(0)).WithField("active", StateValue.Reference(0)).WithField(seenKey, StateValue.Int32(clock.Frame)); return null;
            case "next":
                if (!fields["running"].AsBoolean() || fields["active"].AsReference() != 0) throw new InvalidOperationException("Finish the active queue before selecting another phase entry.");
                var index = fields["index"].AsInt32(); var count = fields["count"].AsInt32();
                while (index < count && fields["phase/" + index].AsText() != fields["phase"].AsText()) index++;
                var queue = index < count ? fields["queues"].AsReferences()[index] : 0;
                state.Entities[id] = row.WithField("index", StateValue.Int32(index)).WithField("active", StateValue.Reference(queue)); return StateValue.Reference(queue);
            case "program":
                if (!fields["running"].AsBoolean() || fields["active"].AsReference() == 0) throw new InvalidOperationException("No phase queue owns this dispatch.");
                return StateValue.Symbol(NativeAsyncPrograms.Prefix + (fields["yield/" + fields["index"].AsInt32()].AsBoolean() ? "yield-tick" : "runner-tick"));
            case "complete":
                if (!fields["running"].AsBoolean() || fields["active"].AsReference() != args[1].AsReference()) throw new InvalidOperationException("Stale phase completion.");
                var completedQueue = state.Entities[args[1].AsReference()];
                if (completedQueue.Definition == NativePlayerLoop.Definition ? completedQueue.Fields["phase"].AsText() != "idle" : completedQueue.Fields["running"].AsBoolean())
                    throw new InvalidOperationException("A native queue still owns its current tick.");
                state.Entities[id] = row.WithField("index", StateValue.Int32(fields["index"].AsInt32() + 1)).WithField("active", StateValue.Reference(0)); return null;
            case "finish":
                if (!fields["running"].AsBoolean() || fields["active"].AsReference() != 0 || fields["index"].AsInt32() != fields["count"].AsInt32())
                    throw new InvalidOperationException("Native phase still owns undispatched work.");
                state.Entities[id] = row.WithField("running", StateValue.Boolean(false)); return null;
            default: throw new NotSupportedException(operation);
        }
    }
}
