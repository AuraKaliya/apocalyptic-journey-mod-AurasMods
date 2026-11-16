using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class DeckPiles
{
    public DeckPiles(IEnumerable<long> draw, IEnumerable<long> discard)
    {
        Draw = Require.Freeze(draw); Discard = Require.Freeze(discard);
        foreach (var zone in new[] { Draw, Discard })
            if (zone.Any(x => x <= 0)) throw new ArgumentException("Invalid physical identities in a card pile.");
    }
    public IReadOnlyList<long> Draw { get; }
    public IReadOnlyList<long> Discard { get; }
    public (long Card, DeckPiles State) DrawTop()
    {
        if (Draw.Count == 0) throw new InvalidOperationException("The native draw operation requires a nonempty pile; refill is a separate operation.");
        return (Draw[Draw.Count - 1], new DeckPiles(Draw.Take(Draw.Count - 1), Discard));
    }
}

public static class DeckRefillRules
{
    public static bool NeedsShuffleEvent(DeckPiles state) => state.Discard.Count > 0;
    /// <summary>
    /// Caller first completes the native Shuffle event (which can mutate either pile), then supplies this state.
    /// Cached Inherent membership must reflect native CardTags or the explicitly completed CardTagCheck.
    /// </summary>
    public static DeckPiles RefillAfterEvent(DeckPiles afterEvent, IReadOnlyCollection<long> inherent, PooledRandom random, string alias, bool includeDiscard = true)
    {
        if (afterEvent == null || inherent == null || random == null) throw new ArgumentNullException();
        var remaining = includeDiscard ? afterEvent.Discard.ToList() : new List<long>();
        var order = new List<long>();
        while (remaining.Count > 0)
        {
            var index = random.RollDefault(alias, 0, remaining.Count - 1).Value;
            order.Add(remaining[index]); remaining.RemoveAt(index);
        }
        order.AddRange(afterEvent.Draw);
        var tags = new HashSet<long>(inherent);
        var partitioned = order.Where(x => !tags.Contains(x)).Concat(order.Where(tags.Contains)).ToArray();
        return new DeckPiles(partitioned, includeDiscard ? Array.Empty<long>() : afterEvent.Discard);
    }
    public static IReadOnlyCollection<string> ParseUncachedTags(string tag, string? specialTag)
    {
        var separators = new[] { '|', ',', '，', ' ', ';', '；' };
        var values = new HashSet<string>((tag ?? throw new ArgumentNullException(nameof(tag))).Replace(" ", "").Split(separators), StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(specialTag)) foreach (var item in specialTag!.Split(separators)) values.Add(item);
        return values.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }
}
