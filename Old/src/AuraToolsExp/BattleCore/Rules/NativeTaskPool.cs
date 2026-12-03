using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Physical LIFO task nodes and the pinned UniTask pool gate; a reused node is not a new identity.</summary>
public static class NativeTaskPool
{
    public const string Definition = "aura:task-pool/v1";
    public static long Create(SnapshotBuilder state, long owner, string taskType, int maximum)
    {
        if (!state.Entities.ContainsKey(owner) || string.IsNullOrWhiteSpace(taskType) || maximum < 0) throw new ArgumentException("Invalid native pool identity or limit.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, owner, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["assembly"] = StateValue.Text(NativePlayerLoop.AssemblyHash), ["type"] = StateValue.Text(taskType), ["maximum"] = StateValue.Int32(maximum),
            ["gate"] = StateValue.Int32(0), ["size"] = StateValue.Int32(0), ["root"] = StateValue.Reference(0) });
        var root = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        state.Entities[root.Id] = root.WithField("rule/async/pools", StateValue.References((root.Fields.TryGetValue("rule/async/pools", out var pools) ? pools.AsReferences() : Array.Empty<long>()).Concat(new[] { id })));
        return id;
    }
    private static StateEntity Read(SnapshotBuilder state, long pool)
    {
        var row = state.Entities[pool];
        if (row.Definition != Definition || row.Fields["assembly"].AsText() != NativePlayerLoop.AssemblyHash) throw new NotSupportedException("Unknown task pool.");
        return row;
    }
    public static bool TryPush(SnapshotBuilder state, long pool, long item)
    {
        var row = Read(state, pool);
        if (item == 0 || !state.Entities.ContainsKey(item)) throw new ArgumentException("Pool item is absent.");
        if (row.Fields["gate"].AsInt32() != 0 || row.Fields["size"].AsInt32() >= row.Fields["maximum"].AsInt32()) return false;
        state.Entities[item] = state.Entities[item].WithField("task/poolNext", row.Fields["root"]);
        state.Entities[pool] = row.WithField("root", StateValue.Reference(item)).WithField("size", StateValue.Int32(unchecked(row.Fields["size"].AsInt32() + 1)));
        return true;
    }
    public static long TryPop(SnapshotBuilder state, long pool)
    {
        var row = Read(state, pool);
        if (row.Fields["gate"].AsInt32() != 0) return 0;
        var item = row.Fields["root"].AsReference(); if (item == 0) return 0;
        var task = state.Entities[item];
        state.Entities[pool] = row.WithField("root", task.Fields["task/poolNext"]).WithField("size", StateValue.Int32(unchecked(row.Fields["size"].AsInt32() - 1)));
        state.Entities[item] = task.WithField("task/poolNext", StateValue.Reference(0)); return item;
    }
}
