using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Cysharp.Threading.Tasks;

namespace AuraToolsBattleProbe;

public static class ContinuationQueueScenario
{
    public static int Verify(BattleSnapshot source)
    {
        source = new BattleSnapshot(source.Rules, source.Execution, DecisionBoundary.PostAction,
            source.Entities.Where(e => e.Kind == EntityKind.Adventure || e.Kind == EntityKind.Battle || e.Kind == EntityKind.Interaction || e.Kind == EntityKind.ControlBudget)
                .Select(e => new StateEntity(e.Id, e.Kind, e.Definition, 0, e.Lifetime, new Dictionary<string, StateValue>())),
            Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var type = typeof(UniTask).Assembly.GetType("Cysharp.Threading.Tasks.Internal.ContinuationQueue", true)!;
        var add = type.GetMethod("Enqueue")!; var run = type.GetMethod("Run")!; var clear = type.GetMethod("Clear")!;
        var checks = 0;
        void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException("Continuation queue: " + why); checks++; }
        foreach (var count in new[] { 0, 1, 3, 16, 17, 33 })
        foreach (var mode in new[] { 0, 1, 2, 3 })
        {
            var state = source.Fork(); var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id;
            var queue = NativeContinuationQueue.Create(state, battle, "Update");
            state.Entities[battle] = state.Entities[battle].WithField("test/queue", StateValue.Reference(queue));
            var native = Activator.CreateInstance(type, new object[] { PlayerLoopTiming.Update })!;
            var ids = new List<long>(); var callbacks = new Dictionary<long, Action>(); var coreTrace = new List<long>(); var nativeTrace = new List<long>();
            var nativeAdded = false; var coreAdded = false;
            void Step(long id, bool actual)
            {
                (actual ? nativeTrace : coreTrace).Add(id);
                if (mode == 0 || id != ids[0] || (actual ? nativeAdded : coreAdded)) return;
                if (actual) nativeAdded = true; else coreAdded = true;
                if (mode == 2) { if (actual) clear.Invoke(native, null); else NativeContinuationQueue.Clear(state, queue); }
                if (actual) add.Invoke(native, new object[] { callbacks[ids.Last()] }); else NativeContinuationQueue.Enqueue(state, queue, ids.Last());
                if (mode == 3) { if (actual) clear.Invoke(native, null); else NativeContinuationQueue.Clear(state, queue); }
            }
            for (var i = 0; i < count + 1; i++)
            {
                var id = state.Entities.Keys.Max() + 1; ids.Add(id);
                state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, "test:continuation", battle, StateLifetime.Continuation, new Dictionary<string, StateValue>());
                callbacks.Add(id, () => Step(id, true));
            }
            for (var i = 0; i < count; i++) { add.Invoke(native, new object[] { callbacks[ids[i]] }); NativeContinuationQueue.Enqueue(state, queue, ids[i]); }
            for (var tick = 0; tick < 3; tick++)
            {
                nativeTrace.Clear(); coreTrace.Clear(); run.Invoke(native, null); NativeContinuationQueue.Begin(state, queue);
                while (true)
                {
                    state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
                    var item = NativeContinuationQueue.Next(state, queue); if (item == 0) break;
                    var ticket = NativeContinuationQueue.Ticket(state, queue);
                    state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
                    Check(NativeContinuationQueue.Next(state, queue) == item, "outstanding callback survives save/restore");
                    Step(item, false); NativeContinuationQueue.Complete(state, queue, ticket);
                    var rejected = false; try { NativeContinuationQueue.Complete(state, queue, ticket); } catch (InvalidOperationException) { rejected = true; }
                    Check(rejected, "callback completed exactly once");
                }
                Check(coreTrace.SequenceEqual(nativeTrace), "actual native callback order");
                foreach (var pair in new[] { ("actionList", "actions"), ("waitingList", "waiting") })
                {
                    var values = ((Action[])type.GetField(pair.Item1, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(native)!)
                        .Select(a => a == null ? 0 : callbacks.Single(p => ReferenceEquals(p.Value, a)).Key);
                    Check(values.SequenceEqual(state.Entities[queue].Fields[pair.Item2].AsReferences()), "buffer swap, capacity and released references");
                }
                Check((int)type.GetField("actionListCount", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(native)! == state.Entities[queue].Fields["actionCount"].AsInt32(), "live action count after Clear");
            }
        }
        return checks;
    }
}
