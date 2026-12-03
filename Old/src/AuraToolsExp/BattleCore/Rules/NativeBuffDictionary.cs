using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeBuffDictionary
{
    public const string Definition = "native:BuffDictionarySlots";
    public static IReadOnlyDictionary<string, StateValue> Fields(IEnumerable<string?> keys, IEnumerable<int> free)
    {
        var slots = keys.ToArray(); var vacancies = free.ToArray();
        if (slots.Length > 65536 || !vacancies.OrderBy(i => i).SequenceEqual(Enumerable.Range(0, slots.Length).Where(i => slots[i] == null)) ||
            slots.Where(k => k != null).Distinct(StringComparer.Ordinal).Count() != slots.Count(k => k != null)) throw new InvalidOperationException("Invalid BUFF dictionary layout.");
        var json = new JObject { ["keys"] = new JArray(slots.Select(k => k == null ? JValue.CreateNull() : new JValue(k))), ["free"] = new JArray(vacancies) }.ToString(Formatting.None);
        if (Encoding.UTF8.GetByteCount(json) > 65536) throw new RuleBudgetExceededException();
        return new Dictionary<string, StateValue> { ["layout"] = StateValue.Text(json) };
    }
    public static long Find(SnapshotBuilder state, long owner, string key) => state.Entities[owner].Fields["buffs"].AsReferences()
        .FirstOrDefault(id => state.Entities[id].Fields["BuffId"].AsText() == key);
    public static void Insert(SnapshotBuilder state, long owner, long buff) => Update(state, owner, state.Entities[buff].Fields["BuffId"].AsText(), buff);
    public static void Remove(SnapshotBuilder state, long owner, string key) => Update(state, owner, key, 0);
    private static void Update(SnapshotBuilder state, long owner, string key, long buff)
    {
        if (!state.Entities[owner].Fields.TryGetValue("buffBar/dictionary", out var reference)) throw new NotSupportedException("BUFF dictionary free slots were not captured.");
        var entity = state.Entities[reference.AsReference()];
        if (entity.Definition != Definition) throw new NotSupportedException("Unbound BUFF dictionary.");
        var json = RuleProgramJson.StrictObject(Encoding.UTF8.GetBytes(entity.Fields["layout"].AsText()), 65536);
        RuleProgramJson.Keys(json, "keys", "free");
        var keys = RuleProgramJson.Array(json, "keys").Select(v => v.Type == JTokenType.Null ? null : v.Type == JTokenType.String ? (string)v! : throw new InvalidOperationException()).ToList();
        var free = RuleProgramJson.Array(json, "free").Select(v => checked((int)(long)v)).ToList();
        _ = Fields(keys, free);
        var entries = state.Entities[owner].Fields["buffs"].AsReferences().ToDictionary(id => state.Entities[id].Fields["BuffId"].AsText(), id => id, StringComparer.Ordinal);
        if (!keys.Where(k => k != null).SequenceEqual(state.Entities[owner].Fields["buffs"].AsReferences().Select(id => state.Entities[id].Fields["BuffId"].AsText()))) throw new InvalidOperationException("BUFF slots and enumeration differ.");
        var index = keys.FindIndex(k => k == key);
        if (buff == 0)
        { if (index < 0) return; keys[index] = null; free.Insert(0, index); entries.Remove(key); }
        else
        {
            if (index >= 0) throw new ArgumentException("Duplicate BUFF dictionary key.");
            if (free.Count == 0) keys.Add(key); else { keys[free[0]] = key; free.RemoveAt(0); }
            entries.Add(key, buff);
        }
        var fields = Fields(keys, free);
        state.Entities[entity.Id] = new StateEntity(entity.Id, entity.Kind, entity.Definition, entity.OwnerId, entity.Lifetime, fields);
        state.Entities[owner] = state.Entities[owner].WithField("buffs", StateValue.References(keys.Where(k => k != null).Select(k => entries[k!])));
    }
}
