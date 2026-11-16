using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class AsyncFailureTests
{
    internal static int Run()
    {
        var checks = 0;
        foreach (var yieldQueue in new[] { false, true })
        foreach (var unsupported in new[] { false, true })
        {
            var state = VitalRuleTests.CreateSnapshot().Fork(); var owner = 2L;
            var fail = new RuleProgram("test:async-failure", new[] { "owner" }, new[] {
                new RuleInstruction(RuleCode.Invoke, key: unsupported ? "test.unbound" : "test.native-fault"), new RuleInstruction(RuleCode.Return) });
            var finish = new RuleProgram("test:async-survivor", new[] { "owner" }, new[] {
                new RuleInstruction(RuleCode.Constant, "true", value: StateValue.Boolean(true)),
                new RuleInstruction(RuleCode.WriteField, input: "owner", other: "true", key: "survived"), new RuleInstruction(RuleCode.Return) });
            var programs = NativeAsyncPrograms.All.Concat(new[] { fail, finish }).ToDictionary(p => p.Id);
            var bindings = NativeAsyncPrograms.Bind(id => programs[id]).Concat(new[] {
                new KeyValuePair<string, RulePrimitive>("test.native-fault", (_, _) => throw new NullReferenceException("native-callback")) }).ToArray();
            var queue = yieldQueue ? NativeContinuationQueue.Create(state, owner, "Update") : NativePlayerLoop.Create(state, owner, "Update");
            foreach (var callback in new[] { fail, finish })
            {
                var item = NativeDelayPromise.Create(state, owner, NativeDelayKind.Frames, 1);
                NativeAsyncPrograms.BindCompletion(state, item, callback);
                if (yieldQueue) NativeContinuationQueue.Enqueue(state, queue, item); else NativePlayerLoop.Add(state, queue, item);
            }
            var machine = EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programs.Values,
                NativeAsyncPrograms.Prefix + (yieldQueue ? "yield-tick" : "runner-tick"), queue,
                new[] { StateValue.Reference(queue), StateValue.Int32(1), StateValue.Float32(.02f), StateValue.Float32(.02f) }, bindings);
            RuleAdvanceResult progress;
            do
            {
                progress = machine.Advance(1);
                if (progress.Kind == RuleAdvanceKind.BudgetIncomplete) machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs.Values, bindings);
            } while (progress.Kind == RuleAdvanceKind.BudgetIncomplete);
            state = machine.Snapshot().Fork();
            if (progress.Kind != (unsupported ? RuleAdvanceKind.Unsupported : RuleAdvanceKind.Completed)) throw new InvalidOperationException(progress.Kind + ":" + progress.Detail); checks++;
            if (state.Entities[owner].Fields.ContainsKey("survived") == unsupported) throw new InvalidOperationException("Only a native caught exception may continue the next scheduler slot."); checks++;
            if (!unsupported)
            {
                var faults = state.Entities[queue].Fields["faults"].AsReferences();
                if (faults.Count != 1 || state.Entities[faults[0]].Fields["type"].AsText() != typeof(NullReferenceException).FullName || NativeTaskCompletion.PendingInvocations(state).Count != 0)
                    throw new InvalidOperationException("Native callback faults must be retained and completion ownership must drain."); checks++;
            }
        }
        return checks;
    }
}
