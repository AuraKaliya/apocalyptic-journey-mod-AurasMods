using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Cysharp.Threading.Tasks;

namespace AuraToolsBattleProbe;

public static class WaitUntilScenario
{
    public static int Verify(BattleSnapshot original)
    {
        var root = original.Entities.Single(e => e.Kind == EntityKind.Battle).Id;
        var source = new BattleSnapshot(original.Rules, original.Execution, DecisionBoundary.PostAction,
            original.Entities.Where(e => e.Kind == EntityKind.Adventure || e.Kind == EntityKind.Battle || e.Kind == EntityKind.Interaction || e.Kind == EntityKind.ControlBudget)
                .Select(e => new StateEntity(e.Id, e.Kind, e.Definition, 0, e.Lifetime, new Dictionary<string, StateValue>())),
            Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        foreach (var mode in new[] { "wait-then-ready", "ready", "fault", "cancel-fault", "argument-fault", "cancelled" })
        {
            var state = source.Fork(); var actualCalls = 0; var callbacks = 0;
            var predicate = new RuleProgram("test:wait-until-predicate", new[] { "owner" }, new[] {
                new RuleInstruction(RuleCode.Invoke, key: "test.count", arguments: new[] { "owner" }),
                new RuleInstruction(RuleCode.Invoke, "ready", key: "test.predicate", arguments: new[] { "owner" }), new RuleInstruction(RuleCode.Return, input: "ready") });
            var callback = new RuleProgram("test:wait-until-complete", new[] { "owner" }, new[] {
                new RuleInstruction(RuleCode.Invoke, key: "test.complete", arguments: new[] { "owner" }), new RuleInstruction(RuleCode.Return) });
            var programs = NativeAsyncPrograms.All.Concat(new[] { predicate, callback }).ToDictionary(p => p.Id);
            var bindings = NativeAsyncPrograms.Bind(id => programs[id]).Concat(new[] {
                new KeyValuePair<string, RulePrimitive>("test.count", (s, a) => {
                    var row = s.Entities[a[0].AsReference()]; var n = row.Fields.TryGetValue("predicateCalls", out var value) ? value.AsInt32() + 1 : 1;
                    s.Entities[row.Id] = row.WithField("predicateCalls", StateValue.Int32(n)); return null;
                }),
                new KeyValuePair<string, RulePrimitive>("test.predicate", (s, a) => {
                    if (mode == "fault") throw new NullReferenceException("predicate-failure");
                    if (mode == "cancel-fault") throw new OperationCanceledException("predicate-cancelled");
                    if (mode == "argument-fault") throw new NativeRuleFaultException("predicate-argument", typeof(ArgumentException).FullName!);
                    return StateValue.Boolean(mode != "wait-then-ready" || s.Entities[a[0].AsReference()].Fields["predicateCalls"].AsInt32() == 3);
                }),
                new KeyValuePair<string, RulePrimitive>("test.complete", (s, a) => {
                    var row = s.Entities[a[0].AsReference()]; s.Entities[row.Id] = row.WithField("callbacks", StateValue.Int32(row.Fields.TryGetValue("callbacks", out var value) ? value.AsInt32() + 1 : 1)); return null;
                }) }).ToArray();
            var token = state.Entities.Keys.Max() + 1;
            state.Entities[token] = new StateEntity(token, EntityKind.StateBlock, "aura:cancellation-source/v1", root, StateLifetime.Continuation,
                new Dictionary<string, StateValue> { ["requested"] = StateValue.Boolean(mode == "cancelled") });
            var task = NativeWaitPromise.Create(state, root, predicate, token);
            NativeAsyncPrograms.BindCompletion(state, task, callback);
            var runner = NativePlayerLoop.Create(state, root, "Update"); NativePlayerLoop.Add(state, runner, task);
            var type = typeof(UniTask).GetNestedType("WaitUntilPromise", BindingFlags.NonPublic)!;
            var native = Activator.CreateInstance(type, true)!;
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            type.GetField("predicate", flags)!.SetValue(native, (Func<bool>)(() => {
                actualCalls++;
                if (mode == "fault") throw new NullReferenceException("predicate-failure");
                if (mode == "cancel-fault") throw new OperationCanceledException("predicate-cancelled");
                if (mode == "argument-fault") throw new ArgumentException("predicate-argument");
                return mode != "wait-then-ready" || actualCalls == 3;
            }));
            type.GetField("cancellationToken", flags)!.SetValue(native, new CancellationToken(mode == "cancelled"));
            type.GetMethod("OnCompleted")!.Invoke(native, new object?[] { (Action<object>)(_ => callbacks++), null, (short)0 });
            var restores = 0;
            for (var frame = 0; frame < (mode == "wait-then-ready" ? 3 : 1); frame++)
            {
                var machine = EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programs.Values, NativeAsyncPrograms.Prefix + "runner-tick", runner,
                    new[] { StateValue.Reference(runner), StateValue.Int32(frame), StateValue.Float32(.02f), StateValue.Float32(.02f) }, bindings);
                RuleAdvanceResult progress;
                do
                {
                    progress = machine.Advance(1);
                    if (progress.Kind == RuleAdvanceKind.BudgetIncomplete) { machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs.Values, bindings); restores++; }
                } while (progress.Kind == RuleAdvanceKind.BudgetIncomplete);
                Check(progress.Kind == RuleAdvanceKind.Completed, "Saved WaitUntil tick completes: " + progress.Kind + ":" + progress.Detail);
                state = machine.Snapshot().Fork();
                var actualKeep = (bool)type.GetMethod("MoveNext")!.Invoke(native, null)!;
                var nativeStatus = type.GetMethod("UnsafeGetStatus")!.Invoke(native, null)!.ToString();
                var savedStatus = NativeTaskCompletion.Status(state, task, 0).ToString();
                Check(nativeStatus == (savedStatus == "Cancelled" ? "Canceled" : savedStatus), "WaitUntil native result matches saved predicate outcome");
                Check(actualKeep == (state.Entities[runner].Fields["tail"].AsInt32() != 0), "Completed native WaitUntil leaves its runner slot");
                var calls = state.Entities[root].Fields.TryGetValue("predicateCalls", out var called) ? called.AsInt32() : 0;
                Check(actualCalls == calls, "Cancellation and completion preserve exact predicate call count: " + mode + "/" + frame + "/native=" + actualCalls + "/saved=" + calls);
                Check(callbacks == (state.Entities[root].Fields.TryGetValue("callbacks", out var count) ? count.AsInt32() : 0), "WaitUntil completion executes exactly once");
            }
            Check(restores > 10 && NativeTaskCompletion.PendingInvocations(state).Count == 0, "Native WaitUntil callback drains across per-instruction restoration");
            // Observe the boxed core without returning this isolated promise to the native global pool.
            var nativeCore = type.GetField("core", flags)!.GetValue(native)!; var error = "";
            try { nativeCore.GetType().GetMethod("GetResult")!.Invoke(nativeCore, new object[] { (short)0 }); }
            catch (TargetInvocationException failure) { error = failure.InnerException!.GetType().FullName!; }
            Check(error == NativeTaskCompletion.GetResult(state, task, 0).ErrorType, "WaitUntil preserves native fault/cancellation identity");
        }
        return checks;
    }
}
