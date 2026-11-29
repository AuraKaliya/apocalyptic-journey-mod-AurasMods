using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public enum NativeTaskStatus { Pending, Succeeded, Faulted, Cancelled }

/// <summary>
/// Saved UniTaskCompletionSourceCore state. Completion and callback invocation are
/// separate owned operations: a callback can return its source to a pool and reuse
/// it before the old MoveNext invocation returns to PlayerLoopRunner.
/// </summary>
public static class NativeTaskCompletion
{
    public const string Prefix = "task/core/";
    public const string InvocationDefinition = "aura:task-invocation/v1";
    public const string CallbackDefinition = "aura:task-callback/v1";
    private const string Pending = "rule/async/invocations";
    private const string Unobserved = "rule/async/unobserved";

    public static void Initialize(SnapshotBuilder state, long source, StateValue defaultResult, short version = 0)
    {
        var row = state.Entities[source];
        if (row.Fields.ContainsKey(Prefix + "version")) throw new InvalidOperationException("Task core is already initialized.");
        state.Entities[source] = row.WithField(Prefix + "assembly", StateValue.Text(NativePlayerLoop.AssemblyHash))
            .WithField(Prefix + "version", StateValue.Int32(version)).WithField(Prefix + "generation", StateValue.Int64(0))
            .WithField(Prefix + "default", defaultResult);
        Clear(state, source);
    }

    private static void Clear(SnapshotBuilder state, long source)
    {
        var row = state.Entities[source];
        state.Entities[source] = row.WithField(Prefix + "completedCount", StateValue.Int32(0))
            .WithField(Prefix + "result", row.Fields[Prefix + "default"])
            .WithField(Prefix + "status", StateValue.Symbol(nameof(NativeTaskStatus.Pending)))
            .WithField(Prefix + "errorType", StateValue.Text("")).WithField(Prefix + "errorMessage", StateValue.Text(""))
            .WithField(Prefix + "cancellation", StateValue.Reference(0))
            .WithField(Prefix + "unhandled", StateValue.Boolean(false))
            .WithField(Prefix + "continuation", StateValue.Reference(0)).WithField(Prefix + "sentinel", StateValue.Boolean(false));
    }

    private static StateEntity Read(SnapshotBuilder state, long source)
    {
        var row = state.Entities[source];
        if (!row.Fields.TryGetValue(Prefix + "assembly", out var assembly) || assembly.AsText() != NativePlayerLoop.AssemblyHash)
            throw new NotSupportedException("Unknown native task completion contract.");
        return row;
    }
    public static short Version(SnapshotBuilder state, long source) => checked((short)Read(state, source).Fields[Prefix + "version"].AsInt32());
    public static long Generation(SnapshotBuilder state, long source) => Read(state, source).Fields[Prefix + "generation"].AsInt64();
    private static StateEntity Validate(SnapshotBuilder state, long source, short token)
    {
        var row = Read(state, source);
        if (row.Fields[Prefix + "version"].AsInt32() != token) throw new InvalidOperationException("Native task token version does not match.");
        return row;
    }
    public static NativeTaskStatus Status(SnapshotBuilder state, long source, short token)
    {
        var row = Validate(state, source, token);
        return row.Fields[Prefix + "completedCount"].AsInt32() == 0 ||
            row.Fields[Prefix + "continuation"].AsReference() == 0 && !row.Fields[Prefix + "sentinel"].AsBoolean()
            ? NativeTaskStatus.Pending : ParseStatus(row);
    }
    private static NativeTaskStatus ParseStatus(StateEntity row) => (NativeTaskStatus)Enum.Parse(typeof(NativeTaskStatus), row.Fields[Prefix + "status"].AsText());

    /// <summary>GetResult's observed value/error, before the promise-specific finally returns the source to its pool.</summary>
    public static NativeTaskResult GetResult(SnapshotBuilder state, long source, short token)
    {
        var row = Validate(state, source, token);
        if (row.Fields[Prefix + "completedCount"].AsInt32() == 0) throw new InvalidOperationException("Native task has not completed.");
        var status = ParseStatus(row);
        if (status == NativeTaskStatus.Faulted || status == NativeTaskStatus.Cancelled)
            state.Entities[source] = row.WithField(Prefix + "unhandled", StateValue.Boolean(false));
        return new NativeTaskResult(status, row.Fields[Prefix + "result"], row.Fields[Prefix + "errorType"].AsText(),
            row.Fields[Prefix + "errorMessage"].AsText(), row.Fields[Prefix + "cancellation"].AsReference());
    }

