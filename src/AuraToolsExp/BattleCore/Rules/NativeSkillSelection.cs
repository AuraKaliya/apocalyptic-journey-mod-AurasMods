using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>DeckUI view identity and the callback's ordered DataConfig list are separate native stores.</summary>
public static class NativeSkillSelection
{
    public const string Definition = "aura:skill-selection/v2";
    public const string SlotDefinition = "aura:deck-choice-view/v1";
    public static long CreateSlot(SnapshotBuilder state, long context, long card, int ordinal, bool selected = false)
    {
        var id = CilHeap.Next(state); state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, SlotDefinition, context, StateLifetime.Continuation,
            new Dictionary<string, StateValue> { ["card"] = StateValue.Reference(card), ["ordinal"] = StateValue.Int32(ordinal), ["selected"] = StateValue.Boolean(selected) }); return id;
    }
    public static void CreateViews(SnapshotBuilder state, long context)
    {
        var row = state.Entities[context]; if (row.Fields.ContainsKey("slots")) return;
        var slots = row.Fields["candidates"].AsReferences().Select((card, index) => CreateSlot(state, context, card, index)).ToArray();
        state.Entities[context] = state.Entities[context].WithField("slots", StateValue.References(slots));
    }
    public static IReadOnlyList<long> SelectedViews(SnapshotBuilder state, long context) => state.Entities[context].Fields["viewOrder"].AsReferences();
    public static bool Toggle(SnapshotBuilder state, long task, long prompt, long slot)
    {
        var choice = NativeCoroutineState.Choices(state).SingleOrDefault(c => c.Task == task && c.Prompt.Id == prompt) ?? throw new InvalidOperationException("The choice receipt is stale.");
        var context = state.Entities[task].OwnerId; var row = state.Entities[context];
        if (row.Definition != Definition || !row.Fields["slots"].AsReferences().Contains(slot)) throw new ArgumentException("The view is not owned by this selection.");
        var view = state.Entities[slot]; var cards = row.Fields["selected"].AsReferences().ToList(); var views = SelectedViews(state, context).ToList();
        var selected = view.Fields["selected"].AsBoolean(); var card = view.Fields["card"].AsReference();
        if (selected) { cards.Remove(card); views.Remove(slot); }
        else { cards.Add(card); views.Add(slot); }
        if (cards.Count != views.Count || cards.Count > choice.Prompt.Maximum) throw new InvalidOperationException("The native selection is already closing.");
        state.Entities[slot] = view.WithField("selected", StateValue.Boolean(!selected));
        state.Entities[context] = row.WithField("selected", StateValue.References(cards)).WithField("viewOrder", StateValue.References(views));
        NativeCoroutineState.UpdateChoice(state, task, choice.Prompt.Id, new SelectionPrompt(choice.Prompt.Id, choice.Prompt.Candidates, choice.Prompt.Minimum, choice.Prompt.Maximum, true, true, views));
        return cards.Count == choice.Prompt.Maximum;
    }
    public static void Commit(SnapshotBuilder state, long context, IReadOnlyList<long> slots)
    {
        var row = state.Entities[context]; var before = SelectedViews(state, context); var cards = row.Fields["selected"].AsReferences().ToList();
        if (!slots.Take(before.Count).SequenceEqual(before)) throw new InvalidOperationException("Change an existing prefix through native view toggles; it cannot be replaced at commit.");
        foreach (var slot in slots.Skip(before.Count))
        {
            if (!row.Fields["slots"].AsReferences().Contains(slot) || state.Entities[slot].Fields["selected"].AsBoolean()) throw new ArgumentException("Invalid native view selection.");
            cards.Add(state.Entities[slot].Fields["card"].AsReference()); state.Entities[slot] = state.Entities[slot].WithField("selected", StateValue.Boolean(true));
        }
        state.Entities[context] = row.WithField("selected", StateValue.References(cards)).WithField("viewOrder", StateValue.References(slots));
    }
}
