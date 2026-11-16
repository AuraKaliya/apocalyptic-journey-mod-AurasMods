using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class GuardedCallTests
{
    internal static int Run()
    {
        var source = VitalRuleTests.CreateSnapshot(); var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        foreach (var failure in new[] { "native", "unsupported", "internal", "success" })
        {
            var callee = new RuleProgram("guarded:callee", new[] { "owner" }, new[] {
                new RuleInstruction(RuleCode.DeferInvoke, key: "cleanup", arguments: new[] { "owner" }),
                new RuleInstruction(RuleCode.Invoke, "result", key: "operation"), new RuleInstruction(RuleCode.Return, input: "result") });
            var caller = new RuleProgram("guarded:caller", new[] { "owner" }, new[] {
                new RuleInstruction(RuleCode.TryCall, "result", other: "error", key: callee.Id, target: 2, value: StateValue.Text("message"), arguments: new[] { "owner" }),
                new RuleInstruction(RuleCode.Return, input: "result"), new RuleInstruction(RuleCode.Return, input: "error") });
            Check(caller.SchemaVersion == 6 && RuleProgramJson.Decode(RuleProgramJson.Encode(caller)).Fingerprint == caller.Fingerprint, "Guarded calls round-trip with explicit schema 6");
            var programs = new[] { caller, callee };
            var bindings = new Dictionary<string, RulePrimitive> {
                ["operation"] = (_, _) => failure switch { "native" => throw new NullReferenceException("predicate"), "unsupported" => throw new NotSupportedException("unbound"), "internal" => throw new InvalidOperationException("invalid VM"), _ => StateValue.Int32(7) },
                ["cleanup"] = (s, a) => { var row = s.Entities[a[0].AsReference()]; s.Entities[row.Id] = row.WithField("cleanup", StateValue.Int32(row.Fields.TryGetValue("cleanup", out var value) ? value.AsInt32() + 1 : 1)); return null; }
            };
            var machine = RuleMachine.Start(source, programs, caller.Id, 2, new[] { StateValue.Reference(2) }, "guard", bindings);
            RuleAdvanceResult progress;
            do
            {
                progress = machine.Advance(1);
                if (progress.Kind == RuleAdvanceKind.BudgetIncomplete) machine = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs, bindings);
            } while (progress.Kind == RuleAdvanceKind.BudgetIncomplete);
            Check(progress.Kind == (failure == "unsupported" ? RuleAdvanceKind.Unsupported : failure == "internal" ? RuleAdvanceKind.Faulted : RuleAdvanceKind.Completed), "Only native faults reach the declared catch path");
            if (failure == "native") Check(machine.ReturnValue!.AsText() == typeof(NullReferenceException).FullName, "Native fault type reaches the caller");
            if (failure == "success") Check(machine.ReturnValue!.AsInt32() == 7, "Successful guarded call preserves its return value");
            var cleaned = machine.Snapshot().Entities.Single(e => e.Id == 2).Fields.TryGetValue("cleanup", out var count) ? count.AsInt32() : 0;
            Check(cleaned == (failure == "native" || failure == "success" ? 1 : 0), "Callee cleanup runs once on return/native unwind and remains pending on unbound execution");
        }
        return checks;
    }
}
