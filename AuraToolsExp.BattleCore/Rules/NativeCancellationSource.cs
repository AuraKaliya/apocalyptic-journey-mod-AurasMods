using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>
/// Main-thread CancellationTokenSource semantics of the pinned Mono runtime.
/// Sparse slot reuse determines callback order; registration time alone does not.
/// SynchronizationContext/thread handoff is a separate, explicitly unbound domain.
/// </summary>
public static class NativeCancellationSource
{
    public const string Definition = "aura:cancellation-source/v1";
    public const string RegistrationDefinition = "aura:cancellation-registration/v1";
    private const string Fragment = "aura:cancellation-fragment/v1";
    public static long Create(SnapshotBuilder state, long owner, int bucketCount)
    {
        if (!state.Entities.ContainsKey(owner) || bucketCount < 1 || bucketCount > 1024) throw new ArgumentException("Cancellation source requires its native bucket count.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, owner, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["requested"] = StateValue.Boolean(false), ["disposed"] = StateValue.Boolean(false), ["state"] = StateValue.Int32(1),
            ["buckets"] = StateValue.References(new long[bucketCount]), ["executing"] = StateValue.Reference(0) });
        return id;
    }
    private static StateEntity Read(SnapshotBuilder state, long source)
    {
        var row = state.Entities[source]; if (row.Definition != Definition) throw new NotSupportedException("Unknown cancellation source."); return row;
    }
    private static long AllocateFragment(SnapshotBuilder state, long source, int count, long previous)
    {
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Fragment, source, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["slots"] = StateValue.References(new long[count]), ["free"] = StateValue.Int32(count), ["previous"] = StateValue.Reference(previous), ["next"] = StateValue.Reference(0) });
        if (previous != 0) state.Entities[previous] = state.Entities[previous].WithField("next", StateValue.Reference(id));
        return id;
    }
    /// <summary>Restores physical head-to-tail fragments; registering afresh would change sparse-slot cancellation order.</summary>
    public static IReadOnlyList<IReadOnlyList<long>> RestoreBucket(SnapshotBuilder state, long source, int bucket, IEnumerable<NativeCancellationFragment> fragments)
    {
        var row = Read(state, source); var buckets = row.Fields["buckets"].AsReferences().ToArray();
        if (bucket < 0 || bucket >= buckets.Length || buckets[bucket] != 0 || row.Fields["state"].AsInt32() == 2) throw new InvalidOperationException("Cancellation bucket cannot be replaced.");
        var result = new List<IReadOnlyList<long>>(); long previous = 0;
        foreach (var captured in fragments)
        {
            if (captured.Callbacks.Count < 1 || captured.Callbacks.Count > 4096) throw new ArgumentException("Invalid native cancellation fragment size.");
            var fragment = AllocateFragment(state, source, captured.Callbacks.Count, previous); var slots = new long[captured.Callbacks.Count];
            for (var i = 0; i < slots.Length; i++)
            {
                var callback = captured.Callbacks[i]; if (callback == 0) continue;
                if (state.Entities[callback].Definition != NativeTaskCompletion.CallbackDefinition) throw new ArgumentException("Imported cancellation callback is unbound.");
                var registration = CilHeap.Next(state); slots[i] = registration;
                state.Entities[registration] = new StateEntity(registration, EntityKind.PendingEffect, RegistrationDefinition, source, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["callback"] = StateValue.Reference(callback), ["fragment"] = StateValue.Reference(fragment), ["index"] = StateValue.Int32(i) });
            }
            state.Entities[fragment] = state.Entities[fragment].WithField("slots", StateValue.References(slots)).WithField("free", StateValue.Int32(captured.FreeCount));
            result.Add(Array.AsReadOnly(slots)); previous = fragment;
        }
        buckets[bucket] = previous; state.Entities[source] = state.Entities[source].WithField("buckets", StateValue.References(buckets)); return result;
    }
    public static NativeCancellationRegistration Register(SnapshotBuilder state, long source, long callback, int bucket)
    {
        var row = Read(state, source);
        if (state.Entities[callback].Definition != NativeTaskCompletion.CallbackDefinition) throw new ArgumentException("Cancellation callback is not bound.");
        if (row.Fields["requested"].AsBoolean()) return new NativeCancellationRegistration(0, NativeTaskCompletion.ScheduleCallback(state, source, callback));
        if (row.Fields["disposed"].AsBoolean()) return new NativeCancellationRegistration(0, 0);
        var buckets = row.Fields["buckets"].AsReferences().ToArray();
        if (bucket < 0 || bucket >= buckets.Length) throw new ArgumentOutOfRangeException(nameof(bucket));
        var tail = buckets[bucket];
        if (tail == 0) { tail = AllocateFragment(state, source, 4, 0); buckets[bucket] = tail; state.Entities[source] = row.WithField("buckets", StateValue.References(buckets)); }
        var registration = CilHeap.Next(state);
        while (true)
        {
            while (state.Entities[tail].Fields["next"].AsReference() != 0) tail = state.Entities[tail].Fields["next"].AsReference();
            for (var fragment = tail; fragment != 0; fragment = state.Entities[fragment].Fields["previous"].AsReference())
            {
                var part = state.Entities[fragment]; var free = part.Fields["free"].AsInt32();
                if (free < 1) free = unchecked(free - 1);
                var slots = part.Fields["slots"].AsReferences().ToArray();
                if (free > 0 || free < -10)
                {
                    var start = (slots.Length - free) % slots.Length;
                    if (start < 0) { start = 0; free = unchecked(free - 1); }
                    for (var n = 0; n < slots.Length; n++)
                    {
                        var index = (start + n) % slots.Length; if (slots[index] != 0) continue;
                        slots[index] = registration;
                        state.Entities[fragment] = part.WithField("slots", StateValue.References(slots)).WithField("free", StateValue.Int32(Math.Max(0, unchecked(free - 1))));
                        state.Entities[registration] = new StateEntity(registration, EntityKind.PendingEffect, RegistrationDefinition, source, StateLifetime.Continuation,
                            new Dictionary<string, StateValue> { ["callback"] = StateValue.Reference(callback), ["fragment"] = StateValue.Reference(fragment), ["index"] = StateValue.Int32(index) });
                        buckets[bucket] = tail; state.Entities[source] = state.Entities[source].WithField("buckets", StateValue.References(buckets));
                        return new NativeCancellationRegistration(registration, 0);
                    }
                }
                state.Entities[fragment] = part.WithField("free", StateValue.Int32(free));
            }
            var size = state.Entities[tail].Fields["slots"].AsReferences().Count;
            tail = AllocateFragment(state, source, Math.Min(4096, size * 2), tail);
        }
    }
    public static bool Unregister(SnapshotBuilder state, long registration)
    {
        if (registration == 0) return false;
        var row = state.Entities[registration]; if (row.Definition != RegistrationDefinition) throw new NotSupportedException("Unknown cancellation registration.");
        var part = state.Entities[row.Fields["fragment"].AsReference()]; var index = row.Fields["index"].AsInt32(); var slots = part.Fields["slots"].AsReferences().ToArray();
        var found = slots[index]; if (found == registration) slots[index] = 0;
        // SafeAtomicRemove increments the free estimate even when another callback occupies this reused slot.
        state.Entities[part.Id] = part.WithField("slots", StateValue.References(slots))
            .WithField("free", StateValue.Int32(unchecked(part.Fields["free"].AsInt32() + (found == 0 ? 0 : 1))));
        return found == registration;
    }
    public static bool Begin(SnapshotBuilder state, long source, bool throwOnFirst)
    {
        var row = Read(state, source);
        if (row.Fields["disposed"].AsBoolean()) throw new NativeRuleFaultException("The CancellationTokenSource has been disposed.", typeof(ObjectDisposedException).FullName!);
        if (row.Fields["requested"].AsBoolean()) return false;
        state.Entities[source] = row.WithField("requested", StateValue.Boolean(true)).WithField("state", StateValue.Int32(2))
            .WithField("runningBuckets", row.Fields["buckets"]).WithField("bucket", StateValue.Int32(-1)).WithField("fragment", StateValue.Reference(0))
            .WithField("index", StateValue.Int32(-1)).WithField("throwFirst", StateValue.Boolean(throwOnFirst)).WithField("errors", StateValue.References(Array.Empty<long>()));
        return true;
    }
    public static long Next(SnapshotBuilder state, long source)
    {
        var row = Read(state, source);
        if (row.Fields["state"].AsInt32() != 2 || row.Fields["executing"].AsReference() != 0) throw new InvalidOperationException("Cancellation cursor has an uncompleted callback.");
        var buckets = row.Fields["runningBuckets"].AsReferences(); var bucket = row.Fields["bucket"].AsInt32();
        var fragment = row.Fields["fragment"].AsReference(); var index = row.Fields["index"].AsInt32();
        while (true)
        {
            while (fragment == 0)
            {
                if (++bucket >= buckets.Count) return 0;
                fragment = buckets[bucket]; if (fragment != 0) index = state.Entities[fragment].Fields["slots"].AsReferences().Count - 1;
            }
            if (index < 0) { fragment = state.Entities[fragment].Fields["previous"].AsReference(); if (fragment != 0) index = state.Entities[fragment].Fields["slots"].AsReferences().Count - 1; continue; }
            var registration = state.Entities[fragment].Fields["slots"].AsReferences()[index--];
            row = row.WithField("bucket", StateValue.Int32(bucket)).WithField("fragment", StateValue.Reference(fragment)).WithField("index", StateValue.Int32(index));
            state.Entities[source] = row;
            if (registration == 0 || !Unregister(state, registration)) continue;
            state.Entities[source] = state.Entities[source].WithField("executing", StateValue.Reference(registration));
            return NativeTaskCompletion.ScheduleCallback(state, source, state.Entities[registration].Fields["callback"].AsReference());
        }
    }
    public static bool Complete(SnapshotBuilder state, long source, string errorType = "", string message = "")
    {
        var row = Read(state, source);
        if (row.Fields["state"].AsInt32() != 2 || row.Fields["executing"].AsReference() == 0) throw new InvalidOperationException("No cancellation callback is active.");
        if (errorType.Length != 0)
        {
            var id = CilHeap.Next(state);
            state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, "aura:cancellation-error/v1", source, StateLifetime.Continuation,
                new Dictionary<string, StateValue> { ["type"] = StateValue.Text(errorType), ["message"] = StateValue.Text(message) });
            row = row.WithField("errors", StateValue.References(row.Fields["errors"].AsReferences().Concat(new[] { id })));
        }
        state.Entities[source] = row.WithField("executing", StateValue.Reference(0));
        return errorType.Length != 0 && row.Fields["throwFirst"].AsBoolean();
    }
    public static void Finish(SnapshotBuilder state, long source)
    {
        var row = Read(state, source); state.Entities[source] = row.WithField("state", StateValue.Int32(3)).WithField("executing", StateValue.Reference(0));
    }
    public static void Dispose(SnapshotBuilder state, long source)
    {
        var row = Read(state, source);
        state.Entities[source] = row.WithField("disposed", StateValue.Boolean(true)).WithField("buckets", StateValue.References(new long[row.Fields["buckets"].AsReferences().Count]));
    }
}

public sealed class NativeCancellationFragment
{
    public NativeCancellationFragment(IEnumerable<long> callbacks, int freeCount) { Callbacks = Array.AsReadOnly(callbacks.ToArray()); FreeCount = freeCount; }
    public IReadOnlyList<long> Callbacks { get; }
    public int FreeCount { get; }
}

public readonly struct NativeCancellationRegistration
{
    public NativeCancellationRegistration(long registration, long invocation) { Registration = registration; Invocation = invocation; }
    public long Registration { get; }
    public long Invocation { get; }
}
