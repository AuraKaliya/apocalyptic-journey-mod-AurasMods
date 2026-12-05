using Aura.Core.Api.Combat.Careers;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Terrias.Masquerade;

/// <summary>The only writer of a player's record and its evolving extrema.</summary>
public sealed class MasqueradeState
{
    public MasqueradeState() { }
    public MasqueradeState(CareerStatusImage record, CareerStatusImage minimum, CareerStatusImage maximum)
    {
        Record = record; Minimum = minimum; Maximum = maximum;
        // Existing adventure payloads retain their history and include the still-retained record.
        UpdateExtrema(record, CareerStatusFields.All);
    }
    public CareerStatusImage Record { get; private set; } = new();
    public CareerStatusImage Minimum { get; private set; } = new();
    public CareerStatusImage Maximum { get; private set; } = new();
    public bool Busy { get; private set; }
    public int Revision { get; private set; }

    public bool Capture(CareerStatusImage current, CareerStatusFields fields)
    {
        if (Busy || !Valid(current, fields)) return false;
        CommitRecord(Record.Replace(fields, current), fields);
        return true;
    }

    public bool CaptureVitals(CareerStatusImage current, int peakIncrease)
    {
        var fields = CareerStatusFields.Health | CareerStatusFields.Shield;
        if (peakIncrease <= 0 || !Capture(current, fields)) return false;
        Maximum = Maximum.Replace(fields, new CareerStatusImage(
            health: Add(Maximum.Health!.Value, peakIncrease), shield: Add(Maximum.Shield!.Value, peakIncrease)));
        return true;
    }

    public bool CaptureBuffs(CareerStatusImage current, int increase)
    {
        if (increase <= 0 || !Capture(current, CareerStatusFields.Buffs)) return false;
        EnhanceBuffs(increase, positiveOnly: false);
        return true;
    }

    private void UpdateExtrema(CareerStatusImage current, CareerStatusFields fields)
    {
        var lows = Minimum.Buffs.Values.ToDictionary(buff => buff.Id, StringComparer.Ordinal);
        var highs = Maximum.Buffs.Values.ToDictionary(buff => buff.Id, StringComparer.Ordinal);
        if (fields.HasFlag(CareerStatusFields.Buffs) && current.BuffsRecorded)
        {
            foreach (var id in current.Buffs.Keys.Union(highs.Keys).ToArray())
            {
                var sample = current.Buffs.TryGetValue(id, out var present) ? present : highs[id].WithLevel(0);
                if (!highs.TryGetValue(id, out var high))
                {
                    highs[id] = sample;
                    lows[id] = Minimum.BuffsRecorded ? sample.WithLevel(0) : sample;
                }
                else
                {
                    if (sample.Level > high.Level) highs[id] = sample;
                    if (sample.Level < lows[id].Level) lows[id] = sample;
                }
            }
        }
        var low = new CareerStatusImage(Lower(Minimum.Health, current.Health),
            Lower(Minimum.Power, current.Power), Lower(Minimum.Shield, current.Shield),
            Minimum.BuffsRecorded || current.BuffsRecorded ? lows.Values : null);
        var highSnapshot = new CareerStatusImage(Higher(Maximum.Health, current.Health),
            Higher(Maximum.Power, current.Power), Higher(Maximum.Shield, current.Shield),
            Maximum.BuffsRecorded || current.BuffsRecorded ? highs.Values : null);
        Minimum = Minimum.Replace(fields, low);
        Maximum = Maximum.Replace(fields, highSnapshot);
    }

    public bool Exchange(CareerStatusImage current, CareerStatusFields fields,
        Func<CareerStatusImage, bool> apply, string? buffId = null)
    {
        if (Busy || !Valid(current, fields) || !Valid(Record, fields)) return false;
        if (buffId != null && (fields != CareerStatusFields.Buffs
            || !current.Buffs.ContainsKey(buffId) && !Record.Buffs.ContainsKey(buffId))) return false;
        var nextCurrent = current;
        var nextRecord = Record;
        if (fields.HasFlag(CareerStatusFields.Health)) ExchangeHealth(ref nextCurrent, ref nextRecord);
        if (fields.HasFlag(CareerStatusFields.Power)) ExchangePower(ref nextCurrent, ref nextRecord);
        if (fields.HasFlag(CareerStatusFields.Shield)) ExchangeShield(ref nextCurrent, ref nextRecord);
        if (fields.HasFlag(CareerStatusFields.Buffs)) ExchangeBuffs(ref nextCurrent, ref nextRecord, buffId);
        return CommitAfterApply(nextCurrent, apply, () =>
        {
            Record = nextRecord;
            UpdateExtrema(nextRecord, fields);
        });
    }

