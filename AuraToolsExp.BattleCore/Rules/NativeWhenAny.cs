using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>UniTask.WhenAny(void[]) retains and observes losers; it does not cancel them or replace their awaiter tokens.</summary>
public static class NativeWhenAny
{
    public const string Definition = "aura:when-any/v1";
    public const string BranchDefinition = "aura:when-any-awaiter/v1";
    public const string Prefix = "native:framework/when-any/";
    public static IReadOnlyList<RuleProgram> Programs { get; } = Build();
    public static long Create(SnapshotBuilder state, long owner, IReadOnlyList<long> sources, IReadOnlyList<short> tokens)
    {
        if (sources.Count == 0 || sources.Count != tokens.Count || !state.Entities.ContainsKey(owner)) throw new ArgumentException("WhenAny requires matching nonempty sources and tokens.");
        if (sources.Any(id => !state.Entities.ContainsKey(id))) throw new ArgumentException("Missing WhenAny source.");
        var group = CilHeap.Next(state);
        state.Entities[group] = new StateEntity(group, EntityKind.PendingEffect, Definition, owner, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["index"] = StateValue.Int32(0), ["completedCount"] = StateValue.Int32(0) });
        NativeTaskCompletion.Initialize(state, group, StateValue.Int32(0));
        var branches = new List<long>();
        for (var i = 0; i < sources.Count; i++)
        {
            var branch = CilHeap.Next(state); branches.Add(branch);
            state.Entities[branch] = new StateEntity(branch, EntityKind.PendingEffect, BranchDefinition, group, StateLifetime.Continuation, new Dictionary<string, StateValue> {
                ["source"] = StateValue.Reference(sources[i]), ["token"] = StateValue.Int32(tokens[i]), ["index"] = StateValue.Int32(i) });
        }
        state.Entities[group] = state.Entities[group].WithField("branches", StateValue.References(branches)); return group;
    }
    private static RuleProgram[] Build()
    {
        var register = new RuleProgram(Prefix + "register", new[] { "group" }, new[] {
            new RuleInstruction(RuleCode.Constant, "nil", value: StateValue.Reference(0)),
            new RuleInstruction(RuleCode.Invoke, "branch", key: "native.when-any.next", arguments: new[] { "group" }),
            new RuleInstruction(RuleCode.Equal, "done", "branch", "nil"), new RuleInstruction(RuleCode.Branch, input: "done", target: 9),
            new RuleInstruction(RuleCode.Invoke, "ready", key: "native.when-any.register", arguments: new[] { "branch" }),
            new RuleInstruction(RuleCode.Branch, input: "ready", target: 7), new RuleInstruction(RuleCode.Jump, target: 8),
            new RuleInstruction(RuleCode.Call, key: Prefix + "branch", arguments: new[] { "branch" }),
            new RuleInstruction(RuleCode.Jump, target: 1), new RuleInstruction(RuleCode.Return) });
        var branch = new RuleProgram(Prefix + "branch", new[] { "branch" }, new[] {
            new RuleInstruction(RuleCode.Invoke, "invocation", key: "native.when-any.consume", arguments: new[] { "branch" }),
            new RuleInstruction(RuleCode.Constant, "nil", value: StateValue.Reference(0)),
            new RuleInstruction(RuleCode.Equal, "done", "invocation", "nil"), new RuleInstruction(RuleCode.Branch, input: "done", target: 5),
            new RuleInstruction(RuleCode.Call, key: NativeAsyncPrograms.Prefix + "completion", arguments: new[] { "invocation" }), new RuleInstruction(RuleCode.Return) });
        return new[] { register, branch };
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind() => new[] { "next", "register", "consume" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.when-any." + key, (state, args) => Apply(state, key, args[0].AsReference())));
    private static StateValue? Apply(SnapshotBuilder state, string key, long id)
    {
        var row = state.Entities[id];
        if (key == "next")
        {
            if (row.Definition != Definition) throw new ArgumentException("Not a WhenAny group.");
            var index = row.Fields["index"].AsInt32(); var branches = row.Fields["branches"].AsReferences();
            if (index == branches.Count) return StateValue.Reference(0);
            state.Entities[id] = row.WithField("index", StateValue.Int32(index + 1)); return StateValue.Reference(branches[index]);
        }
        if (row.Definition != BranchDefinition) throw new ArgumentException("Not a WhenAny awaiter.");
        var source = row.Fields["source"].AsReference(); var token = checked((short)row.Fields["token"].AsInt32());
        if (key == "register")
        {
            if (NativeTaskCompletion.Status(state, source, token) != NativeTaskStatus.Pending) return StateValue.Boolean(true);
            var callback = NativeTaskCompletion.CreateCallback(state, id, Programs.Single(p => p.Id == Prefix + "branch"));
            var invocation = NativeTaskCompletion.OnCompleted(state, source, token, callback);
            if (invocation != 0) throw new InvalidOperationException("A single-threaded registration cannot race completion inside one rule step.");
            return StateValue.Boolean(false);
        }
        if (key != "consume") throw new NotSupportedException(key);
        var value = NativePromiseLifetime.GetResult(state, source, token);
        var group = state.Entities[row.OwnerId];
        if (value.Status != NativeTaskStatus.Succeeded)
            return StateValue.Reference(NativeTaskCompletion.TrySet(state, group.Id, value.Status, errorType: value.ErrorType, errorMessage: value.ErrorMessage, cancellation: value.Cancellation).Invocation);
        var completed = unchecked(group.Fields["completedCount"].AsInt32() + 1);
        state.Entities[group.Id] = group.WithField("completedCount", StateValue.Int32(completed));
        return StateValue.Reference(completed == 1 ? NativeTaskCompletion.TrySet(state, group.Id, NativeTaskStatus.Succeeded, row.Fields["index"]).Invocation : 0);
    }
}
