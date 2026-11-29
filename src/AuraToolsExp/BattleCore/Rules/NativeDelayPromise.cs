using System;
using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public enum NativeDelayKind { Scaled, Unscaled, Frames, NextFrame }
public enum NativeDelayResult { Waiting, Succeeded, Cancelled }

/// <summary>Explicit engine input, sampled for a PlayerLoop phase; prediction CPU time is never a clock.</summary>
public readonly struct NativeFrameClock
{
    public NativeFrameClock(int frame, float deltaTime, float unscaledDeltaTime)
    { Frame = frame; DeltaTime = deltaTime; UnscaledDeltaTime = unscaledDeltaTime; ScaledTime = null; UnscaledTime = null; }
    public NativeFrameClock(int frame, float deltaTime, float unscaledDeltaTime, float scaledTime, float unscaledTime)
    {
        if (float.IsNaN(scaledTime) || float.IsInfinity(scaledTime) || float.IsNaN(unscaledTime) || float.IsInfinity(unscaledTime)) throw new ArgumentException("Invalid absolute engine clock.");
        Frame = frame; DeltaTime = deltaTime; UnscaledDeltaTime = unscaledDeltaTime; ScaledTime = scaledTime; UnscaledTime = unscaledTime;
    }
    public int Frame { get; }
    public float DeltaTime { get; }
    public float UnscaledDeltaTime { get; }
    // Unity's absolute clock is rounded independently of deltaTime. Native traces
    // provide these samples; synthetic drivers may intentionally integrate deltas.
    public float? ScaledTime { get; }
    public float? UnscaledTime { get; }
}

/// <summary>
/// Pinned UniTask DelayPromise, DelayIgnoreTimeScalePromise, DelayFramePromise and NextFramePromise
/// MoveNext bodies. Completion delivery and pooled reuse belong to the caller;
/// this body does not erase the task when its old runner slot finishes.
/// </summary>
public static class NativeDelayPromise
{
    public const string Definition = "aura:delay-promise/v1";
    public static long Create(SnapshotBuilder state, long owner, NativeDelayKind kind, int initialFrame, float seconds = 0, int frames = 0, short version = 0)
    {
        Require.Defined(kind);
        if (!state.Entities.ContainsKey(owner) || seconds < 0 || float.IsNaN(seconds) || frames < 0) throw new ArgumentException("Invalid delay input.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, Definition, owner, StateLifetime.Continuation,
            new Dictionary<string, StateValue> {
                ["assembly"] = StateValue.Text(NativePlayerLoop.AssemblyHash), ["kind"] = StateValue.Symbol(kind.ToString()),
                ["initialFrame"] = StateValue.Int32(initialFrame), ["elapsed"] = StateValue.Float32(0), ["seconds"] = StateValue.Float32(seconds),
                ["frames"] = StateValue.Int32(frames), ["currentFrameCount"] = StateValue.Int32(0), ["version"] = StateValue.Int32(version),
                ["result"] = StateValue.Symbol("Waiting") });
        NativeTaskCompletion.Initialize(state, id, kind == NativeDelayKind.Frames ? StateValue.Int32(0) : StateValue.Reference(0), version);
        return id;
    }

    public static NativeDelayResult MoveNext(SnapshotBuilder state, long promise, NativeFrameClock clock, bool cancellationRequested)
    {
        var row = state.Entities[promise];
        if (row.Definition != Definition || row.Fields["assembly"].AsText() != NativePlayerLoop.AssemblyHash) throw new NotSupportedException("Unknown promise implementation.");
        var kind = row.Fields["kind"].AsText();
        if (kind != "Scaled" && kind != "Unscaled" && kind != "Frames"&&kind!="NextFrame") throw new NotSupportedException("Unknown promise clock.");
        NativeDelayResult Finish(NativeDelayResult result)
        { state.Entities[promise] = row.WithField("result", StateValue.Symbol(result.ToString())); return result; }
        if (cancellationRequested) return Finish(NativeDelayResult.Cancelled);
        var initial = row.Fields["initialFrame"].AsInt32();if(kind=="NextFrame")return initial==clock.Frame?NativeDelayResult.Waiting:Finish(NativeDelayResult.Succeeded);
        if (kind == "Frames")
        {
            var count = row.Fields["currentFrameCount"].AsInt32(); var target = row.Fields["frames"].AsInt32();
            if (count == 0)
            {
                if (target == 0) return Finish(NativeDelayResult.Succeeded);
                if (initial == clock.Frame) return NativeDelayResult.Waiting;
            }
            count = unchecked(count + 1); row = row.WithField("currentFrameCount", StateValue.Int32(count));
            return Finish(count >= target ? NativeDelayResult.Succeeded : NativeDelayResult.Waiting);
        }
        var elapsed = row.Fields["elapsed"].AsFloat32();
        if (elapsed == 0 && initial == clock.Frame) return NativeDelayResult.Waiting;
        elapsed += kind == "Scaled" ? clock.DeltaTime : clock.UnscaledDeltaTime;
        row = row.WithField("elapsed", StateValue.Float32(elapsed));
        return Finish(elapsed >= row.Fields["seconds"].AsFloat32() ? NativeDelayResult.Succeeded : NativeDelayResult.Waiting);
    }
}
