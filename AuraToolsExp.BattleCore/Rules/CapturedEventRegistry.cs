using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Maps captured dictionary slots to the one ordered event kernel; cleanup does not erase unrelated listeners.</summary>
public static class CapturedEventRegistry
{
    public static EventRegistryState ReadAll(SnapshotBuilder state)
    {
        using var timing = RulePerformance.Measure("events.read-registry");
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        var groups = battle.Fields.Keys.Where(k => k.StartsWith("eventRegistry/", StringComparison.Ordinal)).Select(k => ReadGroup(state, battle, k.Substring(14))).ToArray();
        var effects = new List<KeyValuePair<long, string>>();
        foreach (var owner in groups.SelectMany(g => g.Slots).Where(o => o != null).Select(o => o!.Owner).Distinct())
        {
            if (!state.Entities.TryGetValue(owner, out var executor) || executor.Definition != "native:ScriptExecutor") continue;
            var self = executor.Fields["Self"].AsReference(); if (self == 0) continue;
            var config = state.Entities[executor.Fields["config"].AsReference()];
            effects.Add(new KeyValuePair<long, string>(owner, config.Fields["definitionId"].AsText() + "_OnTriggerEffect" + state.Entities[self].Fields["unit/InstanceId"].AsText()));
        }
        var destroyed = groups.SelectMany(g => g.Slots).Where(o => o != null).Select(o => o!.Owner).Distinct().Where(id => state.Entities.TryGetValue(id, out var entity) &&
            entity.Fields.TryGetValue("unit/destroyed", out var flag) && flag.AsBoolean());
        return new EventRegistryState(groups, effects, destroyed);
    }
    public static void WriteRegistry(SnapshotBuilder state, EventRegistryState registry, IEnumerable<string> ownedGroups)
    {
        using var timing = RulePerformance.Measure("events.write-registry");
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id;
        var next = registry.Groups.ToDictionary(g => g.Name, StringComparer.Ordinal); var oldEntities = new List<long>();
        foreach (var name in ownedGroups.Distinct(StringComparer.Ordinal))
        {
            if (next.TryGetValue(name, out var unchanged) && state.Entities[battle].Fields.ContainsKey("eventRegistry/" + name) && Same(ReadGroup(state, state.Entities[battle], name), unchanged)) continue;
            if (state.Entities[battle].Fields.TryGetValue("listeners/" + name, out var listeners)) oldEntities.AddRange(listeners.AsReferences());
            if (next.TryGetValue(name, out var group)) { WriteGroup(state, group); continue; }
            if (state.Entities[battle].Fields.TryGetValue("eventRegistry/" + name, out var old)) oldEntities.Add(old.AsReference());
            var fields = state.Entities[battle].Fields.Where(p => p.Key != "listeners/" + name && p.Key != "eventRegistry/" + name).ToArray();
            Replace(state, state.Entities[battle], fields);
        }
        foreach (var id in oldEntities) RemoveUnreferenced(state, id);
    }
    private static bool Same(EventGroupState left, EventGroupState right)
    {
        if (left.Name != right.Name || left.Slots.Count != right.Slots.Count || !left.FreeSlotsTopFirst.SequenceEqual(right.FreeSlotsTopFirst)) return false;
        for (var i = 0; i < left.Slots.Count; i++)
        {
            var a = left.Slots[i]; var b = right.Slots[i]; if (a == null || b == null) { if (a != b) return false; continue; }
            if (a.Owner != b.Owner || a.Executing != b.Executing || a.Bodies.Count != b.Bodies.Count) return false;
            for (var j = 0; j < a.Bodies.Count; j++)
            {
                var x = a.Bodies[j]; var y = b.Bodies[j]; var p = x.Definition; var q = y.Definition;
                if (x.Disposed != y.Disposed || p.Id != q.Id || p.Program != q.Program || p.Disposal != q.Disposal || p.ArgumentType != q.ArgumentType || p.Locals.Count != q.Locals.Count) return false;
                foreach (var pair in p.Locals) if (!q.Locals.TryGetValue(pair.Key, out var value) || !SameValue(pair.Value, value)) return false;
            }
        }
        return true;
    }
    private static bool SameValue(StateValue a, StateValue b)
    {
        if (ReferenceEquals(a, b)) return true; if (a.Kind != b.Kind) return false;
        return a.Kind switch {
            StateValueKind.Boolean => a.AsBoolean() == b.AsBoolean(), StateValueKind.Int32 => a.AsInt32() == b.AsInt32(), StateValueKind.Int64 => a.AsInt64() == b.AsInt64(),
            StateValueKind.Float32 => a.AsFloat32Bits() == b.AsFloat32Bits(), StateValueKind.Float64 => a.AsFloat64Bits() == b.AsFloat64Bits(),
            StateValueKind.EntityReference => a.AsReference() == b.AsReference(), StateValueKind.ReferenceList => a.AsReferences().SequenceEqual(b.AsReferences()), _ => a.AsText() == b.AsText() };
    }
    private static RuleEventBody Body(StateEntity listener)
    {
        if (listener.Fields.TryGetValue("rule/program", out var program))
            return new RuleEventBody(listener.Id, program.AsText(), (int)listener.Fields["Dispose"].AsInt64(),
                listener.Fields["rule/argumentType"].Kind == StateValueKind.EntityReference ? null : listener.Fields["rule/argumentType"].AsText(),
                listener.Fields.Where(p => p.Key.StartsWith("rule/local/", StringComparison.Ordinal)).Select(p => new KeyValuePair<string, StateValue>(p.Key.Substring(11), p.Value)));
        return new RuleEventBody(listener.Id, listener.Fields["method"].AsText(), (int)listener.Fields["Dispose"].AsInt64(),
            locals: new Dictionary<string, StateValue> { ["callback"] = listener.Fields["callback"] });
    }
    public static EventGroupState ReadGroup(SnapshotBuilder state, string name)
        => ReadGroup(state, state.Entities.Values.Single(e => e.Kind == EntityKind.Battle), name);
    private static EventGroupState ReadGroup(SnapshotBuilder state, StateEntity battle, string name)
    {
        if (!battle.Fields.TryGetValue("eventRegistry/" + name, out var reference))
            return new EventGroupState(name, Array.Empty<EventOwnerState?>(), Array.Empty<int>());
        var group = state.Entities[reference.AsReference()]; var slots = new EventOwnerState?[group.Fields["slotCount"].AsInt32()];
        var listeners = battle.Fields["listeners/" + name].AsReferences().Select(id => state.Entities[id]).ToLookup(l => l.Fields["ownerIdentity"].AsInt64());
        foreach (var page in group.Fields["slotPages"].AsReferences().Select(id => state.Entities[id]))
            for (var i = page.Fields["start"].AsInt32(); i < page.Fields["start"].AsInt32() + page.Fields["count"].AsInt32(); i++)
            {
                var owner = page.Fields["slot/" + i + "/owner"].AsInt64(); if (owner == 0) continue;
                slots[i] = new EventOwnerState(owner, page.Fields["slot/" + i + "/IsExecuting"].AsBoolean(), listeners[owner]
                    .Select(l => new EventBodyState(Body(l), l.Fields["isDisposed"].AsBoolean())));
            }
        var free = group.Fields["freePages"].AsReferences().Select(id => state.Entities[id]).OrderBy(p => p.Fields["start"].AsInt32())
            .SelectMany(p => Enumerable.Range(p.Fields["start"].AsInt32(), p.Fields["count"].AsInt32()).Select(i => p.Fields["free/" + i].AsInt32()));
        return new EventGroupState(name, slots, free);
    }
    public static void AddDelegate(SnapshotBuilder state, string name, long owner, long callback, int disposal)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        var saved = ReadGroup(state, name);
        var kernel = OrderedEventKernel.Restore(new EventRegistryState(new[] { saved }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>()),
            (_, _) => throw new NotSupportedException("Registration cannot dispatch callbacks."), 1);
        var bodyId = CilHeap.Next(state); var method = state.Entities[callback].Fields["program"].AsText();
        kernel.Add(name, owner, new RuleEventBody(bodyId, method, disposal, locals: new Dictionary<string, StateValue> { ["callback"] = StateValue.Reference(callback) }));
        var next = kernel.CaptureState().Groups.Single();
        WriteGroup(state, next);
    }
    public static void WriteGroup(SnapshotBuilder state, EventGroupState next)
    {
        var name = next.Name; var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        foreach (var owner in next.Slots.Where(o => o != null))
        foreach (var item in owner!.Bodies)
        {
            var body = item.Definition;
            var fields = state.Entities.TryGetValue(body.Id, out var existingBody)
                ? existingBody.Fields.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)
                : new Dictionary<string, StateValue> { ["event"] = StateValue.Text(name), ["ownerIdentity"] = StateValue.Int64(owner.Owner),
                    ["ownerType"] = StateValue.Text(state.Entities.TryGetValue(owner.Owner, out var entity) && entity.Definition == "native:ScriptExecutor" ? "ScriptExecutor" : "rule:owner"),
                    ["method"] = StateValue.Text(body.Program), ["assembly"] = StateValue.Text("aura.rule-program") };
            fields["IsExecuting"] = StateValue.Boolean(owner.Executing); fields["Dispose"] = StateValue.Int64(body.Disposal); fields["isDisposed"] = StateValue.Boolean(item.Disposed);
            if (body.Locals.TryGetValue("callback", out var callback)) fields["callback"] = callback;
            if (fields.ContainsKey("ownerState") || existingBody == null && state.Entities.TryGetValue(owner.Owner, out var ownerEntity) && ownerEntity.Definition == "native:ScriptExecutor")
                fields["ownerState"] = StateValue.Reference(owner.Owner);
            if (body.ArgumentType != null || body.Locals.Count != 1 || !body.Locals.ContainsKey("callback") || fields["method"].AsText() != body.Program)
            {
                foreach (var key in fields.Keys.Where(k => k.StartsWith("rule/local/", StringComparison.Ordinal)).ToArray()) fields.Remove(key);
                fields["rule/program"] = StateValue.Text(body.Program); fields["rule/argumentType"] = body.ArgumentType == null ? StateValue.Reference(0) : StateValue.Text(body.ArgumentType);
                foreach (var pair in body.Locals) fields["rule/local/" + pair.Key] = pair.Value;
            }
            state.Entities[body.Id] = new StateEntity(body.Id, EntityKind.Listener, "native:event-listener", battle.Id, StateLifetime.Instance, fields);
        }
        var groupId = battle.Fields.TryGetValue("eventRegistry/" + name, out var existing) ? existing.AsReference() : CilHeap.Next(state);
        // Reserve each entity immediately so the shared allocator cannot return it twice.
        if (!state.Entities.ContainsKey(groupId)) state.Entities[groupId] = new StateEntity(groupId, EntityKind.StateBlock, "native:EventRegistryGroup", battle.Id, StateLifetime.Battle, new Dictionary<string, StateValue>());
        var group = state.Entities[groupId];
        var slotPages = group.Fields.TryGetValue("slotPages", out var oldSlots) ? oldSlots.AsReferences().ToList() : new List<long>();
        for (var start = 0; start < next.Slots.Count; start += 128)
        {
            var pageIndex = start / 128; var id = pageIndex < slotPages.Count ? slotPages[pageIndex] : CilHeap.Next(state);
            var fields = new Dictionary<string, StateValue> { ["start"] = StateValue.Int32(start), ["count"] = StateValue.Int32(Math.Min(128, next.Slots.Count - start)) };
            for (var i = start; i < Math.Min(start + 128, next.Slots.Count); i++)
            {
                var entry = next.Slots[i]; fields["slot/" + i + "/owner"] = StateValue.Int64(entry?.Owner ?? 0);
                if (entry == null) continue;
                fields["slot/" + i + "/IsExecuting"] = StateValue.Boolean(entry.Executing);
                if (state.Entities.TryGetValue(entry.Owner, out var value) && value.Definition == "native:ScriptExecutor") fields["slot/" + i + "/executor"] = StateValue.Reference(entry.Owner);
            }
            state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:EventRegistrySlots", groupId, StateLifetime.Battle, fields);
            if (pageIndex >= slotPages.Count) slotPages.Add(id);
        }
        var freePages = group.Fields.TryGetValue("freePages", out var oldFree) ? oldFree.AsReferences().ToList() : new List<long>();
        var unusedPages = freePages.Skip((next.FreeSlotsTopFirst.Count + 511) / 512).ToArray();
        freePages = freePages.Take((next.FreeSlotsTopFirst.Count + 511) / 512).ToList();
        while (freePages.Count < (next.FreeSlotsTopFirst.Count + 511) / 512)
        {
            var id = CilHeap.Next(state); freePages.Add(id);
            state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:EventRegistryFreeSlots", groupId, StateLifetime.Battle, new Dictionary<string, StateValue>());
        }
        for (var pageIndex = 0; pageIndex < freePages.Count; pageIndex++)
        {
            var start = pageIndex * 512;
            var fields = new Dictionary<string, StateValue> { ["start"] = StateValue.Int32(start), ["count"] = StateValue.Int32(Math.Max(0, Math.Min(512, next.FreeSlotsTopFirst.Count - start))) };
            for (var i = start; i < Math.Min(start + 512, next.FreeSlotsTopFirst.Count); i++) fields["free/" + i] = StateValue.Int32(next.FreeSlotsTopFirst[i]);
            state.Entities[freePages[pageIndex]] = new StateEntity(freePages[pageIndex], EntityKind.StateBlock, "native:EventRegistryFreeSlots", groupId, StateLifetime.Battle, fields);
        }
        state.Entities[groupId] = group.WithField("event", StateValue.Text(name)).WithField("slotCount", StateValue.Int32(next.Slots.Count))
            .WithField("freeCount", StateValue.Int32(next.FreeSlotsTopFirst.Count)).WithField("slotPages", StateValue.References(slotPages)).WithField("freePages", StateValue.References(freePages));
        foreach (var page in unusedPages) RemoveUnreferenced(state, page);
        // Dictionary traversal groups bodies by owner slot, even when appending to an earlier owner.
        state.Entities[battle.Id] = state.Entities[battle.Id].WithField("eventRegistry/" + name, StateValue.Reference(groupId))
            .WithField("listeners/" + name, StateValue.References(next.Slots.Where(e => e != null).SelectMany(e => e!.Bodies.Select(b => b.Definition.Id))));
    }
    public static void ClearOwner(SnapshotBuilder state, long owner)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id;
        var removed = new List<long>();
        foreach (var entry in state.Entities[battle].Fields.Where(p => p.Key.StartsWith("eventRegistry/", StringComparison.Ordinal)).ToArray())
        {
            var group = state.Entities[entry.Value.AsReference()]; var name = group.Fields["event"].AsText();
            var pages = group.Fields["slotPages"].AsReferences().Select(id => state.Entities[id]).ToArray();
            var slots = new EventOwnerState?[group.Fields["slotCount"].AsInt32()];
            var listeners = state.Entities[battle].Fields["listeners/" + name].AsReferences().Select(id => state.Entities[id]).ToArray();
            foreach (var page in pages)
                for (var i = page.Fields["start"].AsInt32(); i < page.Fields["start"].AsInt32() + page.Fields["count"].AsInt32(); i++)
                {
                    var id = page.Fields["slot/" + i + "/owner"].AsInt64(); if (id == 0) continue;
                    slots[i] = new EventOwnerState(id, page.Fields["slot/" + i + "/IsExecuting"].AsBoolean(), listeners.Where(l => l.Fields["ownerIdentity"].AsInt64() == id)
                        .Select(l => new EventBodyState(new RuleEventBody(l.Id, "captured:" + l.Fields["method"].AsText(), (int)l.Fields["Dispose"].AsInt64()), l.Fields["isDisposed"].AsBoolean())));
                }
            if (!slots.Any(s => s?.Owner == owner)) continue;
            var free = group.Fields["freePages"].AsReferences().Select(id => state.Entities[id]).OrderBy(p => p.Fields["start"].AsInt32())
                .SelectMany(p => Enumerable.Range(p.Fields["start"].AsInt32(), p.Fields["count"].AsInt32()).Select(i => p.Fields["free/" + i].AsInt32())).ToArray();
            var kernel = OrderedEventKernel.Restore(new EventRegistryState(new[] { new EventGroupState(name, slots, free) }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>()),
                (_, _) => throw new NotSupportedException("Cleanup cannot execute an unbound callback."), 1);
            kernel.ClearOwner(owner); var next = kernel.CaptureState().Groups.Single();
            foreach (var page in pages)
            {
                var fields = page.Fields.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                for (var i = page.Fields["start"].AsInt32(); i < page.Fields["start"].AsInt32() + page.Fields["count"].AsInt32(); i++)
                    if (slots[i]?.Owner == owner)
                    { fields["slot/" + i + "/owner"] = StateValue.Int64(0); fields.Remove("slot/" + i + "/IsExecuting"); fields.Remove("slot/" + i + "/executor"); }
                Replace(state, page, fields);
            }
            var freePages = group.Fields["freePages"].AsReferences().ToList();
            for (var start = 0; start < next.FreeSlotsTopFirst.Count; start += 512)
            {
                var pageIndex = start / 512; var id = pageIndex < freePages.Count ? freePages[pageIndex] : checked(state.Entities.Keys.Max() + 1);
                var fields = new Dictionary<string, StateValue> { ["start"] = StateValue.Int32(start), ["count"] = StateValue.Int32(Math.Min(512, next.FreeSlotsTopFirst.Count - start)) };
                for (var i = start; i < Math.Min(start + 512, next.FreeSlotsTopFirst.Count); i++) fields["free/" + i] = StateValue.Int32(next.FreeSlotsTopFirst[i]);
                state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:EventRegistryFreeSlots", group.Id, StateLifetime.Battle, fields);
                if (pageIndex >= freePages.Count) freePages.Add(id);
            }
            state.Entities[group.Id] = group.WithField("freeCount", StateValue.Int32(next.FreeSlotsTopFirst.Count)).WithField("freePages", StateValue.References(freePages));
            state.Entities[battle] = state.Entities[battle].WithField("listeners/" + name, StateValue.References(listeners.Where(l => l.Fields["ownerIdentity"].AsInt64() != owner).Select(l => l.Id)));
            removed.AddRange(listeners.Where(l => l.Fields["ownerIdentity"].AsInt64() == owner).Select(l => l.Id));
        }
        foreach (var id in removed) RemoveUnreferenced(state, id);
    }
    private static void Replace(SnapshotBuilder state, StateEntity entity, IEnumerable<KeyValuePair<string, StateValue>> fields) =>
        state.Entities[entity.Id] = new StateEntity(entity.Id, entity.Kind, entity.Definition, entity.OwnerId, entity.Lifetime, fields);
    private static IEnumerable<long> References(StateEntity entity) => entity.Fields.Values.SelectMany(v => v.Kind == StateValueKind.EntityReference ? new[] { v.AsReference() } : v.Kind == StateValueKind.ReferenceList ? v.AsReferences() : Array.Empty<long>());
    private static void RemoveUnreferenced(SnapshotBuilder state, long id)
    {
        if (id == 0 || !state.Entities.TryGetValue(id, out var entity) || entity.Kind == EntityKind.Adventure || entity.Kind == EntityKind.Battle ||
            entity.Kind == EntityKind.Interaction || entity.Kind == EntityKind.ControlBudget ||
            state.Zones.Any(z => z.OwnerId == id || z.Cards.Contains(id)) ||
            state.Frames.Count != 0 || state.Entities.Values.Any(e => e.Id != id && (e.OwnerId == id || References(e).Contains(id)))) return;
        var children = References(entity).ToArray(); state.Entities.Remove(id);
        foreach (var child in children) RemoveUnreferenced(state, child);
    }
}
