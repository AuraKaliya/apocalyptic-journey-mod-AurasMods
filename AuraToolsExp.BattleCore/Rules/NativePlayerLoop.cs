using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>
/// Saved single-thread PlayerLoopRunner ordering for the pinned UniTask assembly.
/// Slots are physical task references, not a FIFO of due deadlines. The caller owns
/// MoveNext execution and must include every native slot, including ambient tasks.
/// </summary>
public static class NativePlayerLoop
{
    public const string Definition = "aura:player-loop/v1";
    public const string AssemblyHash = "6a0968aac90869b77765c264b76981fa8813422319d18af5bffd025288e92f42";

    public static long Create(SnapshotBuilder state, long owner, string timing, IEnumerable<long>? slots = null, int tail = 0)
    {
        var values = slots?.ToArray() ?? new long[16];
        if (values.Length < 1 || tail < 0 || tail > values.Length || values.Skip(tail).Any(x => x != 0))
            throw new ArgumentException("Invalid native runner slot extent.");
        if (values.Any(id => id != 0 && !state.Entities.ContainsKey(id))) throw new ArgumentException("Unknown task identity.");
        if (!state.Entities.ContainsKey(owner) || string.IsNullOrEmpty(timing)) throw new ArgumentException("Runner requires an owner and timing.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, owner, StateLifetime.Continuation,
            new Dictionary<string, StateValue> {
                ["assembly"] = StateValue.Text(AssemblyHash), ["timing"] = StateValue.Symbol(timing),
                ["slots"] = StateValue.References(values), ["tail"] = StateValue.Int32(tail),
                ["queue"] = StateValue.References(Array.Empty<long>()), ["phase"] = StateValue.Symbol("idle"),
                ["front"] = StateValue.Int32(0), ["back"] = StateValue.Int32(-1),
                ["pending"] = StateValue.Reference(0), ["ticket"] = StateValue.Int64(0) });
        var root = state.Entities[owner];
        state.Entities[owner] = root.WithField("rule/async/runners", StateValue.References(
            (root.Fields.TryGetValue("rule/async/runners", out var registered) ? registered.AsReferences() : Array.Empty<long>()).Concat(new[] { id })));
        return id;
    }

    public static void Add(SnapshotBuilder state, long runner, long item)
    {
        var row = Read(state, runner);
        if (item == 0 || !state.Entities.ContainsKey(item)) throw new ArgumentException("Task identity must exist.");
        if (Text(row, "phase") != "idle")
            state.Entities[runner] = row.WithField("queue", StateValue.References(row.Fields["queue"].AsReferences().Concat(new[] { item })));
        else Append(state, row, item);
    }

    /// <summary>Native Clear preserves work enqueued reentrantly and the active RunCore locals.</summary>
    public static int Clear(SnapshotBuilder state, long runner)
    {
        var row = Read(state, runner); var slots = row.Fields["slots"].AsReferences();
        state.Entities[runner] = row.WithField("slots", StateValue.References(new long[slots.Count])).WithField("tail", StateValue.Int32(0));
        return slots.Count(id => id != 0);
    }

    public static void Begin(SnapshotBuilder state, long runner)
    {
        var row = Read(state, runner);
        if (Text(row, "phase") != "idle") throw new InvalidOperationException("Resume the saved tick before beginning another.");
        state.Entities[runner] = row.WithField("phase", StateValue.Symbol("front")).WithField("front", StateValue.Int32(0))
            .WithField("back", StateValue.Int32(Int(row, "tail") - 1));
    }

