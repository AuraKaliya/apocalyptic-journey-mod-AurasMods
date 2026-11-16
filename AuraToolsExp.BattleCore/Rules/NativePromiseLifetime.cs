using System;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Promise GetResult owns its native finally, including resetting a failed/stale await and returning the physical node.</summary>
public static class NativePromiseLifetime
{
    public const string AutoResetDefinition = "aura:auto-reset-task-source/v1";
    public static void BindPool(SnapshotBuilder state, long source, long pool, bool cancelImmediately = false, long cancellationRegistration = 0)
    {
        var row = state.Entities[source]; var target = state.Entities[pool];
        var type = row.Definition == NativeWaitPromise.Definition ? "WaitUntil" : row.Definition == NativeDelayPromise.Definition ? "Delay:" + row.Fields["kind"].AsText() : row.Definition == AutoResetDefinition ? "AutoReset" : throw new NotSupportedException("Unknown pooled promise.");
        if (target.Definition != NativeTaskPool.Definition || target.Fields["type"].AsText() != type) throw new ArgumentException("Promise pool type differs.");
        if (cancellationRegistration != 0 && state.Entities[cancellationRegistration].Definition != NativeCancellationSource.RegistrationDefinition)
            throw new NotSupportedException("Unknown immediate cancellation registration.");
        state.Entities[source] = row.WithField("task/pool", StateValue.Reference(pool)).WithField("cancelImmediately", StateValue.Boolean(cancelImmediately))
            .WithField("cancellationRegistration", StateValue.Reference(cancellationRegistration));
    }
    public static long RentDelay(SnapshotBuilder state, long owner, long pool, NativeDelayKind kind, int frame, float seconds = 0, int frames = 0)
    {
        var poolRow = state.Entities[pool];
        if (poolRow.Definition != NativeTaskPool.Definition || poolRow.Fields["type"].AsText() != "Delay:" + kind) throw new ArgumentException("Delay pool type differs.");
        if (!state.Entities.ContainsKey(owner) || seconds < 0 || float.IsNaN(seconds) || frames < 0) throw new ArgumentException("Invalid delay input.");
        var id = NativeTaskPool.TryPop(state, pool);
        if (id == 0) id = NativeDelayPromise.Create(state, owner, kind, frame, seconds, frames);
        else
        {
            var row = state.Entities[id];
            if (row.Definition != NativeDelayPromise.Definition || row.Fields["kind"].AsText() != kind.ToString()) throw new InvalidOperationException("Foreign physical promise in pool.");
            row = row.WithField("initialFrame", StateValue.Int32(frame)).WithField("elapsed", StateValue.Float32(0)).WithField("seconds", StateValue.Float32(seconds))
                .WithField("frames", StateValue.Int32(frames)).WithField("currentFrameCount", StateValue.Int32(0)).WithField("result", StateValue.Symbol("Waiting"));
            state.Entities[id] = new StateEntity(id, row.Kind, row.Definition, owner, row.Lifetime, row.Fields);
        }
        BindPool(state, id, pool); return id;
    }
    public static long RentWaitUntil(SnapshotBuilder state, long owner, long pool, RuleProgram predicate)
    {
        var poolRow = state.Entities[pool];
        if (poolRow.Definition != NativeTaskPool.Definition || poolRow.Fields["type"].AsText() != "WaitUntil") throw new ArgumentException("Predicate pool type differs.");
        if (!state.Entities.ContainsKey(owner) || predicate.Parameters.Count != 1) throw new ArgumentException("Invalid predicate binding.");
        var id = NativeTaskPool.TryPop(state, pool);
        if (id == 0) id = NativeWaitPromise.Create(state, owner, predicate);
        else
        {
            var row = state.Entities[id]; if (row.Definition != NativeWaitPromise.Definition) throw new InvalidOperationException("Foreign predicate promise in pool.");
            row = row.WithField("predicate", StateValue.Symbol(predicate.Id)).WithField("predicateFingerprint", StateValue.Text(predicate.Fingerprint));
            state.Entities[id] = new StateEntity(id, row.Kind, row.Definition, owner, row.Lifetime, row.Fields);
        }
        BindPool(state, id, pool); return id;
    }
    public static NativeTaskResult GetResult(SnapshotBuilder state, long source, short token)
    {
        var row = state.Entities[source]; var autoReset = row.Definition == AutoResetDefinition;
        var pooled = autoReset || row.Definition == NativeDelayPromise.Definition || row.Definition == NativeWaitPromise.Definition;
        if (pooled && (!row.Fields.ContainsKey("task/pool") || !row.Fields.ContainsKey("cancelImmediately") || !row.Fields.ContainsKey("cancellationRegistration")))
            throw new NotSupportedException("Pooled GetResult lacks its pool or cancellation-registration semantics.");
        try
        {
            try { return NativeTaskCompletion.GetResult(state, source, token); }
            catch (InvalidOperationException error) { return new NativeTaskResult(NativeTaskStatus.Faulted, StateValue.Reference(0), error.GetType().FullName!, error.Message, 0); }
        }
        finally
        {
            if (pooled && (autoReset || !row.Fields["cancelImmediately"].AsBoolean() || !CancellationRequested(state, source)))
            {
                NativeTaskCompletion.Reset(state, source);
                state.Entities[source] = state.Entities[source].WithField("flow/blocking", StateValue.Boolean(false));
                if (autoReset) NativeTaskPool.TryPush(state, row.Fields["task/pool"].AsReference(), source);
                else
                {
                    NativeCancellationSource.Unregister(state, row.Fields["cancellationRegistration"].AsReference());
                    var current = state.Entities[source];
                    if (current.Definition == NativeWaitPromise.Definition)
                        current = current.WithField("predicate", StateValue.Reference(0)).WithField("predicateFingerprint", StateValue.Text(""));
                    else if (current.Fields["kind"].AsText() == nameof(NativeDelayKind.Frames))
                        current = current.WithField("frames", StateValue.Int32(0)).WithField("currentFrameCount", StateValue.Int32(0));
                    else current = current.WithField("seconds", StateValue.Float32(0)).WithField("elapsed", StateValue.Float32(0));
                    current = current.WithField("cancellation", StateValue.Reference(0)).WithField("cancelImmediately", StateValue.Boolean(false))
                        .WithField("version", StateValue.Int32(NativeTaskCompletion.Version(state, source))).WithField("cancellationRegistration", StateValue.Reference(0));
                    state.Entities[source] = new StateEntity(current.Id, current.Kind, current.Definition, current.OwnerId, current.Lifetime,
                        current.Fields.Where(pair => pair.Key != "async/program" && pair.Key != "async/fingerprint" && pair.Key != "async/completion"));
                    NativeTaskPool.TryPush(state, row.Fields["task/pool"].AsReference(), source);
                }
            }
        }
    }
    public static long RentCancelled(SnapshotBuilder state, long owner, long pool, long cancellation)
    {
        if (!state.Entities.ContainsKey(owner) || pool == 0 || !state.Entities.TryGetValue(pool, out var poolRow) || poolRow.Definition != NativeTaskPool.Definition || poolRow.Fields["type"].AsText() != "AutoReset")
            throw new NotSupportedException("Pre-cancelled creation requires its admitted native AutoReset pool.");
        if (state.Entities[cancellation].Definition != NativeCancellationSource.Definition) throw new NotSupportedException("Unknown pre-cancellation token.");
        var id = NativeTaskPool.TryPop(state, pool);
        if (id == 0)
        {
            id = CilHeap.Next(state);
            state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, AutoResetDefinition, owner, StateLifetime.Continuation, Array.Empty<System.Collections.Generic.KeyValuePair<string, StateValue>>());
            NativeTaskCompletion.Initialize(state, id, StateValue.Int32(0));
        }
        var row = state.Entities[id];
        if (row.Definition != AutoResetDefinition) throw new InvalidOperationException("Foreign source in AutoReset pool.");
        state.Entities[id] = new StateEntity(id, row.Kind, row.Definition, owner, row.Lifetime, row.Fields);
        state.Entities[id] = state.Entities[id].WithField("version", StateValue.Int32(NativeTaskCompletion.Version(state, id)));
        BindPool(state, id, pool);
        NativeTaskCompletion.TrySet(state, id, NativeTaskStatus.Cancelled, cancellation: cancellation); return id;
    }
    public static bool CancellationRequested(SnapshotBuilder state, long source)
    {
        var row = state.Entities[source];
        var token = row.Fields.TryGetValue("cancellation", out var cancellation) ? cancellation.AsReference() : 0;
        if (token == 0) return false;
        var captured = state.Entities[token];
        if (captured.Definition != "aura:cancellation-source/v1") throw new NotSupportedException("Unknown cancellation source.");
        return captured.Fields["requested"].AsBoolean();
    }
}
