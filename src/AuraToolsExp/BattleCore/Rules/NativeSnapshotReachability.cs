using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Matches native capture's reachable-object boundary after a completed transition.</summary>
public static class NativeSnapshotReachability
{
    public static void Collect(SnapshotBuilder state)
    {
        using var timing = RulePerformance.Measure("snapshot.collect");
        CilHeap.ReserveThrough(state, state.Entities.Keys.Concat(state.RandomStreams.Select(s => (long)s.Id)).Concat(state.Frames.Select(f => f.Id))
            .Concat(state.Frames.Where(f => f.Prompt != null).Select(f => f.Prompt!.Id)).DefaultIfEmpty(0).Max());
        var pending = new Queue<long>(); var seen = new HashSet<long>();
        void Value(StateValue value)
        {
            if (value.Kind == StateValueKind.EntityReference) pending.Enqueue(value.AsReference());
            else if (value.Kind == StateValueKind.ReferenceList) foreach (var id in value.AsReferences()) pending.Enqueue(id);
        }
        foreach (var entity in state.Entities.Values.Where(e => e.Kind is EntityKind.Adventure or EntityKind.Battle or EntityKind.Interaction or EntityKind.ControlBudget)) pending.Enqueue(entity.Id);
        foreach (var zone in state.Zones) { pending.Enqueue(zone.OwnerId); foreach (var id in zone.Cards) pending.Enqueue(id); }
        foreach (var frame in state.Frames)
        {
            pending.Enqueue(frame.OwnerId); foreach (var value in frame.Locals.Values.Concat(frame.CommittedEffects.Values)) Value(value);
            if (frame.Prompt != null) foreach (var id in frame.Prompt.Candidates.Concat(frame.Prompt.Selected)) pending.Enqueue(id);
        }
        while (pending.Count != 0)
        {
            var id = pending.Dequeue(); if (id == 0 || !seen.Add(id)) continue;
            if (!state.Entities.TryGetValue(id, out var entity)) throw new InvalidOperationException("Reachable state reference is absent.");
            pending.Enqueue(entity.OwnerId); foreach (var value in entity.Fields.Values) Value(value);
        }
        foreach (var id in state.Entities.Keys.Where(id => !seen.Contains(id)).ToArray()) state.Entities.Remove(id);
    }
}
