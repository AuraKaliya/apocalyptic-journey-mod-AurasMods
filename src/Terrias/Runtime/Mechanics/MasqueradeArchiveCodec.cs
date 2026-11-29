using System;
using System.Linq;
using Newtonsoft.Json;
using Terrias.Dll.Contracts;

namespace Terrias.Dll.Mechanics;

public static class MasqueradeArchiveCodec
{
    private static readonly JsonSerializerSettings Settings = new()
    { TypeNameHandling = TypeNameHandling.None, MaxDepth = 24 };

    public static string Encode(MasqueradeState state, string adventure, string owner, int level) =>
        JsonConvert.SerializeObject(new MasqueradeArchive
        {
            AdventureId = adventure, OwnerId = owner, Level = Math.Max(0, Math.Min(99, level)),
            Record = Save(state.Record), Minimum = Save(state.Minimum), Maximum = Save(state.Maximum)
        }, Settings);

    public static bool TryDecode(string json, string adventure, string owner, out MasqueradeState state, out int level)
    {
        state = new MasqueradeState(); level = 0;
        if (string.IsNullOrWhiteSpace(json) || json.Length > 524288) return false;
        try
        {
            var archive = JsonConvert.DeserializeObject<MasqueradeArchive>(json, Settings);
            if (archive == null || archive.Schema != 2 || archive.AdventureId != adventure || archive.OwnerId != owner
                || string.IsNullOrWhiteSpace(adventure) || string.IsNullOrWhiteSpace(owner)
                || archive.Level < 0 || archive.Level > 99
                || !Valid(archive.Record) || !Valid(archive.Minimum) || !Valid(archive.Maximum)) return false;
            var record = Load(archive.Record); var min = Load(archive.Minimum); var max = Load(archive.Maximum);
            if (!Pair(min.Health, max.Health) || !Pair(min.Power, max.Power) || !Pair(min.Shield, max.Shield)
                || min.BuffsRecorded != max.BuffsRecorded
                || min.Buffs.Keys.Except(max.Buffs.Keys).Any() || max.Buffs.Keys.Except(min.Buffs.Keys).Any()
                || min.Buffs.Any(pair => pair.Value.Level > max.BuffLevel(pair.Key))) return false;
            state = new MasqueradeState(record, min, max);
            level = archive.Level;
            return true;
        }
        catch (JsonException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static MasqueradeSavedSnapshot Save(MasqueradeSnapshot value) => new()
    {
        Health = value.Health, Power = value.Power, Shield = value.Shield,
        BuffsRecorded = value.BuffsRecorded, Buffs = value.Buffs.Values.ToList()
    };
    private static MasqueradeSnapshot Load(MasqueradeSavedSnapshot value) =>
        new(value.Health, value.Power, value.Shield, value.BuffsRecorded ? value.Buffs : null);
    private static bool Pair(int? min, int? max) => min.HasValue == max.HasValue && (!min.HasValue || min <= max);
    private static bool Valid(MasqueradeSavedSnapshot? value) => value != null
        && (!value.Health.HasValue || value.Health > 0) && (!value.Power.HasValue || value.Power >= 0)
        && (!value.Shield.HasValue || value.Shield >= 0) && value.Buffs != null && value.Buffs.Count <= 512
        && (value.BuffsRecorded || value.Buffs.Count == 0)
        && value.Buffs.All(buff => buff != null && !string.IsNullOrWhiteSpace(buff.Id) && buff.Level >= 0)
        && value.Buffs.Select(buff => buff.Id).Distinct(StringComparer.Ordinal).Count() == value.Buffs.Count;
}
