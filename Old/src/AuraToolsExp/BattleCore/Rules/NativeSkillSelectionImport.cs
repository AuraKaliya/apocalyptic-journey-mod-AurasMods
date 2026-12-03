using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Transfers a known, already-open native DeckUI callback without repeating its earlier payment or outer skill body.</summary>
public static class NativeSkillSelectionImport
{
    public const string CapturedProgram = "native:deck-selection/v2";
    internal static long Prepare(SnapshotBuilder state, ContinuationFrame frame, long token)
    {
        if (frame.Program != CapturedProgram || frame.Prompt == null || token == 0) throw new NotSupportedException("The captured window has no supported selection continuation.");
        if (state.Entities[token].Fields["requested"].AsBoolean()) throw new NotSupportedException("The captured native selection is already cancelling.");
        var values = frame.Locals; var mode = values["mode"].AsText();
        if (mode != "retrieve" && mode != "convert" && mode != "generate"&&mode!="external") throw new NotSupportedException("Unknown native selection callback.");
        var listener = state.Entities[values["listener"].AsReference()]; var callback = values["callback"].AsReference();
        if (listener.Fields["event"].AsText() != "SelectCardEnd" || listener.Fields["callback"].AsReference() != callback || listener.Fields["isDisposed"].AsBoolean() || listener.Fields["IsExecuting"].AsBoolean()) throw new NotSupportedException("The native listener is no longer suspended at its captured window.");
        if (state.Entities[callback].Fields["assembly"].AsText() != "Witch" || !state.Entities[callback].Fields["method"].AsText().Contains("SelectDeckCards")) throw new NotSupportedException("Unbound native window callback.");
        var context = CilHeap.Next(state); var slots = frame.Prompt.Candidates; var selectedCards = values["selectedCards"].AsReferences();
        if (frame.Prompt.Maximum < 1 || frame.Prompt.Maximum > slots.Count || selectedCards.Count >= frame.Prompt.Maximum) throw new NotSupportedException("The captured selection is no longer an open native window.");
        foreach (var slot in slots)
        {
            var row = state.Entities[slot]; if (row.Definition != NativeSkillSelection.SlotDefinition || row.Fields["selected"].AsBoolean() != frame.Prompt.Selected.Contains(slot)) throw new NotSupportedException("Unbound or inconsistent native selection view.");
            state.Entities[slot] = new StateEntity(row.Id, row.Kind, row.Definition, context, row.Lifetime, row.Fields);
        }
        var visualCards = frame.Prompt.Selected.Select(slot => state.Entities[slot].Fields["card"].AsReference()).OrderBy(id => id).ToArray();
        if (!visualCards.SequenceEqual(selectedCards.OrderBy(id => id))) throw new NotSupportedException("Native result occurrences and selected views disagree.");
        state.Entities[context] = new StateEntity(context, EntityKind.PendingEffect, NativeSkillSelection.Definition, frame.OwnerId, StateLifetime.Continuation,
            new Dictionary<string, StateValue> { ["config"] = values["config"], ["self"] = values["self"], ["mode"] = StateValue.Text(mode),
                ["candidates"] = StateValue.References(slots.Select(slot => state.Entities[slot].Fields["card"].AsReference())), ["slots"] = StateValue.References(slots),
                ["selected"] = StateValue.References(selectedCards), ["viewOrder"] = StateValue.References(frame.Prompt.Selected), ["maximum"] = StateValue.Int32(frame.Prompt.Maximum),
                ["eventOwner"] = listener.Fields["ownerIdentity"], ["acquired"] = StateValue.Boolean(true), ["opened"] = StateValue.Boolean(true), ["callbackDelivered"] = StateValue.Boolean(false),
                ["flow/destroyToken"] = StateValue.Reference(token), ["originKnown"] = values["originKnown"], ["imported"] = StateValue.Boolean(true), ["task"] = StateValue.Reference(0) });
        if(mode=="external")state.Entities[context]=state.Entities[context].WithField("externalCallback",values["externalCallback"]);
        var program = NativeSkillPrograms.Framework.Single(p => p.Id == NativeSkillPrograms.Prefix + "select-callback");
        state.Entities[callback] = new StateEntity(callback, EntityKind.StateBlock, "cil:delegate/v1", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["program"] = StateValue.Symbol(program.Id), ["fingerprint"] = StateValue.Text(program.Fingerprint), ["target"] = StateValue.Reference(context), ["arity"] = StateValue.Int32(0) });
        var interaction = state.Entities.Values.Single(e => e.Kind == EntityKind.Interaction);
        state.Entities[interaction.Id] = interaction.WithField("selection/skillContext", StateValue.Reference(context));
        return context;
    }
    internal static int CancellationTarget(IReadOnlyDictionary<int, JObject> graph, int completion)
    {
        if (completion <= 0 || !graph.ContainsKey(completion)) throw new NotSupportedException("The native selection completion source was not captured.");
        var pending = new Queue<int>(); var seen = new HashSet<int>(); var targets = new HashSet<int>(); pending.Enqueue(completion);
        while (pending.Count > 0)
        {
            var id = pending.Dequeue(); if (id == 0 || !seen.Add(id)) continue; var node = graph[id];
            if ((string?)node["Type"] == "Cysharp.Threading.Tasks.UniTaskExtensions+AttachExternalCancellationSource") { targets.Add(id); continue; }
            foreach (var property in ((JObject)node["References"]!).Properties())
                if ((int)property.Value > 0 && property.Name.IndexOf("cancellation", StringComparison.OrdinalIgnoreCase) < 0 && !property.Name.Contains("nextNode")) pending.Enqueue((int)property.Value);
            foreach (var callback in (JArray)node["Callbacks"]!) if ((int)callback["Target"]! > 0) pending.Enqueue((int)callback["Target"]!);
        }
        if (targets.Count != 1) throw new NotSupportedException("The native selection cancellation successor is missing or ambiguous.");
        return targets.Single();
    }
}
