using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class RuleBudgetExceededException : Exception
{ public RuleBudgetExceededException() : base("Rule dispatch did not complete within its declared budget.") { } }
public sealed class NativeRuleFaultException : Exception
{
    public NativeRuleFaultException(string message) : base(message) { }
    public NativeRuleFaultException(string message, string nativeExceptionType, long cancellation = 0) : base(message)
    { NativeExceptionType = Require.Text(nativeExceptionType, nameof(nativeExceptionType)); if (cancellation < 0) throw new ArgumentOutOfRangeException(nameof(cancellation)); Cancellation = cancellation; }
    public string? NativeExceptionType { get; }
    public long Cancellation { get; }
}

public sealed class RuleEventPayload
{
    public RuleEventPayload(string type, IEnumerable<string> assignableTypes, IEnumerable<KeyValuePair<string, StateValue>> fields, long identity = 0)
    { if (identity < 0) throw new ArgumentOutOfRangeException(nameof(identity)); Identity = identity; Type = Require.Text(type, nameof(type)); AssignableTypes = Require.Freeze(assignableTypes.Append(type).Distinct(StringComparer.Ordinal)); Fields = Require.Fields(fields); }
    public long Identity { get; }
    public string Type { get; }
    public IReadOnlyList<string> AssignableTypes { get; }
    public IReadOnlyDictionary<string, StateValue> Fields { get; }
}

public sealed class RuleEventBody
{
    public RuleEventBody(long id, string program, int disposal, string? argumentType = null,
        IEnumerable<KeyValuePair<string, StateValue>>? locals = null)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        Id = id; Program = Require.Text(program, nameof(program)); Disposal = disposal; ArgumentType = argumentType;
        Locals = Require.Fields(locals ?? new Dictionary<string, StateValue>());
    }
    public long Id { get; }
    public string Program { get; }
    public int Disposal { get; }
    public string? ArgumentType { get; }
    public IReadOnlyDictionary<string, StateValue> Locals { get; }
}

public sealed class RuleEventInvocation
{
    internal RuleEventInvocation(string name, long owner, RuleEventBody body, RuleEventPayload? payload)
    { Event = name; Owner = owner; Body = body; Payload = payload; }
    public string Event { get; }
    public long Owner { get; }
    public RuleEventBody Body { get; }
    public RuleEventPayload? Payload { get; }
}

/// <summary>
/// Native EventCenter ordering primitive. The resolver executes already validated pure programs;
/// this component never invokes native delegates or treats unknown programs as no-ops.
/// </summary>
public sealed partial class OrderedEventKernel
{
    private sealed class Body
    {
        internal RuleEventBody Definition = null!;
        internal bool Disposed;
        internal Body Copy() => new() { Definition = Definition, Disposed = Disposed };
    }
    private sealed class OwnerEntry
    {
        internal long Owner, Identity;
        internal bool Executing;
        internal List<Body> Bodies = new();
        internal OwnerEntry Copy() => new() { Owner = Owner, Identity = Identity, Executing = Executing, Bodies = Bodies.Select(x => x.Copy()).ToList() };
    }
    private sealed class Group
    {
        internal List<OwnerEntry?> Slots = new();
        internal Stack<int> Free = new();
        internal Dictionary<long, int> Index = new();
        internal Group Copy() => new() { Slots = Slots.Select(x => x?.Copy()).ToList(), Free = new Stack<int>(Free.Reverse()), Index = new Dictionary<long, int>(Index) };
        internal OwnerEntry? Find(long owner) => Index.TryGetValue(owner, out var index) ? Slots[index] : null;
        internal void Remove(long owner)
        {
            if (!Index.TryGetValue(owner, out var index)) return;
            Index.Remove(owner); Slots[index] = null; Free.Push(index);
        }
    }
    private readonly Dictionary<string, Group> groups = new(StringComparer.Ordinal);
    private readonly HashSet<string> knownGroups = new(StringComparer.Ordinal);
    public IReadOnlyList<string> KnownGroups => knownGroups.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    internal IEnumerable<long> BodyIdentities => groups.Values.SelectMany(g => g.Slots).Concat(dispatch.Select(f => f.Entry))
        .Where(e => e != null).SelectMany(e => e!.Bodies).Select(b => b.Definition.Id);
    private readonly Dictionary<long, string> scriptEffects = new();
    private readonly HashSet<long> destroyed = new();
    private readonly Action<OrderedEventKernel, RuleEventInvocation> execute;
    private readonly int onTriggerDisposal;
    private int remaining;
    private long nextEntry = 1;
    private readonly int maximumDepth;
    private readonly List<string> faults = new();