    private static void ExchangeHealth(ref CareerStatusImage current, ref CareerStatusImage record) =>
        ExchangeField(ref current, ref record, CareerStatusFields.Health);
    private static void ExchangePower(ref CareerStatusImage current, ref CareerStatusImage record) =>
        ExchangeField(ref current, ref record, CareerStatusFields.Power);
    private static void ExchangeShield(ref CareerStatusImage current, ref CareerStatusImage record) =>
        ExchangeField(ref current, ref record, CareerStatusFields.Shield);
    private static void ExchangeBuffs(ref CareerStatusImage current, ref CareerStatusImage record, string? buffId) =>
        ExchangeField(ref current, ref record, CareerStatusFields.Buffs, buffId);
    private static void ExchangeField(ref CareerStatusImage current, ref CareerStatusImage record,
        CareerStatusFields field, string? buffId = null)
    {
        var before = current;
        current = current.Replace(field, record, buffId);
        record = record.Replace(field, before, buffId);
    }

    public bool RestorePeak(Func<CareerStatusImage, bool> apply)
    {
        if (Busy || !Maximum.Has(CareerStatusFields.All)) return false;
        var ideal = new CareerStatusImage(Maximum.Health, Maximum.Power, Maximum.Shield,
            Maximum.Buffs.Values.Select(buff => buff.Positive ? buff : Minimum.Buffs[buff.Id]));
        return CommitAfterApply(ideal, apply, () => { });
    }

    public bool Cleanse(string buffId)
    {
        if (Busy || !Record.Buffs.TryGetValue(buffId, out var buff) || buff.Positive || buff.Level <= 0) return false;
        return ReplaceBuff(buff.WithLevel(0));
    }

    public bool CanEnhancePositiveBuffs => Record.Buffs.Values.Any(buff => buff.Positive && buff.Level > 0 && buff.Level < buff.UpperBound);

    public bool EnhancePositiveBuffs(int amount) => EnhanceBuffs(amount, positiveOnly: true);

    private bool EnhanceBuffs(int amount, bool positiveOnly)
    {
        if (Busy || amount <= 0 || !Record.BuffsRecorded) return false;
        var changed = false;
        var buffs = Record.Buffs.Values.Select(buff =>
        {
            if (buff.Level <= 0 || buff.Level >= buff.UpperBound || positiveOnly && !buff.Positive) return buff;
            changed = true;
            return buff.WithLevel((int)Math.Min(buff.UpperBound, (long)buff.Level + amount));
        }).ToArray();
        if (!changed) return false;
        CommitRecord(Record.Replace(CareerStatusFields.Buffs, new CareerStatusImage(buffs: buffs)), CareerStatusFields.Buffs);
        return true;
    }

    public bool CanEnhanceVitals(int percent) => percent > 0
        && (Grow(Record.Health, percent) != Record.Health || Grow(Record.Shield, percent) != Record.Shield);

    public bool EnhanceVitals(int percent)
    {
        if (Busy || !CanEnhanceVitals(percent)) return false;
        var fields = CareerStatusFields.Health | CareerStatusFields.Shield;
        CommitRecord(Record.Replace(fields, new CareerStatusImage(
            health: Grow(Record.Health, percent), shield: Grow(Record.Shield, percent))), fields);
        return true;
    }

    private bool ReplaceBuff(CareerBuffImage buff)
    {
        CommitRecord(Record.Replace(CareerStatusFields.Buffs, new CareerStatusImage(buffs: new[] { buff }), buff.Id), CareerStatusFields.Buffs);
        return true;
    }

    private void CommitRecord(CareerStatusImage next, CareerStatusFields fields)
    {
        Record = next;
        UpdateExtrema(next, fields);
        Revision++;
    }

    private static int Add(int value, int amount) => (int)Math.Min(int.MaxValue, (long)value + amount);
    private static int? Grow(int? value, int percent) => value.HasValue
        ? (int)Math.Min(int.MaxValue, (long)value.Value + (long)value.Value * percent / 100) : null;

    private bool CommitAfterApply(CareerStatusImage next, Func<CareerStatusImage, bool> apply, Action commit)
    {
        Busy = true;
        try
        {
            if (!apply(next)) return false;
            commit();
            Revision++;
            return true;
        }
        finally { Busy = false; }
    }

    private static bool Valid(CareerStatusImage snapshot, CareerStatusFields fields) => snapshot.Has(fields)
        && (!fields.HasFlag(CareerStatusFields.Health) || snapshot.Health > 0)
        && (!fields.HasFlag(CareerStatusFields.Power) || snapshot.Power >= 0)
        && (!fields.HasFlag(CareerStatusFields.Shield) || snapshot.Shield >= 0);
    private static int? Lower(int? old, int? value) => !old.HasValue ? value : !value.HasValue ? old : Math.Min(old.Value, value.Value);
    private static int? Higher(int? old, int? value) => !old.HasValue ? value : !value.HasValue ? old : Math.Max(old.Value, value.Value);
}
