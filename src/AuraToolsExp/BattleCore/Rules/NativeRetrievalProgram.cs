using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>
/// careercard_1/UseScript through its selection callback and creation request.
/// Completion of this program may leave PendingCreation work: the environment
/// must drain InitScript/CreateInt/DrawScript/EndCreateCardItem before deciding again.
/// </summary>
public static class NativeRetrievalProgram
{
    public const string Cooldown = "skillTime/careercard_1";
    public static RuleProgram Program { get; } = new("native:careercard_1/UseScript",
        new[] { "adventure", "battle", "player", "executor", "canShow" }, new[]
        {
            new RuleInstruction(RuleCode.Invoke, key:"native.executor.select-self", arguments:new[] { "executor" }),
            new RuleInstruction(RuleCode.Constant, "zero", value:StateValue.Int32(0)),
            new RuleInstruction(RuleCode.Constant, "one", value:StateValue.Int32(1)),
            new RuleInstruction(RuleCode.Invoke, "draw", key:"native.cards.single-retrieval-choices", arguments:new[] { "player" }),
            new RuleInstruction(RuleCode.CountReferences, "count", "draw"),
            new RuleInstruction(RuleCode.Equal, "empty", "count", "zero"),
            new RuleInstruction(RuleCode.Branch, input:"empty", target:24),
            new RuleInstruction(RuleCode.ReadFieldOr, "cooldown", "adventure", key:Cooldown, value:StateValue.Int32(0)),
            new RuleInstruction(RuleCode.WriteField, input:"adventure", other:"cooldown", key:Cooldown),
            new RuleInstruction(RuleCode.Invoke, "full", key:"native.cards.hand-full", arguments:new[] { "battle", "player" }),
            new RuleInstruction(RuleCode.Branch, input:"full", target:24),
            new RuleInstruction(RuleCode.AddInt32, "paid", "cooldown", "one"),
            new RuleInstruction(RuleCode.WriteField, input:"adventure", other:"paid", key:Cooldown),
            new RuleInstruction(RuleCode.RecordCommitted, input:"one", key:"skillCooldownIncrement"),
            new RuleInstruction(RuleCode.Branch, input:"canShow", target:16),
            new RuleInstruction(RuleCode.Jump, target:24),
            new RuleInstruction(RuleCode.Choice, input:"draw", minimum:1, maximum:1, ordered:false, canCancel:true),
            new RuleInstruction(RuleCode.SelectionValues, "selected"),
            new RuleInstruction(RuleCode.CountReferences, "selectedCount", "selected"),
            new RuleInstruction(RuleCode.Equal, "cancelled", "selectedCount", "zero"),
            new RuleInstruction(RuleCode.Branch, input:"cancelled", target:23),
            new RuleInstruction(RuleCode.Invoke, key:"native.cards.get-from-deck", arguments:new[] { "battle", "player", "selected" }),
            new RuleInstruction(RuleCode.Return),
            new RuleInstruction(RuleCode.WriteField, input:"adventure", other:"zero", key:Cooldown),
            new RuleInstruction(RuleCode.Return)
        });

    public static IReadOnlyDictionary<string, RulePrimitive> Primitives { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, RulePrimitive>(new Dictionary<string, RulePrimitive>(StringComparer.Ordinal)
        {
            // Single selection closes immediately; equal physical references have
            // the same callback outcome. The underlying pile occurrences stay intact.
            ["native.cards.single-retrieval-choices"] = (state, args) =>
            { Arity(args, 1); return StateValue.References(Zone(state, args[0].AsReference(), CardZoneKind.Draw).Cards.Distinct()); },
            ["native.executor.select-self"] = (state, args) =>
            {
                Arity(args, 1); var executor = state.Entities[args[0].AsReference()];
                NativeStatusLists.Clear(state,NativeStatusLists.ObjectList(state,executor.Id));
                NativeStatusLists.ReplaceContents(state, NativeStatusLists.ObjectList(state, executor.Id), new[] { executor.Fields["Self"].AsReference() });
                return null;
            },
            ["native.cards.hand-full"] = (state, args) => { Arity(args, 2); return StateValue.Boolean(Full(state, args[0].AsReference(), args[1].AsReference())); },
            ["native.cards.get-from-deck"] = (state, args) =>
            {
                Arity(args, 3); var selected = args[2].AsReferences();
                if (selected.Count != 1) throw new ArgumentException("Retrieval callback requires one physical selection.");
                var player = args[1].AsReference(); var card = selected[0];
                foreach (var kind in new[] { CardZoneKind.Draw, CardZoneKind.Discard })
                {
                    var zone = Zone(state, player, kind); var cards = zone.Cards.ToList(); cards.Remove(card);
                    Replace(state, zone, cards);
                }
                RequestCreation(state, args[0].AsReference(), player, card);
                return null;
            }
        });

    /// <summary>Native CreateCardItem(DataConfig), before its asynchronous FIFO drain.</summary>
    public static void RequestCreation(SnapshotBuilder state, long battle, long player, long card)
    {
        if (card == 0) return;
        if (!state.Entities.ContainsKey(card)) throw new ArgumentException("Unknown physical card.");
        var hand = Zone(state, player, CardZoneKind.Hand); var queue = Zone(state, player, CardZoneKind.PendingCreation);
        if (hand.Cards.Contains(card) || queue.Cards.Contains(card)) return;
        var destination = Full(state, battle, player) ? Zone(state, player, CardZoneKind.Draw) : queue;
        Replace(state, destination, destination.Cards.Concat(new[] { card }));
    }
    private static bool Full(SnapshotBuilder state, long battle, long player) =>
        unchecked(Zone(state, player, CardZoneKind.Hand).Cards.Count + Zone(state, player, CardZoneKind.PendingCreation).Cards.Count) >= state.Entities[battle].Fields["handCapacity"].AsInt32();
    private static CardZone Zone(SnapshotBuilder state, long player, CardZoneKind kind) => state.Zones.Single(x => x.OwnerId == player && x.Kind == kind);
    private static void Replace(SnapshotBuilder state, CardZone zone, IEnumerable<long> cards) => state.Zones[state.Zones.IndexOf(zone)] = new CardZone(zone.OwnerId, zone.Kind, cards);
    private static void Arity(IReadOnlyList<StateValue> values, int count) { if (values.Count != count) throw new ArgumentException("Invalid retrieval primitive arguments."); }
}
