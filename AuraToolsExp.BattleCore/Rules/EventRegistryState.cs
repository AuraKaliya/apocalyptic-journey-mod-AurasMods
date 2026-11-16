using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class EventBodyState
{
    public EventBodyState(RuleEventBody definition, bool disposed)
    { Definition = definition ?? throw new ArgumentNullException(nameof(definition)); Disposed = disposed; }
    public RuleEventBody Definition { get; }
    public bool Disposed { get; }
}
public sealed class EventOwnerState
{
    public EventOwnerState(long owner, bool executing, IEnumerable<EventBodyState> bodies)
    {
        if (owner <= 0) throw new ArgumentOutOfRangeException(nameof(owner));
        Owner = owner; Executing = executing; Bodies = Require.Freeze(bodies);
        if (Bodies.Any(x => x == null)) throw new ArgumentException("Null event body.");
    }
    public long Owner { get; }
    public bool Executing { get; }
    public IReadOnlyList<EventBodyState> Bodies { get; }
}
public sealed class EventGroupState
{
    public EventGroupState(string name, IEnumerable<EventOwnerState?> slots, IEnumerable<int> freeSlotsTopFirst)
    {
        Name = Require.Text(name, nameof(name)); Slots = Require.Freeze(slots); FreeSlotsTopFirst = Require.Freeze(freeSlotsTopFirst);
        if (Slots.Count > 65536 || Slots.Where(x => x != null).Select(x => x!.Owner).Distinct().Count() != Slots.Count(x => x != null)) throw new ArgumentException("Invalid event owner slots.");
        var expected = Enumerable.Range(0, Slots.Count).Where(i => Slots[i] == null).OrderBy(x => x);
        if (!FreeSlotsTopFirst.OrderBy(x => x).SequenceEqual(expected)) throw new ArgumentException("Event free-list must contain every vacant slot exactly once.");
    }
    public string Name { get; }
    public IReadOnlyList<EventOwnerState?> Slots { get; }
    public IReadOnlyList<int> FreeSlotsTopFirst { get; }
}
public sealed class EventRegistryState
{
    public EventRegistryState(IEnumerable<EventGroupState> groups, IEnumerable<KeyValuePair<long, string>> scriptEffects, IEnumerable<long> destroyedOwners)
    {
        Groups = Require.Freeze(groups.OrderBy(x => x.Name, StringComparer.Ordinal));
        ScriptEffects = Require.Freeze(scriptEffects.OrderBy(x => x.Key)); DestroyedOwners = Require.Freeze(destroyedOwners.OrderBy(x => x));
        if (Groups.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != Groups.Count ||
            ScriptEffects.Select(x => x.Key).Distinct().Count() != ScriptEffects.Count || ScriptEffects.Any(x => x.Key <= 0 || string.IsNullOrWhiteSpace(x.Value)) ||
            DestroyedOwners.Any(x => x <= 0) || DestroyedOwners.Distinct().Count() != DestroyedOwners.Count)
            throw new ArgumentException("Invalid event registry identity.");
    }
    public IReadOnlyList<EventGroupState> Groups { get; }
    public IReadOnlyList<KeyValuePair<long, string>> ScriptEffects { get; }
    public IReadOnlyList<long> DestroyedOwners { get; }
}
