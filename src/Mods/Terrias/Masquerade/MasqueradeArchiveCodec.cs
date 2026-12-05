using Aura.Core.Api.Combat.Careers;
using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Terrias.Masquerade;

public static class MasqueradeArchiveCodec
{
    private static DataContractJsonSerializer Serializer()=>new(typeof(MasqueradeArchive),
        new DataContractJsonSerializerSettings {UseSimpleDictionaryFormat=true,MaxItemsInObjectGraph=65536});

    public static string Encode(MasqueradeState state, string adventure, string owner, int level)
    {
        using var bytes=new MemoryStream();
        Serializer().WriteObject(bytes,new MasqueradeArchive
        {
            AdventureId = adventure, OwnerId = owner, Level = Math.Max(0, Math.Min(99, level)),
            Record = Save(state.Record), Minimum = Save(state.Minimum), Maximum = Save(state.Maximum)
        });
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    public static bool TryDecode(string json, string adventure, string owner, out MasqueradeState state, out int level)
    {
        state = new MasqueradeState(); level = 0;
        if (string.IsNullOrWhiteSpace(json) || json.Length > 524288) return false;
        try
        {
            using var bytes=new MemoryStream(Encoding.UTF8.GetBytes(json));
            var archive = Serializer().ReadObject(bytes) as MasqueradeArchive;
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
        catch (SerializationException) { return false; }
        catch (FormatException) { return false; }
        catch (System.Xml.XmlException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static MasqueradeSavedSnapshot Save(CareerStatusImage value) => new()
    {
        Health = value.Health, Power = value.Power, Shield = value.Shield,
        BuffsRecorded = value.BuffsRecorded, Buffs = value.Buffs.Values.Select(b=>new MasqueradeSavedBuff{Id=b.Id,Name=b.Name,Positive=b.Positive,
            Level=b.Level,UpperBound=b.UpperBound,ReducePerTurn=b.ReducePerTurn,ReducePerUse=b.ReducePerUse,ReducePerAttacked=b.ReducePerAttacked,
            Variables=b.Variables.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal)}).ToList()
    };
    private static CareerStatusImage Load(MasqueradeSavedSnapshot value) =>
        new(value.Health, value.Power, value.Shield, value.BuffsRecorded ? value.Buffs.Select(b=>new CareerBuffImage(b.Id,b.Name,b.Positive,b.Level,b.UpperBound,
            b.ReducePerTurn,b.ReducePerUse,b.ReducePerAttacked,b.Variables)) : null);
    private static bool Pair(int? min, int? max) => min.HasValue == max.HasValue && (!min.HasValue || min <= max);
    private static bool Valid(MasqueradeSavedSnapshot? value) => value != null
        && (!value.Health.HasValue || value.Health > 0) && (!value.Power.HasValue || value.Power >= 0)
        && (!value.Shield.HasValue || value.Shield >= 0) && value.Buffs != null && value.Buffs.Count <= 512
        && (value.BuffsRecorded || value.Buffs.Count == 0)
        && value.Buffs.All(buff => buff != null && !string.IsNullOrWhiteSpace(buff.Id) && buff.Level >= 0 && buff.Level<=buff.UpperBound
            && buff.ReducePerTurn>=0 && buff.ReducePerUse>=0 && buff.ReducePerAttacked>=0 && buff.Variables!=null && buff.Variables.Count<=512)
        && value.Buffs.Select(buff => buff.Id).Distinct(StringComparer.Ordinal).Count() == value.Buffs.Count;
}
