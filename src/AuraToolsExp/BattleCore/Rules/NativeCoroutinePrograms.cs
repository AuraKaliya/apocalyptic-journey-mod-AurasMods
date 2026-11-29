using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Completion callbacks re-enter the owning saved rule task rather than an external script interpreter.</summary>
public static class NativeCoroutinePrograms
{
    public const string Prefix = "native:framework/coroutine/";
    public static RuleProgram Resume { get; } = new(Prefix + "resume", new[] { "awaiter" }, new[] {
        new RuleInstruction(RuleCode.Event, key: "task-resume", arguments: new[] { "awaiter" }), new RuleInstruction(RuleCode.Return) });
    public static RuleProgram Select { get; } = new(Prefix + "select", new[] { "task", "prompt", "reason", "selected" }, new[] {
        new RuleInstruction(RuleCode.Event, key: "task-select", arguments: new[] { "task", "prompt", "reason", "selected" }), new RuleInstruction(RuleCode.Return) });
    public static RuleProgram Deferred { get; } = new(Prefix + "deferred", new[] { "owner", "callback", "runner", "pool", "kind", "seconds", "frames", "cancellation", "cancelledPool" }, new[] {
        new RuleInstruction(RuleCode.Invoke, "delay", key: "native.coroutine.delay", arguments: new[] { "owner", "runner", "pool", "kind", "seconds", "frames", "cancellation", "cancelledPool" }),
        new RuleInstruction(RuleCode.Invoke, "token", key: "native.coroutine.version", arguments: new[] { "delay" }),
        new RuleInstruction(RuleCode.Event, key: "task-await", arguments: new[] { "delay", "token" }),
        new RuleInstruction(RuleCode.Event, key: "call", arguments: new[] { "callback", "owner" }), new RuleInstruction(RuleCode.Return) });
    public static IReadOnlyList<RuleProgram> All { get; } = new[] { Resume, Select, Deferred };
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new[] { "delay", "version" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.coroutine." + key, (state, args) => Apply(state, key, args)));
    private static StateValue? Apply(SnapshotBuilder state, string key, IReadOnlyList<StateValue> args)
    {
        if (key == "version") return StateValue.Int32(NativeTaskCompletion.Version(state, args[0].AsReference()));
        if (key != "delay" || args.Count != 8) throw new NotSupportedException("Unknown coroutine factory operation.");
        var owner = args[0].AsReference(); var runner = args[1].AsReference(); var pool = args[2].AsReference();
        var kind = Require.Defined((NativeDelayKind)args[3].AsInt32()); var seconds = args[4].AsFloat32(); var frames = args[5].AsInt32(); var cancellation = args[6].AsReference();
        if (seconds < 0 || float.IsNaN(seconds) || float.IsInfinity(seconds) || frames < 0) throw new ArgumentException("Invalid native delay duration.");
        if (cancellation != 0)
        {
            var token = state.Entities[cancellation];
            if (token.Definition != NativeCancellationSource.Definition) throw new NotSupportedException("Unknown deferred cancellation source.");
            if (token.Fields["requested"].AsBoolean()) return StateValue.Reference(NativePromiseLifetime.RentCancelled(state, owner, args[7].AsReference(), cancellation));
        }
        var schedule = state.Entities[NativeFrameSchedule.Find(state)];
        if (!schedule.Fields["queues"].AsReferences().Contains(runner) || state.Entities[runner].Definition != NativePlayerLoop.Definition)
            throw new NotSupportedException("Deferred work must belong to an admitted native runner.");
        var clock = NativeFrameSchedule.Clock(state);
        var delay = NativePromiseLifetime.RentDelay(state, owner, pool, kind, clock.Frame, seconds, frames);
        state.Entities[delay] = state.Entities[delay].WithField("cancellation", StateValue.Reference(cancellation));
        NativePlayerLoop.Add(state, runner, delay); return StateValue.Reference(delay);
    }
}
