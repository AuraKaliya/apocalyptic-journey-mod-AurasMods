using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Explicit elapsed-time input advances owned callbacks; never infer time from prediction CPU duration.</summary>
public static class NativeTimedWork
{
    public const string Queue = "rule/timed-work/pending";
    public const string Definition = "aura:timed-work/v1";
    public const string NativeSchedulerAssemblyHash = "6a0968aac90869b77765c264b76981fa8813422319d18af5bffd025288e92f42";
    public static long Schedule(SnapshotBuilder state, long owner, RuleProgram program, int milliseconds)
    {
        if (milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        if (program.Parameters.Count != 1) throw new ArgumentException("A timed callback must take its owner.", nameof(program));
        if (Read(state).Any(id => state.Entities[id].Fields["phase"].AsText() == "pending" && state.Entities[id].Fields["remainingMilliseconds"].AsInt32() == milliseconds))
            throw new NotSupportedException("Concurrent native timer ordering needs a captured scheduler binding; insertion order is not evidence of native execution order.");
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, Definition, owner, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["program"] = StateValue.Symbol(program.Id), ["fingerprint"] = StateValue.Text(program.Fingerprint), ["remainingMilliseconds"] = StateValue.Int32(milliseconds), ["phase"] = StateValue.Symbol("pending") });
        state.Entities[battle.Id] = battle.WithField(Queue, StateValue.References(Read(state).Concat(new[] { id }))); return id;
    }
    public static IReadOnlyList<long> Read(SnapshotBuilder state)
    { var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); return battle.Fields.TryGetValue(Queue, out var value) ? value.AsReferences() : Array.Empty<long>(); }
    public static void Elapse(SnapshotBuilder state, int milliseconds)
    {
        if (milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        var next = Read(state).Select(id => state.Entities[id].Fields["remainingMilliseconds"].AsInt32()).DefaultIfEmpty(int.MaxValue).Min();
        if (milliseconds > next) throw new ArgumentOutOfRangeException(nameof(milliseconds), "Advance to the next callback fence before consuming later elapsed time.");
        foreach (var id in Read(state))
        {
            var work = state.Entities[id];
            if (work.Fields["phase"].AsText() != "pending") throw new InvalidOperationException("Restore the running callback before advancing its clock.");
            state.Entities[id] = work.WithField("remainingMilliseconds", StateValue.Int32(Math.Max(0, work.Fields["remainingMilliseconds"].AsInt32() - milliseconds)));
        }
    }
    public static long Next(SnapshotBuilder state)
    {
        var ready = Read(state).Where(id => state.Entities[id].Fields["remainingMilliseconds"].AsInt32() == 0).ToArray();
        if (ready.Length > 1) throw new NotSupportedException("Native simultaneous timer order is not certified.");
        return ready.FirstOrDefault();
    }
    public static void Begin(SnapshotBuilder state, long id, RuleProgram program)
    {
        if (Next(state) != id || state.Entities[id].Fields["phase"].AsText() != "pending") throw new InvalidOperationException("Timed callback is not ready or already started.");
        if (state.Entities[id].Fields["program"].AsText() != program.Id || !state.Entities[id].Fields.TryGetValue("fingerprint", out var fingerprint) || fingerprint.AsText() != program.Fingerprint)
            throw new NotSupportedException("The saved timed callback belongs to a different frozen program.");
        state.Entities[id] = state.Entities[id].WithField("phase", StateValue.Symbol("running"));
    }
    public static void Complete(SnapshotBuilder state, long id)
    {
        if (!Read(state).Contains(id) || state.Entities[id].Fields["phase"].AsText() != "running") throw new InvalidOperationException("Timed callback has no running owner.");
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var next = Read(state).Where(value => value != id).ToArray();
        state.Entities[battle.Id] = next.Length == 0 ? new StateEntity(battle.Id, battle.Kind, battle.Definition, battle.OwnerId, battle.Lifetime, battle.Fields.Where(p => p.Key != Queue)) : battle.WithField(Queue, StateValue.References(next));
        state.Entities[id] = state.Entities[id].WithField("phase", StateValue.Symbol("complete"));
    }
}
