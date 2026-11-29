using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Build-25641160 Priority_Queue order, including unstable ties and mutable priorities.</summary>
public static class NativeIntentHeap
{
    public static int Priority(SnapshotBuilder state, long card)
    {
        var value = state.Entities[card]; if (value.Fields["nowCD"].AsInt32() > 0 || value.Fields["isIgnored"].AsBoolean()) return -1;
        var config = state.Entities[value.Fields["config"].AsReference()];
        if (!NativeCilPrimitives.TryRead(config, "priority", out var priority)) return 0;
        var culture = CultureInfo.GetCultureInfo(state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields[NativeDifficultyPrograms.CultureField].AsText());
        return Math.Max(0, NativeCombatNumbers.TextToInt(NativeCilPrimitives.Text(priority), culture));
    }
    private static int Compare(SnapshotBuilder s, long a, long b) => unchecked(-(Priority(s, a) - Priority(s, b)));
    public static long Pop(SnapshotBuilder state, long owner)
    {
        var heap = state.Entities[owner].Fields["intent/heap"].AsReferences().ToList();
        if (heap.Count == 0) throw new InvalidOperationException("Empty native intent heap.");
        var result = heap[0]; heap[0] = heap[heap.Count - 1]; heap.RemoveAt(heap.Count - 1);
        var index = 0;
        while (true)
        {
            var child = index * 2 + 1; if (child >= heap.Count) break;
            var right = child + 1; if (right < heap.Count && Compare(state, heap[right], heap[child]) < 0) child = right;
            if (Compare(state, heap[index], heap[child]) <= 0) break;
            (heap[index], heap[child]) = (heap[child], heap[index]); index = child;
        }
        state.Entities[owner] = state.Entities[owner].WithField("intent/heap", StateValue.References(heap)); return result;
    }
    public static void Push(SnapshotBuilder state, long owner, long card)
    {
        var heap = state.Entities[owner].Fields["intent/heap"].AsReferences().ToList(); heap.Add(card);
        var index = heap.Count - 1;
        while (index > 0)
        {
            var parent = (index - 1) / 2; if (Compare(state, heap[index], heap[parent]) >= 0) break;
            (heap[index], heap[parent]) = (heap[parent], heap[index]); index = parent;
        }
        state.Entities[owner] = state.Entities[owner].WithField("intent/heap", StateValue.References(heap));
    }
}