    public static long CreateCallback(SnapshotBuilder state, long owner, RuleProgram program)
    {
        if (!state.Entities.ContainsKey(owner) || program.Parameters.Count != 1) throw new ArgumentException("Completion callback takes its captured state owner.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, CallbackDefinition, owner, StateLifetime.Continuation,
            new Dictionary<string, StateValue> { ["program"] = StateValue.Symbol(program.Id), ["fingerprint"] = StateValue.Text(program.Fingerprint) });
        return id;
    }

    /// <returns>An immediate invocation when completion preceded registration, or zero when registered for later.</returns>
    public static long OnCompleted(SnapshotBuilder state, long source, short token, long callback)
    {
        if (callback == 0) throw new ArgumentNullException(nameof(callback));
        if (!state.Entities.TryGetValue(callback, out var body) || body.Definition != CallbackDefinition) throw new ArgumentException("Unbound completion callback.");
        var row = Validate(state, source, token);
        if (row.Fields[Prefix + "continuation"].AsReference() != 0) throw new InvalidOperationException("Native task already has a continuation.");
        if (row.Fields[Prefix + "sentinel"].AsBoolean()) return Invoke(state, source, callback);
        state.Entities[source] = row.WithField(Prefix + "continuation", StateValue.Reference(callback));
        return 0;
    }

    /// <summary>One winning completion; failed duplicate attempts still increment the native completion counter.</summary>
    public static NativeTaskSetResult TrySet(SnapshotBuilder state, long source, NativeTaskStatus status, StateValue? result = null,
        string errorType = "", string errorMessage = "", long cancellation = 0)
    {
        Require.Defined(status);
        if (status == NativeTaskStatus.Faulted && errorType == typeof(OperationCanceledException).FullName) status = NativeTaskStatus.Cancelled;
        if (status == NativeTaskStatus.Pending) throw new ArgumentException("Pending is not a completion.");
        if (status == NativeTaskStatus.Succeeded && result == null) throw new ArgumentNullException(nameof(result));
        if (status == NativeTaskStatus.Faulted && string.IsNullOrWhiteSpace(errorType)) throw new ArgumentException("Fault identity is required.");
        if (cancellation != 0 && !state.Entities.ContainsKey(cancellation)) throw new ArgumentException("Cancellation source is absent.");
        var row = Read(state, source);
        var count = unchecked(row.Fields[Prefix + "completedCount"].AsInt32() + 1);
        row = row.WithField(Prefix + "completedCount", StateValue.Int32(count)); state.Entities[source] = row;
        if (count != 1) return new NativeTaskSetResult(false, 0);
        row = row.WithField(Prefix + "status", StateValue.Symbol(status.ToString()));
        if (status == NativeTaskStatus.Succeeded) row = row.WithField(Prefix + "result", result!);
        else row = row.WithField(Prefix + "unhandled", StateValue.Boolean(true))
            .WithField(Prefix + "errorType", StateValue.Text(status == NativeTaskStatus.Cancelled ? typeof(OperationCanceledException).FullName! : errorType))
            .WithField(Prefix + "errorMessage", StateValue.Text(errorMessage)).WithField(Prefix + "cancellation", StateValue.Reference(cancellation));
        var callback = row.Fields[Prefix + "continuation"].AsReference();
        if (callback == 0) row = row.WithField(Prefix + "sentinel", StateValue.Boolean(true));
        state.Entities[source] = row;
        return new NativeTaskSetResult(true, callback == 0 ? 0 : Invoke(state, source, callback));
    }

    public static void MarkHandled(SnapshotBuilder state, long source)
        => state.Entities[source] = Read(state, source).WithField(Prefix + "unhandled", StateValue.Boolean(false));

    public static void Reset(SnapshotBuilder state, long source)
    {
        var row = Read(state, source);
        if (row.Fields[Prefix + "unhandled"].AsBoolean())
        {
            var notice = CilHeap.Next(state);
            state.Entities[notice] = new StateEntity(notice, EntityKind.PendingEffect, "aura:unobserved-task-error/v1", row.OwnerId, StateLifetime.Continuation,
                new Dictionary<string, StateValue> { ["source"] = StateValue.Reference(source), ["generation"] = row.Fields[Prefix + "generation"],
                    ["errorType"] = row.Fields[Prefix + "errorType"], ["errorMessage"] = row.Fields[Prefix + "errorMessage"], ["cancellation"] = row.Fields[Prefix + "cancellation"] });
            AppendRoot(state, Unobserved, notice);
        }
        state.Entities[source] = state.Entities[source].WithField(Prefix + "version", StateValue.Int32(unchecked((short)(Version(state, source) + 1))))
            .WithField(Prefix + "generation", StateValue.Int64(checked(row.Fields[Prefix + "generation"].AsInt64() + 1)));
        Clear(state, source);
    }

