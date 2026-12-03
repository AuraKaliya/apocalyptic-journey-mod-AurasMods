using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Scheduler cursors and inline completion callbacks share the existing saved rule stack.</summary>
public static class NativeAsyncPrograms
{
    public const string Prefix = "native:framework/async/";
    public static IReadOnlyList<RuleProgram> All { get; } = new[] { Build(false), Build(true), BuildCompletion(), BuildMoveNext(), NativeFrameSchedule.Program }.Concat(NativeTaskPrograms.All).Concat(NativeWhenAny.Programs).Concat(NativeCancellationPrograms.All).Concat(NativeCoroutinePrograms.All).ToArray();
    private static RuleProgram BuildCompletion() => new(Prefix + "completion", new[] { "invocation" }, new[] {
        new RuleInstruction(RuleCode.Invoke, "callback", key: "native.async.completion-begin", arguments: new[] { "invocation" }),
        new RuleInstruction(RuleCode.DeferInvoke, key: "native.async.completion-end", arguments: new[] { "invocation" }),
        new RuleInstruction(RuleCode.ReadField, "program", "callback", key: "program"),
        new RuleInstruction(RuleCode.Invoke, "owner", key: "native.async.owner", arguments: new[] { "callback" }),
        new RuleInstruction(RuleCode.Event, key: "call", arguments: new[] { "program", "owner" }),
        new RuleInstruction(RuleCode.Return) });
    private static RuleProgram Build(bool continuations)
    {
        var family = continuations ? "yield" : "runner";
        var code = new List<RuleInstruction>();
        void I(string key, string output, params string[] args) => code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.async." + key, arguments: args));
        I(family + "-begin", "", "queue", "frame", "delta", "unscaled");
        code.Add(new RuleInstruction(RuleCode.Constant, "nil", value: StateValue.Reference(0)));
        var next = code.Count; I(family + "-next", "item", "queue");
        code.Add(new RuleInstruction(RuleCode.Equal, "done", "item", "nil"));
        var endJump = code.Count; code.Add(new RuleInstruction(RuleCode.Branch, input: "done"));
        I(family + "-ticket", "ticket", "queue");
        if (continuations)
        {
            I("program", "program", "item"); I("owner", "owner", "item");
        }
        var guarded = code.Count; code.Add(new RuleInstruction(RuleCode.Return));
        var normal = code.Count; code.Add(new RuleInstruction(RuleCode.Jump));
        var fault = code.Count; I("failure", "", "queue", "item", "error", "message");
        if (!continuations) code.Add(new RuleInstruction(RuleCode.Constant, "keep", value: StateValue.Boolean(false)));
        var complete = code.Count;
        code[guarded] = continuations
            ? new RuleInstruction(RuleCode.TryCall, input: "program", other: "error", target: fault, value: StateValue.Text("message"), arguments: new[] { "owner" })
            : new RuleInstruction(RuleCode.TryCall, "keep", other: "error", key: Prefix + "move-next", target: fault, value: StateValue.Text("message"), arguments: new[] { "item", "frame", "delta", "unscaled" });
        code[normal] = new RuleInstruction(RuleCode.Jump, target: complete);
        I(family + "-complete", "", continuations ? new[] { "queue", "ticket" } : new[] { "queue", "ticket", "keep" });
        code.Add(new RuleInstruction(RuleCode.Jump, target: next));
        code[endJump] = new RuleInstruction(RuleCode.Branch, input: "done", target: code.Count);
        code.Add(new RuleInstruction(RuleCode.Return));
        return new RuleProgram(Prefix + family + "-tick", new[] { "queue", "frame", "delta", "unscaled" }, code);
    }

