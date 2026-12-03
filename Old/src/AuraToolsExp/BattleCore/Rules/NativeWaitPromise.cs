using System;
using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>WaitUntil's saved predicate binding. The predicate executes on the common rule stack, including native fault handling.</summary>
public static class NativeWaitPromise
{
    public const string Definition = "aura:wait-until-promise/v1";
    public static long Create(SnapshotBuilder state, long owner, RuleProgram predicate, long cancellation = 0, short version = 0)
    {
        if (!state.Entities.ContainsKey(owner) || predicate.Parameters.Count != 1) throw new ArgumentException("WaitUntil predicate must take its saved receiver.");
        if (cancellation != 0 && !state.Entities.ContainsKey(cancellation)) throw new ArgumentException("Missing cancellation token state.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, Definition, owner, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["assembly"] = StateValue.Text(NativePlayerLoop.AssemblyHash), ["predicate"] = StateValue.Symbol(predicate.Id),
            ["predicateFingerprint"] = StateValue.Text(predicate.Fingerprint), ["cancellation"] = StateValue.Reference(cancellation),
            ["version"] = StateValue.Int32(version) });
        NativeTaskCompletion.Initialize(state, id, StateValue.Reference(0), version);
        return id;
    }
    public static RuleProgram Predicate(SnapshotBuilder state, long source, Func<string, RuleProgram> resolve)
    {
        var row = state.Entities[source];
        if (row.Definition != Definition || row.Fields["assembly"].AsText() != NativePlayerLoop.AssemblyHash) throw new NotSupportedException("Unknown WaitUntil source.");
        var predicate = resolve(row.Fields["predicate"].AsText());
        if (predicate.Fingerprint != row.Fields["predicateFingerprint"].AsText() || predicate.Parameters.Count != 1)
            throw new NotSupportedException("WaitUntil predicate changed.");
        return predicate;
    }
}
