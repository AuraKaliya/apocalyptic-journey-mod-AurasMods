using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

/// <summary>End-to-end saved rule dispatch over owned scheduler graphs; not certification of opaque live coroutines.</summary>
public static class AsyncRuleScenario
{
    public static int Verify(BattleSnapshot source)
    {
        source = new BattleSnapshot(source.Rules, source.Execution, DecisionBoundary.PostAction,
            source.Entities.Where(e => e.Kind == EntityKind.Adventure || e.Kind == EntityKind.Battle || e.Kind == EntityKind.Interaction || e.Kind == EntityKind.ControlBudget)
                .Select(e => new StateEntity(e.Id, e.Kind, e.Definition, 0, e.Lifetime, new Dictionary<string, StateValue>())),
            Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var state = source.Fork(); var owner = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id;
        var runner = NativePlayerLoop.Create(state, owner, "Update"); var yielder = NativeContinuationQueue.Create(state, owner, "Update");
        var finish = new RuleProgram("test:async-finish", new[] { "owner" }, new[] {
            new RuleInstruction(RuleCode.Invoke, key: "test.finish", arguments: new[] { "owner" }), new RuleInstruction(RuleCode.Return) });
        var start = new RuleProgram("test:async-start", new[] { "owner" }, new[] {
            new RuleInstruction(RuleCode.Invoke, key: "test.start", arguments: new[] { "owner" }), new RuleInstruction(RuleCode.Return) });
        var programs = NativeAsyncPrograms.All.Concat(new[] { start, finish }).ToDictionary(p => p.Id);
        var primitives = NativeAsyncPrograms.Bind(id => programs[id]).Concat(new[] {
            new KeyValuePair<string, RulePrimitive>("test.start", (s, a) => {
                var root = s.Entities[owner]; s.Entities[owner] = root.WithField("test/starts", StateValue.Int32(root.Fields.TryGetValue("test/starts", out var old) ? old.AsInt32() + 1 : 1));
                var task = NativeDelayPromise.Create(s, owner, NativeDelayKind.Frames, 20);
                NativeAsyncPrograms.BindCompletion(s, task, finish); NativePlayerLoop.Add(s, runner, task);
                NativeContinuationQueue.Enqueue(s, yielder, task); return null;
            }),
            new KeyValuePair<string, RulePrimitive>("test.finish", (s, a) => {
                var root = s.Entities[owner]; s.Entities[owner] = root.WithField("test/finishes", StateValue.Int32(root.Fields.TryGetValue("test/finishes", out var old) ? old.AsInt32() + 1 : 1)); return null;
            }) }).ToArray();
        var first = NativeDelayPromise.Create(state, owner, NativeDelayKind.Frames, 20);
        NativeAsyncPrograms.BindCompletion(state, first, start); NativePlayerLoop.Add(state, runner, first);
        var checks = 0; var restores = 0;
        void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); checks++; }
        EventRuleMachine Tick(long queue, bool yield)
        {
            var machine = EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programs.Values,
                NativeAsyncPrograms.Prefix + (yield ? "yield-tick" : "runner-tick"), queue,
                new[] { StateValue.Reference(queue), StateValue.Int32(20), StateValue.Float32(.02f), StateValue.Float32(.04f) }, primitives);
            for (var n = 0; n < 2000; n++)
            {
                var progress = machine.Advance(1);
                if (progress.Kind == RuleAdvanceKind.Completed) { state = machine.Snapshot().Fork(); return machine; }
                if (progress.Kind != RuleAdvanceKind.BudgetIncomplete) throw new InvalidOperationException(progress.Kind + ":" + progress.Detail);
                machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs.Values, primitives); restores++;
            }
            throw new InvalidOperationException("Async rule tick did not drain.");
        }
        Tick(runner, false);
        Check(state.Entities[owner].Fields["test/starts"].AsInt32() == 1 && !state.Entities[owner].Fields.ContainsKey("test/finishes"), "Reentrant delay does not execute in the registering tick");
        NativeSnapshotReachability.Collect(state);
        Check(state.Entities.ContainsKey(runner) && state.Entities.ContainsKey(yielder) && state.Entities[runner].Fields["tail"].AsInt32() == 1, "World roots retain pending schedulers and tasks across collection");
        Tick(yielder, true);
        Check(state.Entities[owner].Fields["test/finishes"].AsInt32() == 1, "Separate Yield domain delivers its callback through the saved VM");
        Tick(runner, false);
        Check(state.Entities[owner].Fields["test/finishes"].AsInt32() == 2 && state.Entities[owner].Fields["test/starts"].AsInt32() == 1, "Next tick drains the independently retained delay exactly once");
        Check(restores > 50 && state.Entities[runner].Fields["tail"].AsInt32() == 0, "Every instruction can resume through callback completion and final queue drain");
        var bad = NativeDelayPromise.Create(state, owner, NativeDelayKind.Frames, 20);
        NativeAsyncPrograms.BindCompletion(state, bad, new RuleProgram(start.Id, new[] { "owner" }, new[] { new RuleInstruction(RuleCode.Return) })); NativePlayerLoop.Add(state, runner, bad);
        var original = SnapshotCodec.SemanticFingerprint(state.Build());
        var rejected = EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programs.Values, NativeAsyncPrograms.Prefix + "runner-tick", runner,
            new[] { StateValue.Reference(runner), StateValue.Int32(20), StateValue.Float32(.02f), StateValue.Float32(.04f) }, primitives).Advance(100);
        Check(rejected.Kind == RuleAdvanceKind.Unsupported && original == SnapshotCodec.SemanticFingerprint(state.Build()), "Changed continuation fingerprint blocks admission without mutating the source world");
        return checks;
    }
}
