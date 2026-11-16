using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public readonly struct NativeDiceResult
{
    internal NativeDiceResult(int value, int bonus) { Value = value; Bonus = bonus; }
    public int Value { get; }
    public int Bonus { get; }
}

/// <summary>Native Dice.Roll arithmetic. DiceWrapper callbacks are separate ordered rule operations.</summary>
public sealed class PooledRandom
{
    private readonly float[] pool;
    private readonly Dictionary<int, int> cursors;
    private readonly Dictionary<string, int> aliases;
    public PooledRandom(IEnumerable<float> pool, IEnumerable<KeyValuePair<int, int>> cursors, IEnumerable<KeyValuePair<string, int>> aliases)
        : this((pool ?? throw new ArgumentNullException(nameof(pool))).ToArray(), cursors.ToDictionary(x => x.Key, x => x.Value),
            aliases.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal)) { }
    private PooledRandom(float[] pool, Dictionary<int, int> cursors, Dictionary<string, int> aliases)
    {
        if (pool.Length == 0 || pool.Any(x => float.IsNaN(x) || float.IsInfinity(x) || x < 0 || x > 1)) throw new ArgumentException("Invalid native random pool.");
        if (cursors.Any(x => x.Key <= 0 || x.Value < 0 || x.Value >= pool.Length) || aliases.Any(x => string.IsNullOrWhiteSpace(x.Key) || !cursors.ContainsKey(x.Value)))
            throw new ArgumentException("Invalid physical cursor or alias.");
        this.pool = pool; this.cursors = cursors; this.aliases = aliases;
    }
    public int Position(string alias) => cursors[aliases[alias]];
    public IReadOnlyDictionary<int, int> Positions => new ReadOnlyDictionary<int, int>(new Dictionary<int, int>(cursors));
    private PooledRandom(PooledRandom parent)
    { pool = parent.pool; cursors = new Dictionary<int, int>(parent.cursors); aliases = parent.aliases; }
    public PooledRandom Fork() => new(this);
    public NativeDiceResult RollDefault(string alias, int minimum, int maximum)
    {
        var value = Range(alias, minimum, maximum);
        return new NativeDiceResult(Math.Min(maximum, Math.Max(minimum, value)), 0);
    }
    public NativeDiceResult RollCheck(string alias, int lucky)
    { return new NativeDiceResult(unchecked(Range(alias, 1, 100) + lucky), lucky); }
    private int Range(string alias, int minimum, int maximum)
    {
        // Declared supported ranges avoid implementation-defined floating-to-int overflow.
        var span = (long)maximum - minimum + 1;
        if (span < 1 || span > int.MaxValue) throw new NotSupportedException("Native range is outside the certified arithmetic domain.");
        var id = aliases[alias]; var position = cursors[id];
        var sample = pool[position]; cursors[id] = (position + 1) % pool.Length;
        // Native has no Single local between multiplication and conv.i4.
        var scaled = (double)sample * (float)(int)span;
        if (scaled >= 2147483648d) throw new NotSupportedException("Native float-to-int overflow is not a certified rule.");
        return unchecked((int)scaled + minimum);
    }
}