    private static RuleProgram BuildMoveNext() => new(Prefix + "move-next", new[] { "item", "frame", "delta", "unscaled" }, new[] {
        new RuleInstruction(RuleCode.Invoke, "isWait", key: "native.async.is-wait", arguments: new[] { "item" }),
        new RuleInstruction(RuleCode.Branch, input: "isWait", target: 11),
        new RuleInstruction(RuleCode.Invoke, "keep", key: "native.async.delay", arguments: new[] { "item", "frame", "delta", "unscaled" }),
        new RuleInstruction(RuleCode.Branch, input: "keep", target: 10),
        new RuleInstruction(RuleCode.Invoke, "invocation", key: "native.async.completion", arguments: new[] { "item" }),
        new RuleInstruction(RuleCode.Constant, "nil", value: StateValue.Reference(0)),
        new RuleInstruction(RuleCode.Equal, "none", "invocation", "nil"),
        new RuleInstruction(RuleCode.Branch, input: "none", target: 10),
        new RuleInstruction(RuleCode.Call, key: Prefix + "completion", arguments: new[] { "invocation" }),
        new RuleInstruction(RuleCode.Jump, target: 10),
        new RuleInstruction(RuleCode.Return, input: "keep"),
        new RuleInstruction(RuleCode.Call, "keep", key: NativeTaskPrograms.Prefix + "wait-until", arguments: new[] { "item" }),
        new RuleInstruction(RuleCode.Return, input: "keep") });

