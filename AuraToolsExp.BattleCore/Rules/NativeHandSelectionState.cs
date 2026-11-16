using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
internal static class NativeHandSelectionState
{
    internal static IReadOnlyList<long> Selected(SnapshotBuilder state)=>NativeCollections.Items(state,state.Entities.Values.Single(e=>e.Kind==EntityKind.Interaction).Fields["selection/viewList"].AsReference());
    private static void Write(SnapshotBuilder state,long task,IEnumerable<long> items,int changes)
    {
        var context=state.Entities[state.Entities[task].OwnerId];var interaction=state.Entities.Values.Single(e=>e.Kind==EntityKind.Interaction);var list=interaction.Fields["selection/viewList"].AsReference();var values=items.ToArray();
        state.Entities[list]=state.Entities[list].WithField("items",StateValue.References(values)).WithField("version",StateValue.Int32(unchecked(state.Entities[list].Fields["version"].AsInt32()+changes)));
        state.Entities[interaction.Id]=interaction.WithField("ui/SpecialCount",StateValue.Int32(context.Fields["maximum"].AsInt32()-values.Length));
    }
    internal static bool Toggle(SnapshotBuilder state,long task,long prompt,long view)
    {
        var choice=NativeCoroutineState.Choices(state).Single(c=>c.Task==task&&c.Prompt.Id==prompt);var selected=Selected(state).ToList();if(!choice.Prompt.Candidates.Contains(view)||!state.Entities[view].Fields["enabled"].AsBoolean())throw new InvalidOperationException("Hand candidate is no longer selectable.");
        if(!selected.Remove(view)){if(selected.Count>=choice.Prompt.Maximum)throw new InvalidOperationException("The native hand choice is already closing.");selected.Add(view);}Write(state,task,selected,1);
        NativeCoroutineState.UpdateChoice(state,task,prompt,new SelectionPrompt(prompt,choice.Prompt.Candidates,choice.Prompt.Minimum,choice.Prompt.Maximum,true,false,selected));return selected.Count==choice.Prompt.Maximum;
    }
    internal static void Confirm(SnapshotBuilder state,long task,SelectionPrompt prompt,IReadOnlyList<long> selected)
    {
        prompt.Resolve(prompt.Id,SelectionEndReason.Confirmed,selected);var before=Selected(state);if(!selected.Take(before.Count).SequenceEqual(before))throw new InvalidOperationException("Change the captured selection prefix through view toggles.");
        var player=state.Entities[state.Entities[task].OwnerId].OwnerId;var hand=state.Zones.Single(z=>z.OwnerId==player&&z.Kind==CardZoneKind.Hand).Cards;
        if(selected.Any(view=>!hand.Contains(state.Entities[view].Fields["config"].AsReference())||!state.Entities[view].Fields["enabled"].AsBoolean()))throw new InvalidOperationException("Selected hand views are not ready.");
        Write(state,task,selected,selected.Count-before.Count);var interaction=state.Entities.Values.Single(e=>e.Kind==EntityKind.Interaction);state.Entities[interaction.Id]=interaction.WithField("ui/selectConfirmed",StateValue.Boolean(true));
    }
}
