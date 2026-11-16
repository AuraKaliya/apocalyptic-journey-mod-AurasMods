using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Cysharp.Threading.Tasks;

namespace AuraToolsBattleProbe;

/// <summary>Independent oracle: invoke the actual pinned UniTask runner, never a copied queue algorithm.</summary>
public static class PlayerLoopScenario
{
    private sealed class Item : IPlayerLoopItem
    {
        internal readonly long Id;
        private readonly Func<long, bool> step;
        internal Item(long id, Func<long, bool> step) { Id = id; this.step = step; }
        public bool MoveNext() => step(Id);
    }
    public static int Verify(BattleSnapshot source)
    {
        // The oracle exercises scheduler ownership, not the unrelated live battle graph.
        // Keep only the four required empty roots so per-instruction round trips stay bounded in Unity/Mono.
        source = new BattleSnapshot(source.Rules, source.Execution, DecisionBoundary.PostAction,
            source.Entities.Where(e => e.Kind == EntityKind.Adventure || e.Kind == EntityKind.Battle || e.Kind == EntityKind.Interaction || e.Kind == EntityKind.ControlBudget)
                .Select(e => new StateEntity(e.Id, e.Kind, e.Definition, 0, e.Lifetime, new Dictionary<string, StateValue>())),
            Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var type = typeof(UniTask).Assembly.GetType("Cysharp.Threading.Tasks.Internal.PlayerLoopRunner", true)!;
        var add = type.GetMethod("AddAction")!; var run = type.GetMethod("Run")!; var clear = type.GetMethod("Clear")!;
        var fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var slotField = type.GetField("loopItems", fields)!; var tailField = type.GetField("tail", fields)!;
        var errorField = type.GetField("unhandledExceptionCallback", fields)!;
        var checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException("Native scheduler: " + name); checks++; }
        foreach (var count in new[] { 0, 1, 2, 3, 4, 8, 16, 17, 33 })
        foreach (var mode in Enumerable.Range(0, 6))
        {
            var native = Activator.CreateInstance(type, new object[] { PlayerLoopTiming.Update })!;
            errorField.SetValue(native, (Action<Exception>)(_ => { })); // Suppress Unity logging only on this isolated oracle instance.
            var state = source.Fork(); var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id;
            var runner = NativePlayerLoop.Create(state, battle, "Update");
            state.Entities[battle] = state.Entities[battle].WithField("test/runner", StateValue.Reference(runner));
            var taskIds = new List<long>(); var nativeItems = new Dictionary<long, Item>();
            var nativeTrace = new List<long>(); var coreTrace = new List<long>();
            var nativeVisits = new Dictionary<long, int>(); var coreVisits = new Dictionary<long, int>();
            var tick = 0; var nativeAdded = false; var coreAdded = false;
            for (var i = 0; i < Math.Max(2, count + 1); i++)
            {
                var id = state.Entities.Keys.Max() + 1; taskIds.Add(id);
                state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, "test:runner-item", battle, StateLifetime.Continuation, new Dictionary<string, StateValue>());
            }
            bool Step(long id, bool actual)
            {
                var visits = actual ? nativeVisits : coreVisits; var trace = actual ? nativeTrace : coreTrace;
                trace.Add(id); visits[id] = visits.TryGetValue(id, out var seen) ? seen + 1 : 1;
                var index = taskIds.IndexOf(id);
                if (mode >= 2 && id == taskIds[0] && !(actual ? nativeAdded : coreAdded))
                {
                    if (actual) { nativeAdded = true; add.Invoke(native, new object[] { nativeItems[taskIds.Last()] }); }
                    else { coreAdded = true; NativePlayerLoop.Add(state, runner, taskIds.Last()); }
                    if (mode == 3 || mode == 4)
                    {
                        if (actual) clear.Invoke(native, null); else NativePlayerLoop.Clear(state, runner);
                    }
                }
                if (mode == 5 && (index + visits[id]) % 3 == 0) throw new ArithmeticException("Fixture task failure");
                return mode == 1 ? visits[id] < 3 : mode == 4 || mode == 5 ? (index + tick) % 3 != 0 : mode == 2 && index % 2 != 0 && visits[id] < 2;
            }
            foreach (var id in taskIds) nativeItems.Add(id, new Item(id, item => Step(item, true)));
            for (var i = 0; i < count; i++)
            {
                // Repeated references exercise physical identity rather than unique queue-item assumptions.
                var id = taskIds[mode == 5 && i % 4 == 0 ? 0 : i];
                add.Invoke(native, new object[] { nativeItems[id] }); NativePlayerLoop.Add(state, runner, id);
            }
            for (tick = 0; tick < 5; tick++)
            {
                nativeTrace.Clear(); coreTrace.Clear();
                run.Invoke(native, null);
                NativePlayerLoop.Begin(state, runner);
                var budget = 0;
                while (true)
                {
                    if (++budget > 1000) throw new InvalidOperationException("Scheduler tick did not terminate.");
                    state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
                    var item = NativePlayerLoop.Next(state, runner); if (item == 0) break;
                    var ticket = NativePlayerLoop.Ticket(state, runner);
                    state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
                    Check(NativePlayerLoop.Next(state, runner) == item && NativePlayerLoop.Ticket(state, runner) == ticket, "restore preserves outstanding invocation");
                    bool keep;
                    try { keep = Step(item, false); } catch (ArithmeticException) { keep = false; }
                    state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
                    NativePlayerLoop.Complete(state, runner, ticket, keep);
                    var rejected = false; try { NativePlayerLoop.Complete(state, runner, ticket, keep); } catch (InvalidOperationException) { rejected = true; }
                    Check(rejected, "duplicate completion rejected");
                }
                Check(coreTrace.SequenceEqual(nativeTrace), "callback order count=" + count + " mode=" + mode + " tick=" + tick);
                var actualSlots = ((IPlayerLoopItem[])slotField.GetValue(native)!).Select(x => x == null ? 0 : ((Item)x).Id);
                Check(actualSlots.SequenceEqual(state.Entities[runner].Fields["slots"].AsReferences()), "physical slots, holes and capacity");
                Check((int)tailField.GetValue(native)! == state.Entities[runner].Fields["tail"].AsInt32(), "native tail after reentrant queue drain");
                Check(state.Entities[runner].Fields["queue"].AsReferences().Count == 0 && state.Entities[runner].Fields["phase"].AsText() == "idle", "tick has drained its deferred work");
            }
        }
        return checks;
    }
}
