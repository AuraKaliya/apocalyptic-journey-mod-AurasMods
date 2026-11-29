using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>UniTask Yield's separate two-buffer queue; never use PlayerLoopRunner removal order here.</summary>
public static class NativeContinuationQueue
{
    public const string Definition = "aura:continuation-queue/v1";
    public static long Create(SnapshotBuilder state, long owner, string timing)
    {
        if (!state.Entities.ContainsKey(owner) || string.IsNullOrEmpty(timing)) throw new ArgumentException("A queue needs an owner and timing.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, owner, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["assembly"] = StateValue.Text(NativePlayerLoop.AssemblyHash), ["timing"] = StateValue.Symbol(timing),
            ["actions"] = StateValue.References(new long[16]), ["waiting"] = StateValue.References(new long[16]),
            ["actionCount"] = StateValue.Int32(0), ["waitingCount"] = StateValue.Int32(0), ["index"] = StateValue.Int32(0),
            ["running"] = StateValue.Boolean(false), ["pending"] = StateValue.Reference(0), ["ticket"] = StateValue.Int64(0) });
        var root = state.Entities[owner];
        state.Entities[owner] = root.WithField("rule/async/yielders", StateValue.References(
            (root.Fields.TryGetValue("rule/async/yielders", out var registered) ? registered.AsReferences() : Array.Empty<long>()).Concat(new[] { id })));
        return id;
    }
    public static void Enqueue(SnapshotBuilder state, long queue, long callback)
    {
        var row = Read(state, queue);
        if (callback == 0 || !state.Entities.ContainsKey(callback)) throw new ArgumentException("Callback must be bound to an existing identity.");
        var key = row.Fields["running"].AsBoolean() ? "waiting" : "actions"; var countKey = key == "waiting" ? "waitingCount" : "actionCount";
        var values = row.Fields[key].AsReferences().ToArray(); var count = row.Fields[countKey].AsInt32();
        if (values.Length == count) Array.Resize(ref values, (int)Math.Min(2146435071L, (long)count * 2));
        values[count] = callback;
        state.Entities[queue] = row.WithField(key, StateValue.References(values)).WithField(countKey, StateValue.Int32(count + 1));
    }
    public static int Clear(SnapshotBuilder state, long queue)
    {
        var row = Read(state, queue); var count = row.Fields["actionCount"].AsInt32() + row.Fields["waitingCount"].AsInt32();
        state.Entities[queue] = row.WithField("actions", StateValue.References(new long[16])).WithField("waiting", StateValue.References(new long[16]))
            .WithField("actionCount", StateValue.Int32(0)).WithField("waitingCount", StateValue.Int32(0));
        return count;
    }
    public static void Begin(SnapshotBuilder state, long queue)
    {
        var row = Read(state, queue);
        if (row.Fields["running"].AsBoolean()) throw new InvalidOperationException("Resume the current continuation queue tick.");
        if (row.Fields["actionCount"].AsInt32() != 0) state.Entities[queue] = row.WithField("running", StateValue.Boolean(true)).WithField("index", StateValue.Int32(0));
    }
    public static long Next(SnapshotBuilder state, long queue)
    {
        var row = Read(state, queue); var pending = row.Fields["pending"].AsReference();
        if (pending != 0) return pending;
        if (!row.Fields["running"].AsBoolean()) return 0;
        var index = row.Fields["index"].AsInt32();
        if (index >= row.Fields["actionCount"].AsInt32())
        {
            state.Entities[queue] = row.WithField("running", StateValue.Boolean(false)).WithField("actions", row.Fields["waiting"])
                .WithField("actionCount", row.Fields["waitingCount"]).WithField("waiting", row.Fields["actions"]).WithField("waitingCount", StateValue.Int32(0));
            return 0;
        }
        var actions = row.Fields["actions"].AsReferences().ToArray(); pending = actions[index];
        if (pending == 0) throw new NotSupportedException("A null continuation requires native exception/log dispatch.");
        actions[index] = 0;
        state.Entities[queue] = row.WithField("actions", StateValue.References(actions)).WithField("pending", StateValue.Reference(pending))
            .WithField("ticket", StateValue.Int64(checked(row.Fields["ticket"].AsInt64() + 1)));
        return pending;
    }
    public static long Ticket(SnapshotBuilder state, long queue) => Read(state, queue).Fields["ticket"].AsInt64();
    public static void Complete(SnapshotBuilder state, long queue, long ticket)
    {
        var row = Read(state, queue);
        if (row.Fields["pending"].AsReference() == 0 || row.Fields["ticket"].AsInt64() != ticket) throw new InvalidOperationException("Stale continuation completion.");
        state.Entities[queue] = row.WithField("pending", StateValue.Reference(0)).WithField("index", StateValue.Int32(row.Fields["index"].AsInt32() + 1));
    }
    private static StateEntity Read(SnapshotBuilder state, long queue)
    {
        var row = state.Entities[queue];
        if (row.Definition != Definition || row.Fields["assembly"].AsText() != NativePlayerLoop.AssemblyHash) throw new NotSupportedException("Unknown continuation queue contract.");
        return row;
    }
}
