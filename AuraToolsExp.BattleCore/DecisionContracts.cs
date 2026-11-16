using System;

namespace AuraToolsExp.BattleCore;

public sealed class DecisionDeadline
{
    public DecisionDeadline(long startedAt, long ticksPerSecond, int milliseconds = 200)
    {
        if (startedAt < 0 || ticksPerSecond <= 0 || milliseconds <= 0) throw new ArgumentOutOfRangeException(nameof(startedAt));
        StartedAt = startedAt; TicksPerSecond = ticksPerSecond; Milliseconds = milliseconds;
    }
    public long StartedAt { get; }
    public long TicksPerSecond { get; }
    public int Milliseconds { get; }
    public double RemainingMilliseconds(long now)
    {
        if (now < StartedAt) return 0;
        return Math.Max(0, Milliseconds - (now - StartedAt) * (1000d / TicksPerSecond));
    }
    public bool Expired(long now) => RemainingMilliseconds(now) <= 0;
}

public enum CommitRejection { None, Expired, ExecutionChanged, StateChanged, IllegalAction }

public sealed class DecisionTicket
{
    public DecisionTicket(BattleSnapshot source, DecisionDeadline deadline)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        Execution = source.Execution; Fingerprint = SnapshotCodec.SemanticFingerprint(source);
        Deadline = deadline ?? throw new ArgumentNullException(nameof(deadline));
    }
    public ExecutionStamp Execution { get; }
    public string Fingerprint { get; }
    public DecisionDeadline Deadline { get; }

    // The native bridge must perform this check and the actual commit on its main-thread transaction.
    public CommitRejection Check(BattleSnapshot current, Func<long> timestamp, Func<bool> stillLegal)
    {
        if (current == null) throw new ArgumentNullException(nameof(current));
        if (timestamp == null) throw new ArgumentNullException(nameof(timestamp));
        if (stillLegal == null) throw new ArgumentNullException(nameof(stillLegal));
        if (Deadline.Expired(timestamp())) return CommitRejection.Expired;
        if (!Execution.Matches(current.Execution)) return CommitRejection.ExecutionChanged;
        if (Fingerprint != SnapshotCodec.SemanticFingerprint(current)) return CommitRejection.StateChanged;
        if (Deadline.Expired(timestamp())) return CommitRejection.Expired;
        var legal = stillLegal();
        if (Deadline.Expired(timestamp())) return CommitRejection.Expired;
        return legal ? CommitRejection.None : CommitRejection.IllegalAction;
    }
}

public enum OutcomeKind { BattleWon, AdventureCleared, AdventureDefeated, Interrupted, UnsupportedRules }

public static class AdventureLabels
{
    public static bool TryGetTerminalLabel(OutcomeKind outcome, out float label)
    {
        Require.Defined(outcome);
        label = 0;
        if (outcome == OutcomeKind.AdventureCleared) { label = 1; return true; }
        return outcome == OutcomeKind.AdventureDefeated;
    }
}
