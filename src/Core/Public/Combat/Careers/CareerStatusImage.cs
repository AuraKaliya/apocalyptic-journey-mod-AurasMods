using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Aura.Core.Api.Combat.Careers;

[Flags]
public enum CareerStatusFields
{
    None = 0,
    Health = 1,
    Power = 2,
    Shield = 4,
    Buffs = 8,
    All = Health | Power | Shield | Buffs
}

/// <summary>Value data only: never retains a live buff, executor or event listener.</summary>
public sealed class CareerBuffImage
{
    public CareerBuffImage(string id, string name, bool positive, int level, int upperBound,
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
    public CareerBuffImage WithLevel(int level) => new(Id, Name, Positive, level, UpperBound,
        ReducePerTurn, ReducePerUse, ReducePerAttacked, Variables);
}

public sealed class CareerStatusImage
{
    public CareerStatusImage(int? health = null, int? power = null, int? shield = null,
        IEnumerable<CareerBuffImage>? buffs = null)
    {
        Health = health;
        Power = power;
        Shield = shield;
        BuffsRecorded = buffs != null;
        var copy = new Dictionary<string, CareerBuffImage>(StringComparer.Ordinal);
        foreach (var buff in buffs ?? Enumerable.Empty<CareerBuffImage>()) copy[buff.Id] = buff;
        Buffs = new ReadOnlyDictionary<string, CareerBuffImage>(copy);
    }

    public int? Health { get; }
    public int? Power { get; }
    public int? Shield { get; }
    public bool BuffsRecorded { get; }
    public IReadOnlyDictionary<string, CareerBuffImage> Buffs { get; }
    public int BuffLevel(string id) => Buffs.TryGetValue(id, out var buff) ? buff.Level : 0;
    public int PositiveCount => Buffs.Values.Count(buff => buff.Positive && buff.Level > 0);
    public int NegativeCount => Buffs.Values.Count(buff => !buff.Positive && buff.Level > 0);
    public int BuffCount => Buffs.Values.Count(buff => buff.Level > 0);
    public long BuffTotal(bool positive) => Buffs.Values.Where(buff => buff.Positive == positive).Sum(buff => (long)buff.Level);

    public bool Has(CareerStatusFields fields) => fields != CareerStatusFields.None
        && (fields & ~CareerStatusFields.All) == 0
        && (!fields.HasFlag(CareerStatusFields.Health) || Health.HasValue)
        && (!fields.HasFlag(CareerStatusFields.Power) || Power.HasValue)
        && (!fields.HasFlag(CareerStatusFields.Shield) || Shield.HasValue)
        && (!fields.HasFlag(CareerStatusFields.Buffs) || BuffsRecorded);

    public CareerStatusImage Replace(CareerStatusFields fields, CareerStatusImage source, string? buffId = null)
    {
        IEnumerable<CareerBuffImage>? buffs = BuffsRecorded ? Buffs.Values : null;
        if (fields.HasFlag(CareerStatusFields.Buffs))
        {
            if (buffId == null) buffs = source.BuffsRecorded ? source.Buffs.Values : null;
            else
            {
                var changed = Buffs.Values.Where(buff => buff.Id != buffId).ToList();
                if (source.Buffs.TryGetValue(buffId, out var selected)) changed.Add(selected);
                buffs = changed;
            }
        }
        return new CareerStatusImage(
            fields.HasFlag(CareerStatusFields.Health) ? source.Health : Health,
            fields.HasFlag(CareerStatusFields.Power) ? source.Power : Power,
            fields.HasFlag(CareerStatusFields.Shield) ? source.Shield : Shield, buffs);
    }
}
