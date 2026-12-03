using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore;

public enum SelectionEndReason : byte
{
    Confirmed, UserCancelled, EmptyCandidates, OpenRejected, BattleTerminated, Faulted
}

public sealed class SelectionResolution
{
    internal SelectionResolution(long promptId, SelectionEndReason reason, IEnumerable<long> selected)
    { PromptId = promptId; Reason = reason; Selected = Require.Freeze(selected); }
    public long PromptId { get; }
    public SelectionEndReason Reason { get; }
    public IReadOnlyList<long> Selected { get; }
}

/// <summary>Produces a typed result only. Refunds and continuation branches belong to the rule program.</summary>
public sealed class SelectionPrompt
{
    public SelectionPrompt(long id, IEnumerable<long> candidates, int minimum, int maximum, bool ordered, bool canCancel, IEnumerable<long>? selected = null)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        if (minimum < 0 || maximum < minimum) throw new ArgumentOutOfRangeException(nameof(minimum));
        Id = id; Candidates = Require.Freeze(candidates); Minimum = minimum; Maximum = maximum;
        Ordered = ordered; CanCancel = canCancel;
        if (Candidates.Any(x => x <= 0) || Candidates.Distinct().Count() != Candidates.Count)
            throw new ArgumentException("Selection candidates must be distinct entity references.");
        var prefix = (selected ?? Array.Empty<long>()).ToArray();
        var candidateSet = new HashSet<long>(Candidates);
        if (prefix.Length > maximum || prefix.Distinct().Count() != prefix.Length || prefix.Any(x => !candidateSet.Contains(x)))
            throw new ArgumentException("Current partial selection is invalid.");
        if (!ordered) Array.Sort(prefix);
        Selected = Require.Freeze(prefix);
    }
    public long Id { get; }
    public IReadOnlyList<long> Candidates { get; }
    public IReadOnlyList<long> Selected { get; }
    public int Minimum { get; }
    public int Maximum { get; }
    public bool Ordered { get; }
    public bool CanCancel { get; }

    public SelectionResolution Resolve(long promptId, SelectionEndReason reason, IEnumerable<long> selected)
    {
        if (promptId != Id) throw new InvalidOperationException("Selection response belongs to another prompt.");
        Require.Defined(reason);
        var items = (selected ?? throw new ArgumentNullException(nameof(selected))).ToArray();
        if (reason == SelectionEndReason.Confirmed)
        {
            if (items.Length < Minimum || items.Length > Maximum || items.Distinct().Count() != items.Length)
                throw new ArgumentException("Selection count or uniqueness is invalid.");
            var candidates = new HashSet<long>(Candidates);
            if (items.Any(id => !candidates.Contains(id))) throw new ArgumentException("Selection contains an unavailable candidate.");
            if (!Ordered) Array.Sort(items);
        }
        else
        {
            if (items.Length != 0) throw new ArgumentException("An incomplete selection cannot report committed choices.");
            if (reason == SelectionEndReason.UserCancelled && !CanCancel) throw new InvalidOperationException("Cancellation is not allowed.");
            if (reason == SelectionEndReason.EmptyCandidates && Candidates.Count != 0) throw new InvalidOperationException("Candidates are not empty.");
        }
        return new SelectionResolution(Id, reason, items);
    }
}
