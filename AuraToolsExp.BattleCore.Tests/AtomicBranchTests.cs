using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class AtomicBranchTests
{
    internal static int Run()
    {
        var source = VitalRuleTests.CreateSnapshot(); var checks = 0;
        void Check(bool yes, string why) { if (!yes) throw new InvalidOperationException(why); checks++; }
        var program = new RuleProgram("test:transaction", Array.Empty<string>(), new[] {
            new RuleInstruction(RuleCode.Invoke, key: "change"), new RuleInstruction(RuleCode.Return) });
        var faults = new Action<SnapshotBuilder>[] {
            s => { s.Entities[5] = s.Entities[5].WithField("test", StateValue.Int32(1)); throw new InvalidOperationException("native fault"); },
            s => s.Entities[5] = s.Entities[5].WithField("bad", StateValue.Reference(999999)),
            s => s.Entities.Remove(5),
            s => s.Entities[2] = new StateEntity(2, EntityKind.Unit, "test", 0, StateLifetime.Battle, new Dictionary<string, StateValue>()),
            s => s.RandomAliases["invalid"] = int.MaxValue,
            s => s.Zones.Add(new CardZone(5, CardZoneKind.Hand, new long[] { 6 })),
            s => s.Entities.Clear()
        };
        foreach (var fault in faults)
        {
            var vm = RuleMachine.Start(source, new[] { program }, program.Id, 5, Array.Empty<StateValue>(), "atomic",
                new Dictionary<string, RulePrimitive> { ["change"] = (s, _) => { fault(s); return null; } });
            Check(vm.Advance(100).Kind == RuleAdvanceKind.Faulted, "Invalid primitive must fail atomically.");
            var after = vm.Snapshot();
            Check(after.Entities.Count == source.Entities.Count && after.Entities.Single(e => e.Id == 5).Fields.Count == source.Entities.Single(e => e.Id == 5).Fields.Count,
                "Failed primitive cannot publish an edited or deleted entity.");
            Check(!after.RandomAliases.ContainsKey("invalid"), "Random aliases roll back with the transaction.");
        }
        var left = source.Fork(); var right = source.Fork();
        left.Entities[5] = left.Entities[5].WithField("fork", StateValue.Reference(6));
        right.Entities[6] = right.Entities[6].WithField("fork", StateValue.Reference(5));
        Check(!right.Entities[5].Fields.ContainsKey("fork") && !left.Entities[6].Fields.ContainsKey("fork"), "Independent branch indexes do not share mutation.");
        var damaged = left.Build().Fork(); damaged.Entities.Remove(6);
        try { damaged.Build(); throw new InvalidOperationException("Dangling deletion accepted."); } catch (ArgumentException) { checks++; }
        return checks;
    }
}
