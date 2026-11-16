using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class RoleWatcherTests
{
    internal static int Run(BattleSnapshot source)
    {
        var checks = 0;
        void Check(bool result, string message) { if (!result) throw new InvalidOperationException(message); checks++; }
        var state = source.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        state.Entities[1] = state.Entities[1].WithField(NativeRoleWatchers.Subscriptions, StateValue.References(new long[] { 20001, 20002, 20001 }))
            .WithField(NativeDifficultyPrograms.CultureField, StateValue.Text("en-US")).WithField("role/money", StateValue.Int32(31));
        state.Entities[5] = state.Entities[5].WithField("handlers/items", StateValue.References(new long[] { 20001, 20002 })).WithField("handlers/count", StateValue.Int32(2));
        var clear = new RuleProgram("watch:clear", new[] { "owner" }, new[] {
            new RuleInstruction(RuleCode.Invoke, key: "test:clear", arguments: new[] { "owner" }), new RuleInstruction(RuleCode.Return) });
        var observe = new RuleProgram("watch:observe", new[] { "owner", "value" }, new[] {
            new RuleInstruction(RuleCode.WriteField, input: "owner", other: "value", key: "observed"),
            new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 100 })),
            new RuleInstruction(RuleCode.Choice, input: "choices"), new RuleInstruction(RuleCode.Return) });
        foreach (var id in new long[] { 20001, 20002 }) state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeRoleWatchers.HandlerDefinition, 1, StateLifetime.Adventure, new Dictionary<string, StateValue>());
        foreach (var id in new long[] { 20001, 20002 }) state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeRoleWatchers.HandlerDefinition, 1, StateLifetime.Adventure,
            new Dictionary<string, StateValue> { ["property"] = StateValue.Text("Money"), ["argument"] = StateValue.Text(id == 20001 ? "none" : "int"),
                ["action"] = StateValue.Reference(CilHeap.CreateDelegate(state, id == 20001 ? clear : observe, 5, id == 20001 ? 0 : 1)) });
        var programs = NativeRoleWatchers.Programs.Concat(new[] { clear, observe }).ToArray();
        var primitives = NativeRoleWatchers.Bindings.Concat(new Dictionary<string, RulePrimitive> { ["test:clear"] = (s, a) => { NativeRoleWatchers.Clear(s, a[0].AsReference()); return null; } }).ToArray();
        var machine = RuleMachine.Start(state.Build(), programs, NativeRoleWatchers.NotifyProgram, 1, new[] { StateValue.Text("Money") }, "notify", primitives);
        while (true)
        {
            var progress = machine.Advance(1); if (progress.Kind == RuleAdvanceKind.AwaitingSelection) break;
            Check(progress.Kind == RuleAdvanceKind.BudgetIncomplete, progress.Detail);
            machine = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs, primitives);
        }
        var pending = machine.Snapshot();
        Check(pending.Entities.Single(e => e.Id == 5).Fields["observed"].AsInt32() == 31, "A removed subscriber still runs in the notification's captured invocation list");
        Check(pending.Entities.Single(e => e.Id == 1).Fields[NativeRoleWatchers.Subscriptions].AsReferences().SequenceEqual(new long[] { 20001 }), "Delegate removal removes the last matching occurrence in order");
        Check(pending.Entities.Single(e => e.Id == 5).Fields["handlers/count"].AsInt32() == 0, "Executor clear drains its own nonempty handlers");
        machine.Resume(machine.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>());
        Check(machine.Advance(100).Kind == RuleAdvanceKind.Completed, "Remaining notification tail drains after selection without resurrecting removed handlers");
        Check(state.Entities[5].Fields["handlers/count"].AsInt32() == 2, "Observer cleanup preserves its captured source branch");
        return checks;
    }
}