    public static void BindCompletion(SnapshotBuilder state, long item, RuleProgram program)
    {
        if (program.Parameters.Count != 1) throw new ArgumentException("Inline completion program must take its owner.");
        var row = state.Entities[item];
        state.Entities[item] = row.WithField("async/program", StateValue.Symbol(program.Id)).WithField("async/fingerprint", StateValue.Text(program.Fingerprint));
        if (row.Definition == NativeDelayPromise.Definition || row.Definition == NativeWaitPromise.Definition)
        {
            if (!row.Fields.ContainsKey(NativeTaskCompletion.Prefix + "version"))
                NativeTaskCompletion.Initialize(state, item, StateValue.Int32(0), checked((short)row.Fields["version"].AsInt32()));
            var callback = NativeTaskCompletion.CreateCallback(state, row.OwnerId, program);
            var invocation = NativeTaskCompletion.OnCompleted(state, item, NativeTaskCompletion.Version(state, item), callback);
            if (invocation != 0) throw new InvalidOperationException("Bind a delay continuation before completing its body.");
        }
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind(Func<string, RuleProgram> resolve) => new[] {
        "runner-begin", "runner-next", "runner-ticket", "runner-complete", "yield-begin", "yield-next", "yield-ticket", "yield-complete", "delay", "program", "owner", "completion", "completion-begin", "completion-end", "is-wait", "failure"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.async." + key, (state, args) => Apply(state, key, args, resolve))).Concat(NativeTaskPrograms.Bind(resolve)).Concat(NativeWhenAny.Bind()).Concat(NativeCancellationPrograms.Bind()).Concat(NativeCoroutinePrograms.Bindings).Concat(NativeFrameSchedule.Bindings);

    private static RuleProgram Callback(SnapshotBuilder state, long item, Func<string, RuleProgram> resolve)
    {
        var row = state.Entities[item];
        if (!row.Fields.TryGetValue("async/program", out var id) || !row.Fields.TryGetValue("async/fingerprint", out var fingerprint))
            throw new NotSupportedException("Native async continuation is not bound to a frozen program.");
        var program = resolve(id.AsText());
        if (program.Fingerprint != fingerprint.AsText() || program.Parameters.Count != 1) throw new NotSupportedException("Saved completion program changed.");
        return program;
    }
    private static StateValue? Apply(SnapshotBuilder state, string operation, IReadOnlyList<StateValue> args, Func<string, RuleProgram> resolve)
    {
        var id = args[0].AsReference();
        switch (operation)
        {
            case "runner-begin": case "yield-begin":
                NativeFrameSchedule.ValidateDispatch(state, id, new NativeFrameClock(args[1].AsInt32(), args[2].AsFloat32(), args[3].AsFloat32()));
                var row = state.Entities[id]; var runner = operation == "runner-begin";
                // Admission is explicit: an opaque ambient job cannot be omitted or treated as an endless wait.
                foreach (var item in row.Fields[runner ? "slots" : "actions"].AsReferences().Concat(row.Fields[runner ? "queue" : "waiting"].AsReferences()).Where(x => x != 0).Distinct())
                {
                    if (runner) NativeTaskCompletion.ValidateContinuation(state, item, resolve); else Callback(state, item, resolve);
                    if (runner && state.Entities[item].Definition != NativeDelayPromise.Definition && state.Entities[item].Definition != NativeWaitPromise.Definition) throw new NotSupportedException("Unbound native MoveNext implementation.");
                    if (runner && state.Entities[item].Definition == NativeWaitPromise.Definition) NativeWaitPromise.Predicate(state, item, resolve);
                }
                if (NativeTimedWork.Read(state).Count != 0) throw new NotSupportedException("Legacy callback-fence time and native frame time cannot be advanced independently in one state.");
                if (runner) NativePlayerLoop.Begin(state, id); else NativeContinuationQueue.Begin(state, id);
                return null;
            case "runner-next": return StateValue.Reference(NativePlayerLoop.Next(state, id));
            case "runner-ticket": return StateValue.Int64(NativePlayerLoop.Ticket(state, id));
            case "runner-complete": NativePlayerLoop.Complete(state, id, args[1].AsInt64(), args[2].AsBoolean()); return null;
            case "yield-next": return StateValue.Reference(NativeContinuationQueue.Next(state, id));
            case "yield-ticket": return StateValue.Int64(NativeContinuationQueue.Ticket(state, id));
            case "yield-complete": NativeContinuationQueue.Complete(state, id, args[1].AsInt64()); return null;
            case "delay":
                NativeTaskCompletion.ValidateContinuation(state, id, resolve);
                var result = NativeDelayPromise.MoveNext(state, id, new NativeFrameClock(args[1].AsInt32(), args[2].AsFloat32(), args[3].AsFloat32()), NativePromiseLifetime.CancellationRequested(state, id));
                if (result != NativeDelayResult.Waiting)
                {
                    var completed = NativeTaskCompletion.TrySet(state, id, result == NativeDelayResult.Cancelled ? NativeTaskStatus.Cancelled : NativeTaskStatus.Succeeded,
                        state.Entities[id].Fields[NativeTaskCompletion.Prefix + "default"], cancellation: result == NativeDelayResult.Cancelled ? state.Entities[id].Fields["cancellation"].AsReference() : 0);
                    state.Entities[id] = state.Entities[id].WithField("async/completion", StateValue.Reference(completed.Invocation));
                }
                return StateValue.Boolean(result == NativeDelayResult.Waiting);
            case "is-wait": return StateValue.Boolean(state.Entities[id].Definition == NativeWaitPromise.Definition);
            case "completion": return state.Entities[id].Fields["async/completion"];
            case "completion-begin": return StateValue.Reference(NativeTaskCompletion.BeginInvocation(state, id, resolve));
            case "completion-end": NativeTaskCompletion.EndInvocation(state, id); return null;
            case "failure":
                var failure = CilHeap.Next(state);
                state.Entities[failure] = new StateEntity(failure, EntityKind.PendingEffect, "aura:async-native-fault/v1", id, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["source"] = args[1], ["type"] = args[2], ["message"] = args[3] });
                var failedQueue = state.Entities[id];
                state.Entities[id] = failedQueue.WithField("faults", StateValue.References((failedQueue.Fields.TryGetValue("faults", out var faults) ? faults.AsReferences() : Array.Empty<long>()).Concat(new[] { failure })));
                return null;
            case "program": return StateValue.Symbol(Callback(state, id, resolve).Id);
            case "owner": return StateValue.Reference(state.Entities[id].OwnerId);
            default: throw new NotSupportedException(operation);
        }
    }
}
