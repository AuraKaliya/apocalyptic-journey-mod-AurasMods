using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class ScriptDefenceContinuationTests
{
    private sealed class Effects : INativeScriptCombatEffects
    {
        internal SnapshotBuilder State = null!;
        public NativeDamageType DamageType(string name) => throw new NotSupportedException();
        public void Enqueue(string name, long owner, IReadOnlyDictionary<string, StateValue> values) => NativeCommandQueue.Enqueue(State, name, owner, values);
        public bool TrySendOnline(long owner, string method, IReadOnlyList<string> arguments) => false;
        public void Emit(string name, string type, IReadOnlyDictionary<string, StateValue> data) => throw new InvalidOperationException("No synchronous callbacks are permitted.");
        public void RolePropertyChanged(string property) => throw new InvalidOperationException();
        public void UpdateStatus(long owner) => throw new InvalidOperationException();
        public void Resurrect(long owner, int percent) => throw new InvalidOperationException();
        public void ScheduleAfterHit(long owner) => throw new InvalidOperationException();
        public void CheckAllBuff(long owner, string reduction) => throw new InvalidOperationException();
        public int WrappedDefault() => throw new InvalidOperationException();
        public int DirectRange(int min, int max) => throw new InvalidOperationException();
    }
    internal static int Run()
    {
        var state = VitalRuleTests.CreateSnapshot().Fork();
        state.Entities[2] = state.Entities[2].WithField("transport/sender", StateValue.Text("p"));
        state.Entities[5] = state.Entities[5].WithField("unit/isOtherObj", StateValue.Boolean(false));
        state.Entities[6] = state.Entities[6].WithField("unit/isOtherObj", StateValue.Boolean(true));
        state.Entities[100] = new StateEntity(100, EntityKind.StateBlock, "native:ScriptExecutor", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["Self"] = StateValue.Reference(5), ["status"] = StateValue.Reference(0), ["ObjectList"] = StateValue.Reference(101) });
        state.Entities[101] = new StateEntity(101, EntityKind.StateBlock, NativeStatusLists.Definition, 100, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["items"] = StateValue.References(new long[] { 5, 6 }), ["version"] = StateValue.Int32(0) });
        var callback = new RuleProgram("test:defence-callback", Array.Empty<string>(), new[] {
            new RuleInstruction(RuleCode.Invoke, key: "test:change-shared-arguments"), new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 5 })),
            new RuleInstruction(RuleCode.Choice, input: "choices"), new RuleInstruction(RuleCode.Return) });
        var programs = NativeVitalPrograms.All.Append(callback).ToArray();
        var primitives = NativeVitalRuntime.Bind(s => new Effects { State = s }).Concat(NativeScriptDefenceRuntime.Bind(s => new Effects { State = s }))
            .Concat(NativeScriptDamageRuntime.Bind(s => new Effects { State = s })).Append(new KeyValuePair<string, RulePrimitive>("test:change-shared-arguments", (s, _) => {
                var arguments = s.Entities.Values.Single(e => e.Definition == "native:ScriptArguments");
                s.Entities[arguments.Id] = arguments.WithField("0", StateValue.Text((int.Parse(arguments.Fields["0"].AsText()) + 1).ToString()));
                NativeStatusLists.ReplaceContents(s, 101, Array.Empty<long>()); return null;
            })).ToArray();
        var registry = new EventRegistryState(new[] { "p", "e" }.Select((id, i) => new EventGroupState("ScriptExecute" + id,
            new[] { new EventOwnerState(5 + i, false, new[] { new EventBodyState(new RuleEventBody(500 + i, callback.ContinuationKey, 0, "ScriptExecuteData"), false) }) }, Array.Empty<int>())), Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var machine = EventRuleMachine.StartProgram(state.Build(), registry, programs, NativeVitalPrograms.Prefix + "script-defence", 5, new[] { StateValue.Reference(100), StateValue.Text("2") }, primitives);
        var selections = 0; var restores = 0; var complete = false;
        for (var i = 0; i < 1000; i++)
        {
            var progress = machine.Advance(1); if (progress.Kind == RuleAdvanceKind.Completed) { complete = true; break; }
            if (progress.Kind != RuleAdvanceKind.BudgetIncomplete && progress.Kind != RuleAdvanceKind.AwaitingSelection) throw new InvalidOperationException(progress.Kind + ":" + progress.Detail);
            machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs, primitives); restores++;
            if (machine.PendingChoice != null) { selections++; machine.Resume(machine.PendingChoice.Id, SelectionEndReason.UserCancelled, Array.Empty<long>()); }
        }
        var after = machine.Snapshot().Fork();
        if (!complete || selections != 3 || restores < 50 || machine.Faults.Count != 0) throw new InvalidOperationException("Every nested defence callback must resume without replay or swallowed failure.");
        if (after.Entities[5].Fields["status/defend"].AsInt32() != 14 || after.Entities[6].Fields["status/defend"].AsInt32() != 15) throw new InvalidOperationException("Shared callback argument mutations must affect each target while retaining the original target snapshot.");
        if (after.Entities[100].Fields["status"].AsReference() != 0 || after.Entities[101].Fields["items"].AsReferences().Count != 0) throw new InvalidOperationException("Finally must clear the target scope without undoing callback mutations.");
        if (NativeCommandQueue.Read(after).Count != 2) throw new InvalidOperationException("Defence setters must issue exactly one command per target.");
        return 4;
    }
}
