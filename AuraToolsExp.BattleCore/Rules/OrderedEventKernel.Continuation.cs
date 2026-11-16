using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public enum EventDispatchProgress { Completed, BudgetIncomplete, AwaitingCallback }

public sealed partial class OrderedEventKernel
{
    private enum DispatchStage { Owner, Body, Waiting, After, Effect, Next }
    private sealed class DispatchFrame
    {
        internal string Name = "";
        internal long[] Owners = Array.Empty<long>();
        internal int OwnerIndex, BodyIndex;
        internal bool Targeted;
        internal OwnerEntry? Entry;
        internal RuleEventPayload? Payload;
        internal RuleEventBody? Pending;
        internal string? Fault;
        internal DispatchStage Stage;
    }
    private readonly List<DispatchFrame> dispatch = new();
    public int DispatchDepth => dispatch.Count;
    public IReadOnlyList<long> ReferencedEntities => groups.Values.SelectMany(g => g.Slots).Concat(dispatch.Select(f => f.Entry)).Where(e => e != null).Cast<OwnerEntry>().Distinct()
        .SelectMany(e => e.Bodies.SelectMany(b => b.Definition.Locals.Values)).Concat(dispatch.Where(f => f.Payload != null).SelectMany(f => f.Payload!.Fields.Values))
        .Concat(dispatch.Where(f => f.Pending != null).SelectMany(f => f.Pending!.Locals.Values))
        .SelectMany(v => v.Kind == StateValueKind.EntityReference ? new[] { v.AsReference() } : v.Kind == StateValueKind.ReferenceList ? v.AsReferences() : Array.Empty<long>())
        .Concat(dispatch.Where(f => f.Payload != null).Select(f => f.Payload!.Identity)).Where(id => id != 0).Distinct().ToArray();
    public RuleEventInvocation? PendingInvocation => dispatch.Count == 0 || dispatch[dispatch.Count - 1].Stage != DispatchStage.Waiting ? null :
        new RuleEventInvocation(dispatch[dispatch.Count - 1].Name, dispatch[dispatch.Count - 1].Owners[dispatch[dispatch.Count - 1].OwnerIndex],
            dispatch[dispatch.Count - 1].Pending!, dispatch[dispatch.Count - 1].Payload);
    internal RuleEventInvocation? WaitingAt(int depth)
    {
        if (depth <= 0 || depth > dispatch.Count) return null;
        var frame = dispatch[depth - 1];
        return frame.Stage == DispatchStage.Waiting ? new RuleEventInvocation(frame.Name, frame.Owners[frame.OwnerIndex], frame.Pending!, frame.Payload) : null;
    }

    /// <summary>Pushes a native owner snapshot. An existing waiting callback can emit a nested event.</summary>
    public void Begin(string name, RuleEventPayload? payload = null, long targetOwner = 0)
    {
        Require.Text(name, nameof(name));
        if (targetOwner < 0) throw new ArgumentOutOfRangeException(nameof(targetOwner));
        if (dispatch.Count >= maximumDepth) throw new RuleBudgetExceededException();
        if (dispatch.Count != 0 && dispatch[dispatch.Count - 1].Stage != DispatchStage.Waiting && dispatch[dispatch.Count - 1].Stage != DispatchStage.Next)
            throw new InvalidOperationException("Nested events require a callback or post-effect continuation.");
        if (dispatch.Count == 0) faults.Clear();
        dispatch.Add(new DispatchFrame { Name = name, Payload = payload, Targeted = targetOwner != 0,
            Owners = targetOwner == 0 ? OwnerOrder(name).ToArray() : new[] { targetOwner } });
    }
    public void CompleteInvocation(long body, string? nativeFault = null)
    {
        var pending = PendingInvocation ?? throw new InvalidOperationException("No event callback is waiting.");
        if (pending.Body.Id != body) throw new InvalidOperationException("Stale event callback completion.");
        var frame = dispatch[dispatch.Count - 1]; frame.Pending = null; frame.Fault = nativeFault; frame.Stage = DispatchStage.After;
    }
    public EventDispatchProgress AdvanceDispatch(int budget)
    {
        if (budget <= 0) throw new ArgumentOutOfRangeException(nameof(budget));
        for (var step = 0; step < budget && dispatch.Count != 0; step++)
        {
            var frame = dispatch[dispatch.Count - 1];
            if (frame.Stage == DispatchStage.Waiting) return EventDispatchProgress.AwaitingCallback;
            if (frame.OwnerIndex >= frame.Owners.Length) { dispatch.RemoveAt(dispatch.Count - 1); continue; }
            var owner = frame.Owners[frame.OwnerIndex];
            switch (frame.Stage)
            {
                case DispatchStage.Owner:
                    if (!frame.Targeted && destroyed.Contains(owner)) { Remove(frame.Name, owner); frame.OwnerIndex++; break; }
                    frame.Entry = groups.TryGetValue(frame.Name, out var group) ? group.Find(owner) : null;
                    if (frame.Entry == null || frame.Entry.Executing) { frame.Entry = null; frame.Stage = DispatchStage.Effect; break; }
                    frame.Entry.Executing = true; frame.BodyIndex = 0; frame.Stage = DispatchStage.Body; break;
                case DispatchStage.Body:
                    var entry = frame.Entry!;
                    if (frame.BodyIndex >= entry.Bodies.Count)
                    { entry.Bodies.RemoveAll(b => b.Disposed); entry.Executing = false; frame.Entry = null; frame.Stage = DispatchStage.Effect; break; }
                    var current = entry.Bodies[frame.BodyIndex];
                    if (current.Disposed) { frame.BodyIndex++; break; }
                    frame.Stage = DispatchStage.After;
                    if (current.Definition.ArgumentType == null || frame.Payload != null &&
                        (current.Definition.ArgumentType == "System.Object" || frame.Payload.AssignableTypes.Contains(current.Definition.ArgumentType)))
                    { frame.Pending = current.Definition; frame.Stage = DispatchStage.Waiting; return EventDispatchProgress.AwaitingCallback; }
                    break;
                case DispatchStage.After:
                    if (frame.Fault == null && frame.BodyIndex >= frame.Entry!.Bodies.Count)
                        frame.Fault = "Event body list changed beneath the current index.";
                    if (frame.Fault != null)
                    {
                        faults.Add(frame.Name + "/" + owner + ":" + frame.Fault); frame.Fault = null;
                        frame.Entry!.Executing = false; frame.Entry = null; frame.Stage = DispatchStage.Effect; break;
                    }
                    if (frame.Entry!.Bodies[frame.BodyIndex].Definition.Disposal == onTriggerDisposal) frame.Entry.Bodies[frame.BodyIndex].Disposed = true;
                    frame.BodyIndex++; frame.Stage = DispatchStage.Body; break;
                case DispatchStage.Effect:
                    if (!frame.Targeted && !frame.Name.Contains("OnTriggerEffect") && scriptEffects.TryGetValue(owner, out var effect))
                    {
                        // Test capacity before advancing the parent; a budget stop cannot lose the post-effect.
                        if (dispatch.Count >= maximumDepth) throw new RuleBudgetExceededException();
                        frame.Stage = DispatchStage.Next; Begin(effect);
                    }
                    else frame.Stage = DispatchStage.Next;
                    break;
                case DispatchStage.Next: frame.OwnerIndex++; frame.Stage = DispatchStage.Owner; break;
                default: throw new InvalidOperationException("Invalid event dispatch stage.");
            }
        }
        return dispatch.Count == 0 ? EventDispatchProgress.Completed : EventDispatchProgress.BudgetIncomplete;
    }
}
