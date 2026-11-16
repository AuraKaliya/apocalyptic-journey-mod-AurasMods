using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class DeferredScopeTests
{
    internal static int Run(BattleSnapshot source)
    {
        var initial = source.Fork(); initial.Frames.Clear(); initial.Boundary = DecisionBoundary.Action; source = initial.Build();
        var checks = 0;
        void Check(bool result, string message) { if (!result) throw new InvalidOperationException(message); checks++; }
        RuleProgram Program(bool fail, bool unsupported = false) => new("scope", new[] { "owner" }, new[] {
            new RuleInstruction(RuleCode.Constant, "empty", value: StateValue.Reference(0)),
            new RuleInstruction(RuleCode.DeferFieldWrite, input: "owner", other: "empty", key: "scope/target"),
            new RuleInstruction(RuleCode.WriteField, input: "owner", other: "owner", key: "scope/target"),
            new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 100 })),
            new RuleInstruction(RuleCode.Choice, input: "choices"),
            fail ? new RuleInstruction(RuleCode.Invoke, key: unsupported ? "missing" : "fault") : new RuleInstruction(RuleCode.Return),
            new RuleInstruction(RuleCode.Return) });
        foreach (var mode in new[] { 0, 1, 2 })
        {
            var program = Program(mode != 0, mode == 2);
            Check(program.SchemaVersion == 5 && RuleProgramJson.Decode(RuleProgramJson.Encode(program)).Fingerprint == program.Fingerprint, "Deferred writes require and round-trip rule schema 5");
            var primitives = new Dictionary<string, RulePrimitive> { ["fault"] = (s, a) => throw new NullReferenceException("native fault") };
            var machine = RuleMachine.Start(source, new[] { program }, program.Id, 5, new[] { StateValue.Reference(5) }, "scope", primitives);
            while (true)
            {
                var result = machine.Advance(1);
                if (result.Kind == RuleAdvanceKind.AwaitingSelection) break;
                Check(result.Kind == RuleAdvanceKind.BudgetIncomplete, result.Detail);
                machine = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), new[] { program }, primitives);
            }
            Check(machine.Snapshot().Entities.Single(e => e.Id == 5).Fields["scope/target"].AsReference() == 5, "Selection does not execute the enclosing finally");
            machine.Resume(machine.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>());
            var done = machine.Advance(100);
            Check(done.Kind == (mode == 0 ? RuleAdvanceKind.Completed : mode == 1 ? RuleAdvanceKind.Faulted : RuleAdvanceKind.Unsupported), done.Detail);
            Check(machine.Snapshot().Entities.Single(e => e.Id == 5).Fields["scope/target"].AsReference() == (mode == 2 ? 5 : 0), "Only return/native faults unwind the scope; unsupported remains incomplete");
            if (mode != 0)
            {
                var restored = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), new[] { program }, primitives);
                Check(restored.Advance(100).Kind == done.Kind, "A halted scope cannot rerun cleanup after restoration");
            }
        }
        return checks;
    }
}
