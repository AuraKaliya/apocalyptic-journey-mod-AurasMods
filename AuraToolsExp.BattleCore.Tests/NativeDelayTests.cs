using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class NativeDelayTests
{
    internal static int Run()
    {
        var checks = 0; void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); checks++; }
        var state = VitalRuleTests.CreateSnapshot().Fork();
        var scaled = NativeDelayPromise.Create(state, 2, NativeDelayKind.Scaled, 10, .2f);
        var unscaled = NativeDelayPromise.Create(state, 2, NativeDelayKind.Unscaled, 10, .2f);
        var zero = NativeDelayPromise.Create(state, 2, NativeDelayKind.Scaled, 10);
        var frames = NativeDelayPromise.Create(state, 2, NativeDelayKind.Frames, 10, frames: 2);
        var zeroFrames = NativeDelayPromise.Create(state, 2, NativeDelayKind.Frames, 10);
        var cancelled = NativeDelayPromise.Create(state, 2, NativeDelayKind.Frames, 10);
        var clock = new NativeFrameClock(10, .1f, .2f);
        Check(NativeDelayPromise.MoveNext(state, scaled, clock, false) == NativeDelayResult.Waiting, "Creation frame does not accrue delta time");
        Check(NativeDelayPromise.MoveNext(state, zero, clock, false) == NativeDelayResult.Waiting, "Delay zero still observes its first-frame fence");
        Check(NativeDelayPromise.MoveNext(state, zeroFrames, clock, false) == NativeDelayResult.Succeeded, "DelayFrame zero completes in its creation frame");
        Check(NativeDelayPromise.MoveNext(state, cancelled, clock, true) == NativeDelayResult.Cancelled, "Cancellation precedes the frame-zero success branch");
        Check(NativeDelayPromise.MoveNext(state, frames, clock, false) == NativeDelayResult.Waiting, "Nonzero frame delay excludes creation frame");
        state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork(); clock = new NativeFrameClock(11, .1f, .2f);
        Check(NativeDelayPromise.MoveNext(state, scaled, clock, false) == NativeDelayResult.Waiting && NativeDelayPromise.MoveNext(state, unscaled, clock, false) == NativeDelayResult.Succeeded, "Time-stop affects scaled timers without changing unscaled deadlines");
        Check(NativeDelayPromise.MoveNext(state, frames, clock, false) == NativeDelayResult.Waiting, "One frame is one MoveNext, not elapsed seconds");
        clock = new NativeFrameClock(12, .1f, .2f);
        Check(NativeDelayPromise.MoveNext(state, scaled, clock, false) == NativeDelayResult.Succeeded && NativeDelayPromise.MoveNext(state, frames, clock, false) == NativeDelayResult.Succeeded, "Restored timers finish at the native threshold");
        Check(NativeDelayPromise.MoveNext(state, scaled, clock, false) == NativeDelayResult.Succeeded,
            "A repeated physical runner slot still executes the native body; the completion core owns one-shot notification");
        return checks;
    }
}