    public OrderedEventKernel(Action<OrderedEventKernel, RuleEventInvocation> execute, int onTriggerDisposal, int maximumDepth = 64)
    {
        this.execute = execute ?? throw new ArgumentNullException(nameof(execute)); this.onTriggerDisposal = onTriggerDisposal;
        if (maximumDepth < 1 || maximumDepth > 256) throw new ArgumentOutOfRangeException(nameof(maximumDepth));
        this.maximumDepth = maximumDepth;
    }
    public IReadOnlyList<string> Faults => faults.AsReadOnly();
    public EventRegistryState CaptureState()
    {
        if (dispatch.Count != 0) throw new InvalidOperationException("An in-progress dispatch needs its continuation, not just a listener registry.");
        return new EventRegistryState(groups.Select(pair => new EventGroupState(pair.Key, pair.Value.Slots.Select(entry => entry == null ? null :
            new EventOwnerState(entry.Owner, entry.Executing, entry.Bodies.Select(body => new EventBodyState(body.Definition, body.Disposed)))), pair.Value.Free.ToArray())),
            scriptEffects, destroyed);
    }
    public static OrderedEventKernel Restore(EventRegistryState source, Action<OrderedEventKernel, RuleEventInvocation> execute, int onTriggerDisposal, int maximumDepth = 64)
    {
        if (source.Groups.SelectMany(x => x.Slots).Any(x => x?.Executing == true))
            throw new InvalidOperationException("A native event entry is still executing; its callback continuation must be adapted first.");
        var result = new OrderedEventKernel(execute, onTriggerDisposal, maximumDepth);
        foreach (var saved in source.Groups)
        {
            var group = new Group { Free = new Stack<int>(saved.FreeSlotsTopFirst.Reverse()) };
            foreach (var owner in saved.Slots)
            {
                if (owner == null) { group.Slots.Add(null); continue; }
                group.Index.Add(owner.Owner, group.Slots.Count);
                group.Slots.Add(new OwnerEntry { Owner = owner.Owner, Identity = result.nextEntry++, Bodies = owner.Bodies.Select(body => new Body { Definition = body.Definition, Disposed = body.Disposed }).ToList() });
            }
            result.groups.Add(saved.Name, group);
            result.knownGroups.Add(saved.Name);
        }
        foreach (var pair in source.ScriptEffects) result.scriptEffects.Add(pair.Key, pair.Value);
        foreach (var owner in source.DestroyedOwners) result.destroyed.Add(owner);
        return result;
    }
    public void ConfigureOwner(long owner, string? scriptEffectEvent = null, bool destroyedMonoBehaviour = false)
    {
        if (owner <= 0) throw new ArgumentOutOfRangeException(nameof(owner));
        if (scriptEffectEvent == null) scriptEffects.Remove(owner); else scriptEffects[owner] = Require.Text(scriptEffectEvent, nameof(scriptEffectEvent));
        if (destroyedMonoBehaviour) destroyed.Add(owner); else destroyed.Remove(owner);
    }
    public void Add(string eventName, long owner, RuleEventBody body)
    {
        Require.Text(eventName, nameof(eventName));
        if (owner <= 0 || body == null) throw new ArgumentException("Invalid listener.");
        if (!groups.TryGetValue(eventName, out var group)) groups.Add(eventName, group = new Group());
        knownGroups.Add(eventName);
        var entry = group.Find(owner);
        if (entry == null)
        {
            if (nextEntry == long.MaxValue) throw new RuleBudgetExceededException();
            entry = new OwnerEntry { Owner = owner, Identity = nextEntry++ };
            var slot = group.Free.Count > 0 ? group.Free.Pop() : group.Slots.Count;
            if (slot == group.Slots.Count) group.Slots.Add(entry); else group.Slots[slot] = entry;
            group.Index.Add(owner, slot);
        }
        entry.Bodies.Add(new Body { Definition = body });
    }
    public void Remove(string eventName, long owner) { if (groups.TryGetValue(eventName, out var group)) group.Remove(owner); }
    public void ClearOwner(long owner) { foreach (var group in groups.Values) group.Remove(owner); }
    public void ClearDisposal(params int[] values)
    {
        var removeEvents = new List<string>();
        foreach (var pair in groups)
        {
            foreach (var entry in pair.Value.Slots.Where(x => x != null).ToArray())
            {
                entry!.Bodies.RemoveAll(x => values.Contains(x.Definition.Disposal));
                if (entry.Bodies.Count == 0) pair.Value.Remove(entry.Owner);
            }
            if (pair.Value.Index.Count == 0) removeEvents.Add(pair.Key);
        }
        foreach (var name in removeEvents) groups.Remove(name);
    }
    public IReadOnlyList<long> OwnerOrder(string eventName) => groups.TryGetValue(eventName, out var group)
        ? group.Slots.Where(x => x != null).Select(x => x!.Owner).ToArray() : Array.Empty<long>();
    public IReadOnlyList<long> BodyOrder(string eventName, long owner) => groups.TryGetValue(eventName, out var group)
        ? group.Find(owner)?.Bodies.Where(x => !x.Disposed).Select(x => x.Definition.Id).ToArray() ?? Array.Empty<long>() : Array.Empty<long>();

    public void Dispatch(string eventName, RuleEventPayload? payload = null, int budget = 10000) => Drain(eventName, 0, payload, budget);
    public void DispatchTo(string eventName, long owner, RuleEventPayload? payload = null, int budget = 10000)
    { if (owner <= 0) throw new ArgumentOutOfRangeException(nameof(owner)); Drain(eventName, owner, payload, budget); }
    private void Drain(string name, long target, RuleEventPayload? payload, int budget)
    {
        var baseline = dispatch.Count;
        if (baseline == 0) { if (budget <= 0) throw new ArgumentOutOfRangeException(nameof(budget)); remaining = budget; faults.Clear(); }
        Begin(name, payload, target);
        while (dispatch.Count > baseline)
        {
            if (--remaining < 0) throw new RuleBudgetExceededException();
            var step = AdvanceDispatch(1);
            if (dispatch.Count <= baseline) break;
            if (step != EventDispatchProgress.AwaitingCallback) continue;
            var call = PendingInvocation!;
            try { execute(this, call); CompleteInvocation(call.Body.Id); }
            catch (NativeRuleFaultException error) { CompleteInvocation(call.Body.Id, error.Message); }
        }
    }
    public OrderedEventKernel Fork(Action<OrderedEventKernel, RuleEventInvocation>? resolver = null) =>
        RestoreContinuation(CaptureContinuation(), resolver ?? execute);
}