    /// <summary>Returns one owned MoveNext invocation, or zero when this tick has fully drained.</summary>
    public static long Next(SnapshotBuilder state, long runner)
    {
        while (true)
        {
            var row = Read(state, runner); var phase = Text(row, "phase");
            if (phase == "idle") return 0;
            if (phase == "await-front" || phase == "await-back") return row.Fields["pending"].AsReference();
            var slots = row.Fields["slots"].AsReferences(); var front = Int(row, "front"); var back = Int(row, "back");
            if (phase == "front")
            {
                if (front >= slots.Count) { Finish(state, row); return 0; }
                if (slots[front] != 0) return Await(state, row, "await-front", slots[front]);
                state.Entities[runner] = row.WithField("phase", StateValue.Symbol("back"));
            }
            else if (phase == "back")
            {
                if (front >= back) { Finish(state, row.WithField("tail", StateValue.Int32(front))); return 0; }
                if (slots[back] != 0) return Await(state, row, "await-back", slots[back]);
                state.Entities[runner] = row.WithField("back", StateValue.Int32(back - 1));
            }
            else throw new NotSupportedException("Unknown saved runner phase: " + phase);
        }
    }

    public static long Ticket(SnapshotBuilder state, long runner) => Read(state, runner).Fields["ticket"].AsInt64();

    /// <summary>
    /// Complete the outstanding invocation exactly once. A handled native exception
    /// removes its slot like false; an unbound rule is not a handled native exception.
    /// </summary>
    public static void Complete(SnapshotBuilder state, long runner, long ticket, bool keep)
    {
        var row = Read(state, runner); var phase = Text(row, "phase");
        if ((phase != "await-front" && phase != "await-back") || row.Fields["ticket"].AsInt64() != ticket)
            throw new InvalidOperationException("Stale or unowned scheduler completion.");
        var slots = row.Fields["slots"].AsReferences().ToArray(); var front = Int(row, "front"); var back = Int(row, "back");
        if (phase == "await-front")
        {
            if (!keep) slots[front] = 0;
            row = row.WithField("front", StateValue.Int32(keep ? front + 1 : front)).WithField("phase", StateValue.Symbol(keep ? "front" : "back"));
        }
        else
        {
            // Keep the pre-callback local reference: Clear during MoveNext can erase
            // the slot, but native RunCore still moves that same object into the hole.
            if (keep) slots[front] = row.Fields["pending"].AsReference();
            slots[back] = 0;
            row = row.WithField("back", StateValue.Int32(back - 1)).WithField("front", StateValue.Int32(keep ? front + 1 : front))
                .WithField("phase", StateValue.Symbol(keep ? "front" : "back"));
        }
        state.Entities[runner] = row.WithField("slots", StateValue.References(slots)).WithField("pending", StateValue.Reference(0));
    }

    private static StateEntity Read(SnapshotBuilder state, long runner)
    {
        var row = state.Entities[runner];
        if (row.Definition != Definition || Text(row, "assembly") != AssemblyHash) throw new NotSupportedException("Unknown scheduler contract.");
        return row;
    }
    private static int Int(StateEntity row, string field) => row.Fields[field].AsInt32();
    private static string Text(StateEntity row, string field) => row.Fields[field].AsText();
    private static long Await(SnapshotBuilder state, StateEntity row, string phase, long item)
    {
        state.Entities[row.Id] = row.WithField("phase", StateValue.Symbol(phase)).WithField("pending", StateValue.Reference(item))
            .WithField("ticket", StateValue.Int64(checked(row.Fields["ticket"].AsInt64() + 1)));
        return item;
    }
    private static void Append(SnapshotBuilder state, StateEntity row, long item)
    {
        var slots = row.Fields["slots"].AsReferences().ToArray(); var tail = Int(row, "tail");
        if (slots.Length == tail) Array.Resize(ref slots, checked(tail * 2));
        slots[tail] = item;
        state.Entities[row.Id] = row.WithField("slots", StateValue.References(slots)).WithField("tail", StateValue.Int32(tail + 1));
    }
    private static void Finish(SnapshotBuilder state, StateEntity row)
    {
        var queued = row.Fields["queue"].AsReferences();
        state.Entities[row.Id] = row.WithField("phase", StateValue.Symbol("idle")).WithField("queue", StateValue.References(Array.Empty<long>()));
        foreach (var item in queued) Append(state, state.Entities[row.Id], item);
    }
}