    private static long Invoke(SnapshotBuilder state, long source, long callback)
    {
        var row = Read(state, source);
        return ScheduleCallback(state, source, callback, row.Fields[Prefix + "generation"].AsInt64());
    }
    public static long ScheduleCallback(SnapshotBuilder state, long source, long callback, long generation = 0)
    {
        var row = state.Entities[source]; var body = state.Entities[callback];
        if (body.Definition != CallbackDefinition || generation < 0) throw new ArgumentException("Invalid owned callback.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, InvocationDefinition, row.OwnerId, StateLifetime.Continuation,
            new Dictionary<string, StateValue> { ["source"] = StateValue.Reference(source), ["generation"] = StateValue.Int64(generation),
                ["callback"] = StateValue.Reference(callback), ["phase"] = StateValue.Symbol("pending") });
        AppendRoot(state, Pending, id); return id;
    }
    private static void AppendRoot(SnapshotBuilder state, string key, long id)
    {
        var root = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        state.Entities[root.Id] = root.WithField(key, StateValue.References((root.Fields.TryGetValue(key, out var values) ? values.AsReferences() : Array.Empty<long>()).Concat(new[] { id })));
    }
    public static IReadOnlyList<long> PendingInvocations(SnapshotBuilder state)
    {
        var root = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        return root.Fields.TryGetValue(Pending, out var values) ? values.AsReferences() : Array.Empty<long>();
    }
    public static void ValidateContinuation(SnapshotBuilder state, long source, Func<string, RuleProgram> resolve)
    {
        var row = Read(state, source); var id = row.Fields[Prefix + "continuation"].AsReference();
        if (id == 0) return;
        var callback = state.Entities[id]; var program = resolve(callback.Fields["program"].AsText());
        if (callback.Definition != CallbackDefinition || program.Fingerprint != callback.Fields["fingerprint"].AsText() || program.Parameters.Count != 1)
            throw new NotSupportedException("Native source continuation changed.");
    }
    public static long BeginInvocation(SnapshotBuilder state, long invocation, Func<string, RuleProgram> resolve)
    {
        var row = state.Entities[invocation];
        if (row.Definition != InvocationDefinition || row.Fields["phase"].AsText() != "pending" || !PendingInvocations(state).Contains(invocation))
            throw new InvalidOperationException("Invocation is stale or already running.");
        var callback = state.Entities[row.Fields["callback"].AsReference()];
        var program = resolve(callback.Fields["program"].AsText());
        if (program.Fingerprint != callback.Fields["fingerprint"].AsText() || program.Parameters.Count != 1)
            throw new NotSupportedException("Completion callback program changed.");
        state.Entities[invocation] = row.WithField("phase", StateValue.Symbol("running")); return callback.Id;
    }
    public static void EndInvocation(SnapshotBuilder state, long invocation)
    {
        var row = state.Entities[invocation];
        if (row.Definition != InvocationDefinition || row.Fields["phase"].AsText() != "running" || !PendingInvocations(state).Contains(invocation))
            throw new InvalidOperationException("Invocation does not own a running completion.");
        var root = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        state.Entities[root.Id] = root.WithField(Pending, StateValue.References(PendingInvocations(state).Where(id => id != invocation)));
        state.Entities[invocation] = row.WithField("phase", StateValue.Symbol("completed"));
    }
}

public readonly struct NativeTaskSetResult
{
    public NativeTaskSetResult(bool accepted, long invocation) { Accepted = accepted; Invocation = invocation; }
    public bool Accepted { get; }
    public long Invocation { get; }
}

public sealed class NativeTaskResult
{
    internal NativeTaskResult(NativeTaskStatus status, StateValue value, string errorType, string errorMessage, long cancellation)
    { Status = status; Value = value; ErrorType = errorType; ErrorMessage = errorMessage; Cancellation = cancellation; }
    public NativeTaskStatus Status { get; }
    public StateValue Value { get; }
    public string ErrorType { get; }
    public string ErrorMessage { get; }
    public long Cancellation { get; }
}
