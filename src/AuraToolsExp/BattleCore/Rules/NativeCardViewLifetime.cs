using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Delayed view callbacks retain the original view even when the same card config is drawn again.</summary>
public static class NativeCardViewLifetime
{
    public const string Definition = "aura:card-view-context/v1";
    public static long Capture(SnapshotBuilder state, long card, long destroyToken)
    {
        var row = state.Entities[card]; if (!row.Fields.TryGetValue("hand/viewIdentity", out var view)) throw new InvalidOperationException("The card has no captured view lifetime.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, card, StateLifetime.Continuation,
            new Dictionary<string, StateValue> { ["card"] = StateValue.Reference(card), ["view"] = view,
                ["viewReference"] = row.Fields.TryGetValue("hand/view", out var reference) ? reference : StateValue.Reference(0), ["flow/destroyToken"] = StateValue.Reference(destroyToken) });
        return id;
    }
    public static void KillPresentation(SnapshotBuilder state, long card)
    {
        NativePresentationTimeline.KillOwner(state, card);
        foreach (var context in state.Entities.Values.Where(e => e.Definition == Definition && e.Fields["card"].AsReference() == card).Select(e => e.Id).ToArray())
            NativePresentationTimeline.KillOwner(state, context);
    }
}
