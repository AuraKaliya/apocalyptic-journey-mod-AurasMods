using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Cysharp.Threading.Tasks;

namespace AuraToolsBattleProbe;

public static class WhenAnyScenario
{
    public static int Verify(BattleSnapshot original)
    {
        var source = new BattleSnapshot(original.Rules, original.Execution, DecisionBoundary.PostAction,
            original.Entities.Where(e => e.Kind == EntityKind.Adventure || e.Kind == EntityKind.Battle || e.Kind == EntityKind.Interaction || e.Kind == EntityKind.ControlBudget)
                .Select(e => new StateEntity(e.Id, e.Kind, e.Definition, 0, e.Lifetime, new Dictionary<string, StateValue>())),
            Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var owner = source.Entities.Single(e => e.Kind == EntityKind.Battle).Id; var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        var nativeSourceType = typeof(UniTask).Assembly.GetType("Cysharp.Threading.Tasks.UniTaskCompletionSource", true)!;
        var nativeGroupType = typeof(UniTask).GetNestedType("WhenAnyPromise", BindingFlags.NonPublic)!;
        foreach (var order in new[] { new[] { 0, 1, 2 }, new[] { 2, 0, 1 }, new[] { 1, 2, 0 } })
        foreach (var initial in new[] { -1, 0, 2 })
        foreach (var errorAt in new[] { -1, 0, 1 })
        foreach (var cancelled in new[] { false, true })
        {
            var state = source.Fork();
            var natives = Enumerable.Range(0, 3).Select(_ => Activator.CreateInstance(nativeSourceType)!).ToArray();
            var sources = new long[3]; var nativeTasks = Array.CreateInstance(typeof(UniTask), 3);
            for (var i = 0; i < 3; i++)
            {
                sources[i] = state.Entities.Keys.Max() + 1;
                state.Entities[sources[i]] = new StateEntity(sources[i], EntityKind.PendingEffect, "test:manual-source", owner, StateLifetime.Continuation, new Dictionary<string, StateValue>());
                NativeTaskCompletion.Initialize(state, sources[i], StateValue.Reference(0));
                nativeTasks.SetValue(nativeSourceType.GetProperty("Task")!.GetValue(natives[i]), i);
            }
            var callback = new RuleProgram("test:when-any-finished", new[] { "owner" }, new[] {
                new RuleInstruction(RuleCode.Invoke, key: "test.finished", arguments: new[] { "owner" }), new RuleInstruction(RuleCode.Return) });
            var programs = NativeAsyncPrograms.All.Concat(new[] { callback }).ToDictionary(p => p.Id);
            var bindings = NativeAsyncPrograms.Bind(id => programs[id]).Concat(new[] { new KeyValuePair<string, RulePrimitive>("test.finished", (s, a) => {
                var row = s.Entities[a[0].AsReference()]; s.Entities[row.Id] = row.WithField("finished", StateValue.Int32(row.Fields.TryGetValue("finished", out var old) ? old.AsInt32() + 1 : 1)); return null;
            }) }).ToArray();
            void Run(string entry, long argument)
            {
                var machine = EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programs.Values, entry, owner, new[] { StateValue.Reference(argument) }, bindings);
                RuleAdvanceResult progress;
                do
                {
                    progress = machine.Advance(1);
                    if (progress.Kind == RuleAdvanceKind.BudgetIncomplete) machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs.Values, bindings);
                } while (progress.Kind == RuleAdvanceKind.BudgetIncomplete);
                if (progress.Kind != RuleAdvanceKind.Completed) throw new InvalidOperationException("WhenAny program: " + progress.Kind + ":" + progress.Detail);
                state = machine.Snapshot().Fork();
            }
            void Complete(int index)
            {
                var fault = index == errorAt;
                nativeSourceType.GetMethod(fault ? cancelled ? "TrySetCanceled" : "TrySetException" : "TrySetResult")!.Invoke(natives[index],
                    fault ? new object[] { cancelled ? (object)new CancellationToken(true) : new NullReferenceException("when-any-fault") } : null);
                var completed = NativeTaskCompletion.TrySet(state, sources[index], fault ? cancelled ? NativeTaskStatus.Cancelled : NativeTaskStatus.Faulted : NativeTaskStatus.Succeeded,
                    StateValue.Reference(0), typeof(NullReferenceException).FullName!, "when-any-fault");
                if (completed.Invocation != 0) Run(NativeAsyncPrograms.Prefix + "completion", completed.Invocation);
            }
            if (initial >= 0) Complete(initial);
            var native = Activator.CreateInstance(nativeGroupType, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { nativeTasks, 3 }, null)!;
            var group = NativeWhenAny.Create(state, owner, sources, new short[3]); Run(NativeWhenAny.Prefix + "register", group);
            var nativeCallbacks = 0;
            nativeGroupType.GetMethod("OnCompleted")!.Invoke(native, new object?[] { (Action<object>)(_ => nativeCallbacks++), null, (short)0 });
            var invocation = NativeTaskCompletion.OnCompleted(state, group, 0, NativeTaskCompletion.CreateCallback(state, owner, callback));
            if (invocation != 0) Run(NativeAsyncPrograms.Prefix + "completion", invocation);
            void Compare()
            {
                var status = nativeGroupType.GetMethod("GetStatus")!.Invoke(native, new object[] { (short)0 })!.ToString();
                var expected = NativeTaskCompletion.Status(state, group, 0).ToString();
                Check(status == (expected == "Cancelled" ? "Canceled" : expected), "WhenAny result/failure follows native completion order");
                Check((int)nativeGroupType.GetField("completedCount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(native)! == state.Entities[group].Fields["completedCount"].AsInt32(), "WhenAny still consumes successful losing tasks");
                Check(nativeCallbacks == (state.Entities[owner].Fields.TryGetValue("finished", out var value) ? value.AsInt32() : 0), "WhenAny parent continuation is delivered exactly once");
            }
            Compare();
            foreach (var index in order) if (index != initial) { Complete(index); Compare(); }
            var error = ""; object? result = null;
            try { result = nativeGroupType.GetMethod("GetResult")!.Invoke(native, new object[] { (short)0 }); }
            catch (TargetInvocationException fault) { error = fault.InnerException!.GetType().FullName!; }
            var saved = NativeTaskCompletion.GetResult(state, group, 0);
            Check(error == saved.ErrorType && (error.Length != 0 || (int)result! == saved.Value.AsInt32()), "WhenAny winner index and fault type match native");
            Check(NativeTaskCompletion.PendingInvocations(state).Count == 0, "All winner and loser completion obligations drain");
        }
        return checks;
    }
}
