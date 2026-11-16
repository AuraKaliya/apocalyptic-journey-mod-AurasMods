using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

/// <summary>Runs inside Mono: .NET's replacement CancellationTokenSource is not the native ordering oracle.</summary>
public static class CancellationScenario
{
    public static int Verify(BattleSnapshot original)
    {
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var countField = typeof(CancellationTokenSource).GetField("s_nLists", flags)
            ?? throw new NotSupportedException("Cancellation oracle requires the reviewed Mono implementation.");
        var buckets = (int)countField.GetValue(null)!; var bucket = Thread.CurrentThread.ManagedThreadId % buckets;
        var source = new BattleSnapshot(original.Rules, original.Execution, DecisionBoundary.PostAction,
            original.Entities.Where(e => e.Kind == EntityKind.Adventure || e.Kind == EntityKind.Battle || e.Kind == EntityKind.Interaction || e.Kind == EntityKind.ControlBudget)
                .Select(e => new StateEntity(e.Id, e.Kind, e.Definition, 0, e.Lifetime, new Dictionary<string, StateValue>())),
            Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var owner = source.Entities.Single(e => e.Kind == EntityKind.Battle).Id; var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        foreach (var count in new[] { 2, 5, 17 })
        foreach (var reuse in new[] { false, true })
        foreach (var fail in new[] { false, true })
        foreach (var first in new[] { false, true })
        {
            using var native = new CancellationTokenSource(); var nativeToken = native.Token;
            var trace = new List<int>(); var registrations = new List<CancellationTokenRegistration>(); var savedRegistrations = new List<long>();
            var state = source.Fork(); var cancellation = NativeCancellationSource.Create(state, owner, buckets);
            var programs = NativeAsyncPrograms.All.ToDictionary(p => p.Id);
            for (var i = 0; i <= count; i++)
            {
                var code = new List<RuleInstruction> { new(RuleCode.Constant, "index", value: StateValue.Int32(i)),
                    new(RuleCode.Invoke, key: "test.record", arguments: new[] { "owner", "index" }) };
                if (fail && i % 3 == 0) code.Add(new RuleInstruction(RuleCode.Invoke, key: "test.throw"));
                code.Add(new RuleInstruction(RuleCode.Return));
                var program = new RuleProgram("test:cancellation/" + i, new[] { "owner" }, code); programs.Add(program.Id, program);
            }
            var bindings = NativeAsyncPrograms.Bind(id => programs[id]).Concat(new[] {
                new KeyValuePair<string, RulePrimitive>("test.record", (s, a) => { var row = s.Entities[a[0].AsReference()];
                    var old = row.Fields.TryGetValue("trace", out var value) ? value.AsText() : "";
                    s.Entities[row.Id] = row.WithField("trace", StateValue.Text(old + a[1].AsInt32() + ",")); return null; }),
                new KeyValuePair<string, RulePrimitive>("test.throw", (_, _) => throw new NullReferenceException("cancel-callback")) }).ToArray();
            void Register(int index)
            {
                registrations.Add(nativeToken.Register(() => { trace.Add(index); if (fail && index % 3 == 0) throw new NullReferenceException("cancel-callback"); }));
                var callback = NativeTaskCompletion.CreateCallback(state, owner, programs["test:cancellation/" + index]);
                var registration = NativeCancellationSource.Register(state, cancellation, callback, bucket);
                if (registration.Invocation != 0) throw new InvalidOperationException("Unexpected completion before cancellation.");
                savedRegistrations.Add(registration.Registration);
            }
            for (var i = 0; i < count; i++) Register(i);
            if (reuse)
            {
                registrations[0].Dispose(); NativeCancellationSource.Unregister(state, savedRegistrations[0]);
                if (count > 2) { registrations[2].Dispose(); NativeCancellationSource.Unregister(state, savedRegistrations[2]); }
                Register(count);
                registrations[0].Dispose(); NativeCancellationSource.Unregister(state, savedRegistrations[0]);
            }
            var nativeErrors = new List<string>();
            try { native.Cancel(first); }
            catch (AggregateException aggregate) { nativeErrors.AddRange(aggregate.InnerExceptions.Select(e => e.GetType().FullName!)); }
            catch (Exception error) { nativeErrors.Add(error.GetType().FullName!); }
            var machine = EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programs.Values, NativeCancellationPrograms.Prefix + "cancel", owner,
                new[] { StateValue.Reference(cancellation), StateValue.Boolean(first) }, bindings);
            RuleAdvanceResult progress; var restores = 0;
            do
            {
                progress = machine.Advance(1);
                if (progress.Kind == RuleAdvanceKind.BudgetIncomplete) { machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs.Values, bindings); restores++; }
            } while (progress.Kind == RuleAdvanceKind.BudgetIncomplete);
            state = machine.Snapshot().Fork(); var saved = state.Entities[cancellation];
            Check(progress.Kind == (nativeErrors.Count == 0 ? RuleAdvanceKind.Completed : RuleAdvanceKind.Faulted), "Cancellation returns or throws at the native boundary");
            Check(state.Entities[owner].Fields["trace"].AsText() == string.Concat(trace.Select(i => i + ",")), "Cancellation sparse slot reuse preserves native callback order");
            Check(saved.Fields["errors"].AsReferences().Select(id => state.Entities[id].Fields["type"].AsText()).SequenceEqual(nativeErrors), "Cancellation first/aggregate error order matches native");
            Check(saved.Fields["state"].AsInt32() == 3 && saved.Fields["executing"].AsReference() == 0 && saved.Fields["requested"].AsBoolean(), "Cancellation finally closes its source even when a callback fails");
            Check(restores > 10 && NativeTaskCompletion.PendingInvocations(state).Count == 0, "Cancellation invocation ownership drains after per-instruction restore");
            foreach (var registration in registrations) registration.Dispose();
        }
        return checks;
    }
}
