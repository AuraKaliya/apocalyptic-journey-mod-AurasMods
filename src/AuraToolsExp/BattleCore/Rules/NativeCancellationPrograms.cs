using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeCancellationPrograms
{
    public const string Prefix = "native:framework/cancellation/";
    public static IReadOnlyList<RuleProgram> All { get; } = new[] { Build(), Immediate() };
    private static RuleProgram Build() => new(Prefix + "cancel", new[] { "source", "throwFirst" }, new[] {
        new RuleInstruction(RuleCode.Invoke, "started", key: "native.cancellation.begin", arguments: new[] { "source", "throwFirst" }),
        new RuleInstruction(RuleCode.Branch, input: "started", target: 3), new RuleInstruction(RuleCode.Return),
        new RuleInstruction(RuleCode.DeferInvoke, key: "native.cancellation.finish", arguments: new[] { "source" }),
        new RuleInstruction(RuleCode.Constant, "nil", value: StateValue.Reference(0)),
        new RuleInstruction(RuleCode.Invoke, "invocation", key: "native.cancellation.next", arguments: new[] { "source" }),
        new RuleInstruction(RuleCode.Equal, "done", "invocation", "nil"), new RuleInstruction(RuleCode.Branch, input: "done", target: 16),
        new RuleInstruction(RuleCode.TryCall, other: "error", key: NativeAsyncPrograms.Prefix + "completion", target: 12, value: StateValue.Text("message"), arguments: new[] { "invocation" }),
        new RuleInstruction(RuleCode.Invoke, key: "native.cancellation.complete", arguments: new[] { "source" }),
        new RuleInstruction(RuleCode.Jump, target: 5), new RuleInstruction(RuleCode.Return),
        new RuleInstruction(RuleCode.Invoke, "stop", key: "native.cancellation.fault", arguments: new[] { "source", "error", "message" }),
        new RuleInstruction(RuleCode.Branch, input: "stop", target: 16), new RuleInstruction(RuleCode.Jump, target: 5), new RuleInstruction(RuleCode.Return),
        new RuleInstruction(RuleCode.Invoke, key: "native.cancellation.throw", arguments: new[] { "source" }), new RuleInstruction(RuleCode.Return) });
    private static RuleProgram Immediate() => new(Prefix + "promise", new[] { "promise" }, new[] {
        new RuleInstruction(RuleCode.Invoke, "invocation", key: "native.cancellation.promise", arguments: new[] { "promise" }),
        new RuleInstruction(RuleCode.Constant, "nil", value: StateValue.Reference(0)), new RuleInstruction(RuleCode.Equal, "done", "invocation", "nil"),
        new RuleInstruction(RuleCode.Branch, input: "done", target: 5),
        new RuleInstruction(RuleCode.Call, key: NativeAsyncPrograms.Prefix + "completion", arguments: new[] { "invocation" }), new RuleInstruction(RuleCode.Return) });
    public static NativeCancellationRegistration BindImmediate(SnapshotBuilder state, long promise, long source, int bucket)
    {
        var row = state.Entities[promise];
        if (row.Definition != NativeDelayPromise.Definition && row.Definition != NativeWaitPromise.Definition) throw new NotSupportedException("Unknown immediate-cancellation promise.");
        state.Entities[promise] = row.WithField("cancellation", StateValue.Reference(source)).WithField("cancelImmediately", StateValue.Boolean(true));
        var callback = NativeTaskCompletion.CreateCallback(state, promise, All.Single(p => p.Id == Prefix + "promise"));
        var registration = NativeCancellationSource.Register(state, source, callback, bucket);
        state.Entities[promise] = state.Entities[promise].WithField("cancellationRegistration", StateValue.Reference(registration.Registration)); return registration;
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind() => new[] { "begin", "next", "complete", "fault", "finish", "throw", "promise" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.cancellation." + key, (state, args) => Apply(state, key, args)));
    private static StateValue? Apply(SnapshotBuilder state, string key, IReadOnlyList<StateValue> args)
    {
        var source = args[0].AsReference();
        switch (key)
        {
            case "begin": return StateValue.Boolean(NativeCancellationSource.Begin(state, source, args[1].AsBoolean()));
            case "next": return StateValue.Reference(NativeCancellationSource.Next(state, source));
            case "complete": NativeCancellationSource.Complete(state, source); return null;
            case "fault": return StateValue.Boolean(NativeCancellationSource.Complete(state, source, args[1].AsText(), args[2].AsText()));
            case "finish": NativeCancellationSource.Finish(state, source); return null;
            case "promise": return StateValue.Reference(NativeTaskCompletion.TrySet(state, source, NativeTaskStatus.Cancelled,
                cancellation: state.Entities[source].Fields["cancellation"].AsReference()).Invocation);
            case "throw":
                var row = state.Entities[source]; var errors = row.Fields["errors"].AsReferences(); if (errors.Count == 0) return null;
                var first = state.Entities[errors[0]];
                throw new NativeRuleFaultException(row.Fields["throwFirst"].AsBoolean() ? first.Fields["message"].AsText() : "One or more cancellation callbacks failed.",
                    row.Fields["throwFirst"].AsBoolean() ? first.Fields["type"].AsText() : typeof(AggregateException).FullName!);
            default: throw new NotSupportedException(key);
        }
    }
}
