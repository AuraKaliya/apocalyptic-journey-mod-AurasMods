using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore;

/// <summary>Branch-owned index. Immutable entity values are shared; validation tracks replacements and removals.</summary>
public sealed class StateEntityMap : IDictionary<long, StateEntity>, IReadOnlyDictionary<long, StateEntity>
{
    private readonly Dictionary<long, StateEntity> rows;
    private readonly HashSet<long> changed;
    private readonly int[] kinds;
    private bool removed;
    internal StateEntityMap(IEnumerable<StateEntity> validated)
    {
        rows = validated.ToDictionary(e => e.Id); changed = new HashSet<long>(); kinds = new int[Enum.GetValues(typeof(EntityKind)).Length];
        foreach (var row in rows.Values) kinds[(int)row.Kind]++;
    }
    private StateEntityMap(StateEntityMap source)
    { rows = new Dictionary<long, StateEntity>(source.rows); changed = new HashSet<long>(source.changed); kinds = (int[])source.kinds.Clone(); removed = source.removed; }
    internal StateEntityMap Fork() => new(this);
    internal void Validate()
    {
        if (Count > BattleSnapshot.MaximumEntities) throw new ArgumentException("Entity inventory is invalid.");
        for (var i = 0; i <= (int)EntityKind.ControlBudget; i++) if (kinds[i] != 1) throw new ArgumentException("A unique global entity is required: " + (EntityKind)i);
        // A deletion can invalidate an unchanged entity. Replacements need only
        // inspect their immutable reference vectors; all other edges were validated.
        var candidates = removed ? rows.Values : changed.Where(rows.ContainsKey).Select(id => rows[id]);
        foreach (var entity in candidates) foreach (var target in entity.References)
            if (target != 0 && !rows.ContainsKey(target)) throw new ArgumentException("Dangling entity reference: " + target);
    }
    internal void Validated() { changed.Clear(); removed = false; }
    public StateEntity this[long key]
    {
        get => rows[key];
        set
        {
            if (value == null || value.Id != key) throw new ArgumentException("Entity index and identity differ.");
            if (rows.TryGetValue(key, out var old)) kinds[(int)old.Kind]--;
            rows[key] = value; kinds[(int)value.Kind]++; changed.Add(key);
        }
    }
    public int Count => rows.Count;
    public ICollection<long> Keys => rows.Keys;
    public ICollection<StateEntity> Values => rows.Values;
    IEnumerable<long> IReadOnlyDictionary<long, StateEntity>.Keys => Keys;
    IEnumerable<StateEntity> IReadOnlyDictionary<long, StateEntity>.Values => Values;
    public bool IsReadOnly => false;
    public void Add(long key, StateEntity value) { if (rows.ContainsKey(key)) throw new ArgumentException("Duplicate entity identity."); this[key] = value; }
    public bool Remove(long key) { if (!rows.TryGetValue(key, out var old)) return false; rows.Remove(key); kinds[(int)old.Kind]--; changed.Add(key); removed = true; return true; }
    public void Clear() { rows.Clear(); changed.Clear(); Array.Clear(kinds, 0, kinds.Length); removed = true; }
    public bool ContainsKey(long key) => rows.ContainsKey(key);
    public bool TryGetValue(long key, out StateEntity value) => rows.TryGetValue(key, out value!);
    public void Add(KeyValuePair<long, StateEntity> item) => Add(item.Key, item.Value);
    public bool Contains(KeyValuePair<long, StateEntity> item) => ((ICollection<KeyValuePair<long, StateEntity>>)rows).Contains(item);
    public bool Remove(KeyValuePair<long, StateEntity> item) => Contains(item) && Remove(item.Key);
    public void CopyTo(KeyValuePair<long, StateEntity>[] array, int index) => ((ICollection<KeyValuePair<long, StateEntity>>)rows).CopyTo(array, index);
    public IEnumerator<KeyValuePair<long, StateEntity>> GetEnumerator() => rows.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
