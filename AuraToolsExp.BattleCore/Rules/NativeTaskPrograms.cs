using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Native task bodies and completion propagation use the same resumable VM as their gameplay callers.</summary>
public static class NativeTaskPrograms
{
    public const string Prefix = "native:framework/task/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>();
        var code = new List<RuleInstruction>();
        void I(string key, string output, params string[] args) => code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.task." + key, arguments: args));
        void C(string key, StateValue value) => code.Add(new RuleInstruction(RuleCode.Constant, key, value: value));
        I("cancelled", "cancelled", "task");
        var cancel = code.Count; code.Add(new RuleInstruction(RuleCode.Branch, input: "cancelled"));
        I("predicate", "predicate", "task"); I("owner", "owner", "task");
        var guarded = code.Count; code.Add(new RuleInstruction(RuleCode.Return));
        var done = code.Count; code.Add(new RuleInstruction(RuleCode.Branch, input: "ready"));
        C("keep", StateValue.Boolean(true)); code.Add(new RuleInstruction(RuleCode.Return, input: "keep"));
        var success = code.Count; I("succeed", "invocation", "task");
        var jump = code.Count; code.Add(new RuleInstruction(RuleCode.Jump));
        var cancelled = code.Count; I("cancel", "invocation", "task");
        var jumpCancel = code.Count; code.Add(new RuleInstruction(RuleCode.Jump));
        var fault = code.Count; I("fault", "invocation", "task", "error", "message");
        var dispatch = code.Count; C("nil", StateValue.Reference(0));
        code.Add(new RuleInstruction(RuleCode.Equal, "none", "invocation", "nil"));
        var noCallback = code.Count; code.Add(new RuleInstruction(RuleCode.Branch, input: "none"));
        code.Add(new RuleInstruction(RuleCode.Call, key: NativeAsyncPrograms.Prefix + "completion", arguments: new[] { "invocation" }));
        var finish = code.Count; C("keep", StateValue.Boolean(false)); code.Add(new RuleInstruction(RuleCode.Return, input: "keep"));
        code[cancel] = new RuleInstruction(RuleCode.Branch, input: "cancelled", target: cancelled);
        code[guarded] = new RuleInstruction(RuleCode.TryCall, "ready", "predicate", "error", target: fault, value: StateValue.Text("message"), arguments: new[] { "owner" });
        code[done] = new RuleInstruction(RuleCode.Branch, input: "ready", target: success);
        code[jump] = new RuleInstruction(RuleCode.Jump, target: dispatch); code[jumpCancel] = new RuleInstruction(RuleCode.Jump, target: dispatch);
        code[noCallback] = new RuleInstruction(RuleCode.Branch, input: "none", target: finish);
        result.Add(new RuleProgram(Prefix + "wait-until", new[] { "task" }, code));
        return result.ToArray();
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind(Func<string, RuleProgram> resolve) => new[] { "cancelled", "predicate", "owner", "succeed", "cancel", "fault" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.task." + key, (state, args) => Apply(state, key, args, resolve)));
    private static StateValue? Apply(SnapshotBuilder state, string key, IReadOnlyList<StateValue> args, Func<string, RuleProgram> resolve)
    {
        var source = args[0].AsReference(); var row = state.Entities[source];
        switch (key)
        {
            case "predicate": return StateValue.Symbol(NativeWaitPromise.Predicate(state, source, resolve).Id);
            case "owner": return StateValue.Reference(row.OwnerId);
            case "cancelled":
                return StateValue.Boolean(NativePromiseLifetime.CancellationRequested(state, source));
            case "succeed": return StateValue.Reference(NativeTaskCompletion.TrySet(state, source, NativeTaskStatus.Succeeded, StateValue.Reference(0)).Invocation);
            case "cancel": return StateValue.Reference(NativeTaskCompletion.TrySet(state, source, NativeTaskStatus.Cancelled, cancellation: row.Fields["cancellation"].AsReference()).Invocation);
            case "fault": return StateValue.Reference(NativeTaskCompletion.TrySet(state, source, NativeTaskStatus.Faulted, errorType: args[1].AsText(), errorMessage: args[2].AsText()).Invocation);
            default: throw new NotSupportedException(key);
        }
    }
}
