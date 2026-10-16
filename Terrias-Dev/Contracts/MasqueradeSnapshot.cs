using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Terrias.Dll.Contracts;

[Flags]
public enum MasqueradeFields
{
    None = 0,
    Health = 1,
    Power = 2,
    Shield = 4,
    Buffs = 8,
    All = Health | Power | Shield | Buffs
}

/// <summary>Value data only: never retains a live buff, executor or event listener.</summary>
public sealed class MasqueradeBuff
{
    public MasqueradeBuff(string id, string name, bool positive, int level, int upperBound,
        int reducePerTurn = 0, int reducePerUse = 0, int reducePerAttacked = 0,
        IReadOnlyDictionary<string, string>? variables = null)
    {
        Id = id;
        Name = name;
        Positive = positive;
        UpperBound = Math.Max(0, upperBound);
        Level = Math.Min(UpperBound, Math.Max(0, level));
        ReducePerTurn = Math.Max(0, reducePerTurn);
        ReducePerUse = Math.Max(0, reducePerUse);
        ReducePerAttacked = Math.Max(0, reducePerAttacked);
        Variables = new ReadOnlyDictionary<string, string>(variables == null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : variables.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
    }

    public string Id { get; }
    public string Name { get; }
    public bool Positive { get; }
    public int Level { get; }
    public int UpperBound { get; }
    public int ReducePerTurn { get; }
    public int ReducePerUse { get; }
    public int ReducePerAttacked { get; }
    public IReadOnlyDictionary<string, string> Variables { get; }
    public MasqueradeBuff WithLevel(int level) => new(Id, Name, Positive, level, UpperBound,
        ReducePerTurn, ReducePerUse, ReducePerAttacked, Variables);
}

public sealed class MasqueradeSnapshot
{
    public MasqueradeSnapshot(int? health = null, int? power = null, int? shield = null,
        IEnumerable<MasqueradeBuff>? buffs = null)
    {
        Health = health;
        Power = power;
        Shield = shield;
        BuffsRecorded = buffs != null;
        var copy = new Dictionary<string, MasqueradeBuff>(StringComparer.Ordinal);
        foreach (var buff in buffs ?? Enumerable.Empty<MasqueradeBuff>()) copy[buff.Id] = buff;
        Buffs = new ReadOnlyDictionary<string, MasqueradeBuff>(copy);
    }

    public int? Health { get; }
    public int? Power { get; }
    public int? Shield { get; }
    public bool BuffsRecorded { get; }
    public IReadOnlyDictionary<string, MasqueradeBuff> Buffs { get; }
    public int BuffLevel(string id) => Buffs.TryGetValue(id, out var buff) ? buff.Level : 0;
    public int PositiveCount => Buffs.Values.Count(buff => buff.Positive && buff.Level > 0);
    public int NegativeCount => Buffs.Values.Count(buff => !buff.Positive && buff.Level > 0);
    public int BuffCount => Buffs.Values.Count(buff => buff.Level > 0);
    public long BuffTotal(bool positive) => Buffs.Values.Where(buff => buff.Positive == positive).Sum(buff => (long)buff.Level);

    public bool Has(MasqueradeFields fields) => fields != MasqueradeFields.None
        && (fields & ~MasqueradeFields.All) == 0
        && (!fields.HasFlag(MasqueradeFields.Health) || Health.HasValue)
        && (!fields.HasFlag(MasqueradeFields.Power) || Power.HasValue)
        && (!fields.HasFlag(MasqueradeFields.Shield) || Shield.HasValue)
        && (!fields.HasFlag(MasqueradeFields.Buffs) || BuffsRecorded);

    public MasqueradeSnapshot Replace(MasqueradeFields fields, MasqueradeSnapshot source, string? buffId = null)
    {
        IEnumerable<MasqueradeBuff>? buffs = BuffsRecorded ? Buffs.Values : null;
        if (fields.HasFlag(MasqueradeFields.Buffs))
        {
            if (buffId == null) buffs = source.BuffsRecorded ? source.Buffs.Values : null;
            else
            {
                var changed = Buffs.Values.Where(buff => buff.Id != buffId).ToList();
                if (source.Buffs.TryGetValue(buffId, out var selected)) changed.Add(selected);
                buffs = changed;
            }
        }
        return new MasqueradeSnapshot(
            fields.HasFlag(MasqueradeFields.Health) ? source.Health : Health,
            fields.HasFlag(MasqueradeFields.Power) ? source.Power : Power,
            fields.HasFlag(MasqueradeFields.Shield) ? source.Shield : Shield, buffs);
    }
}
