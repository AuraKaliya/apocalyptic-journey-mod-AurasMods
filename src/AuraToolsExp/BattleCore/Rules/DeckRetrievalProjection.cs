using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Native 25641160 careercard_1 zone/cooldown contract, not a complete card-creation interpreter.</summary>
public sealed class DeckRetrievalProjection
{
    public DeckRetrievalProjection(IEnumerable<long> draw, IEnumerable<long> discard, IEnumerable<long> hand,
        IEnumerable<long> queued, int handCapacity, int? cooldown)
    {
        if (handCapacity < 0) throw new ArgumentOutOfRangeException(nameof(handCapacity));
        Draw = Require.Freeze(draw); Discard = Require.Freeze(discard); Hand = Require.Freeze(hand); Queued = Require.Freeze(queued);
        HandCapacity = handCapacity; Cooldown = cooldown;
        foreach (var zone in new[] { Draw, Discard, Hand, Queued })
            if (zone.Any(id => id <= 0)) throw new ArgumentException("Invalid physical card identities.");
    }
    public IReadOnlyList<long> Draw { get; }
    public IReadOnlyList<long> Discard { get; }
    public IReadOnlyList<long> Hand { get; }
    public IReadOnlyList<long> Queued { get; }
    public int HandCapacity { get; }
    public int? Cooldown { get; }

    public DeckRetrievalStart BeginScript()
    {
        if (Draw.Count == 0) return new DeckRetrievalStart(this, null, "empty-draw");
        var initialized = Copy(cooldown: Cooldown ?? 0);
        if ((long)Hand.Count + Queued.Count >= HandCapacity) return new DeckRetrievalStart(initialized, null, "hand-full");
        var paid = initialized.Copy(cooldown: unchecked(initialized.Cooldown!.Value + 1));
        return new DeckRetrievalStart(paid, new SelectionPrompt(1, Draw.Distinct(), 1, 1, false, true), "selection");
    }

    public DeckRetrievalProjection Resume(SelectionPrompt frozenPrompt, SelectionEndReason reason, long? selected)
    {
        if (reason != SelectionEndReason.Confirmed && reason != SelectionEndReason.UserCancelled)
            throw new NotSupportedException("A callback that did not run is not a cancellation/refund branch.");
        var result = frozenPrompt.Resolve(frozenPrompt.Id, reason, selected.HasValue ? new[] { selected.Value } : Array.Empty<long>());
        if (reason == SelectionEndReason.UserCancelled) return Copy(cooldown: 0);
        var card = result.Selected[0];
        var draw = Draw.ToList(); draw.Remove(card);
        var discard = Discard.ToList(); discard.Remove(card);
        var queued = Queued.ToList();
        if (!Hand.Contains(card) && !queued.Contains(card))
        {
            if ((long)Hand.Count + queued.Count >= HandCapacity) draw.Add(card);
            else queued.Add(card);
        }
        return new DeckRetrievalProjection(draw, discard, Hand, queued, HandCapacity, Cooldown);
    }

    /// <summary>Projects the FIFO creation boundary; card InitScript/event effects must be verified separately.</summary>
    public DeckRetrievalProjection ProjectCreationDrain() =>
        new(Draw, Discard, Hand.Concat(Queued), Array.Empty<long>(), HandCapacity, Cooldown);

    public IReadOnlyList<string> Differences(DeckRetrievalProjection actual)
    {
        if (actual == null) throw new ArgumentNullException(nameof(actual));
        var differences = new List<string>();
        if (!Draw.SequenceEqual(actual.Draw)) differences.Add("draw-order-or-identity");
        if (!Discard.SequenceEqual(actual.Discard)) differences.Add("discard-order-or-identity");
        if (!Hand.SequenceEqual(actual.Hand)) differences.Add("hand-order-or-identity");
        if (!Queued.SequenceEqual(actual.Queued)) differences.Add("creation-queue");
        if (Cooldown != actual.Cooldown) differences.Add("role-skill-cooldown");
        if (HandCapacity != actual.HandCapacity) differences.Add("hand-capacity");
        return differences.AsReadOnly();
    }
    private DeckRetrievalProjection Copy(int cooldown) => new(Draw, Discard, Hand, Queued, HandCapacity, cooldown);
}

public sealed class DeckRetrievalStart
{
    internal DeckRetrievalStart(DeckRetrievalProjection state, SelectionPrompt? prompt, string result)
    { State = state; Prompt = prompt; Result = result; }
    public DeckRetrievalProjection State { get; }
    public SelectionPrompt? Prompt { get; }
    public string Result { get; }
}
