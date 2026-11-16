using System.Globalization;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

internal static class FourthRepairTests
{
    internal static int Run(BattleSnapshot source)
    {
        var count = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); count++; }
        var state = source.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        state.Entities[5] = state.Entities[5].WithField("unit/isEnemy", StateValue.Boolean(true)).WithField("unit/isPartner", StateValue.Boolean(false))
            .WithField("unit/isOtherObj", StateValue.Boolean(true)).WithField("unit/destroyed", StateValue.Boolean(false)).WithField("intent/Attack", StateValue.Int32(7));
        var actors = NativeActorPrimitives.Bindings.ToDictionary(p => p.Key, p => p.Value);
        var enemy = actors["native.actor.enemy"](state, new[] { StateValue.Reference(0), StateValue.Reference(5) })!;
        Check(enemy.AsReference() == 5 && actors["native.actor.partner"](state, new[] { StateValue.Reference(0), enemy })!.AsReference() == 0, "Actor casts preserve physical identity and exact native type");
        foreach (var value in new[] { -3, 0, int.MaxValue })
        {
            actors["native.actor.set-Attack"](state, new[] { enemy, StateValue.Int32(value) });
            state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
            Check(actors["native.actor.get-Attack"](state, new[] { enemy })!.AsInt32() == value, "Actor properties preserve native backing values without clamping or notifications");
        }
        state.Entities[5] = state.Entities[5].WithField("unit/destroyed", StateValue.Boolean(true));
        Check(NativeActorPrimitives.IsNull(state, 5) && actors["native.actor.enemy"](state, new[] { StateValue.Reference(0), enemy })!.AsReference() == 5,
            "Unity destroyed-null equality differs from a managed actor cast");
        var nullRejected = false; try { actors["native.actor.enemy"](state, new[] { enemy, StateValue.Reference(0) }); } catch (NullReferenceException) { nullRejected = true; }
        Check(nullRejected, "A null status cannot silently cast to a null actor");

        JObject Row(string id, int ordinal, string rarity, string? pack, bool locked = false) => new() { ["id"] = id, ["type"] = "Card", ["ordinal"] = ordinal,
            ["locked"] = locked, ["fields"] = new JObject { ["Id"] = id, ["Rarity"] = rarity, ["PackBelong"] = pack } };
        var rows = new[] { Row("rare", 4, "3", "cardpack_1"), Row("locked", 2, "2", "cardpack_1", true), Row("online", 3, "2", "cardpack_13"), Row("default", 1, "1", null), Row("foreign", 5, "2", "disabled") };
        string[] Query(bool rarity, string min, string max, bool online = false, params string[] unlocks) =>
            NativeCatalogueQueries.Cards(rows, new[] { "CARDPACK_1", "cardpack_13" }, unlocks, online, CultureInfo.InvariantCulture, rarity, min, max).Select(r => (string)r["id"]!).ToArray();
        Check(Query(true, "1", "3").SequenceEqual(new[] { "default", "rare" }), "Rarity filtering respects bounds, locks, default packs and native row order");
        Check(Query(true, "2", "2", true, "locked").SequenceEqual(new[] { "locked", "online" }), "Unlocked and online card packs are separate predicates");
        Check(Query(false, "", "").SequenceEqual(new[] { "default", "locked", "rare" }), "GetcardsOutLock deliberately keeps locked rows");
        Check(Query(true, "3", "1").Length == 0, "Reversed rarity ranges stay empty");

        var collection = NativeCollections.Bindings.ToDictionary(p => p.Key, p => p.Value);
        var list = StateValue.Reference(NativeCollections.Create(state, new long[] { 5, 5, 0 }));
        var toArray = NativeEnumerablePrograms.All.Single(p => p.Id == NativeEnumerablePrograms.Prefix + "to-array");
        var nullArray = RuleMachine.Start(state.Build(), NativeEnumerablePrograms.All, toArray.Id, 5, new[] { StateValue.Reference(0) }, "null-array", collection);
        var nullResult = nullArray.Advance(100);
        Check(nullResult.Kind == RuleAdvanceKind.Faulted && nullResult.FaultType == typeof(ArgumentNullException).FullName, "LINQ ToArray rejects a null source with the native argument failure");
        var machine = RuleMachine.Start(state.Build(), NativeEnumerablePrograms.All, toArray.Id, 5, new[] { list }, "to-array", collection);
        for (var i = 0; i < 300; i++)
        {
            var step = machine.Advance(1); if (step.Kind == RuleAdvanceKind.Completed) break;
            Check(step.Kind == RuleAdvanceKind.BudgetIncomplete, step.Detail);
            machine = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), NativeEnumerablePrograms.All, collection);
        }
        var array = machine.ReturnValue!; state = machine.Snapshot().Fork();
        Check(state.Entities[array.AsReference()].Definition == NativeCollections.Array && NativeCollections.Items(state, array.AsReference()).SequenceEqual(new long[] { 5, 5, 0 }), "ToArray preserves duplicates, nulls and element aliases across suspended enumeration");
        collection["native.collection.clear"](state, new[] { list });
        Check(NativeCollections.Items(state, array.AsReference()).Count == 3, "ToArray owns a separate sequence");
        var text = collection["native.collection.new-string"](state, Array.Empty<StateValue>())!;
        collection["native.collection.add-string"](state, new[] { text, StateValue.Text("word") });
        var textArray = collection["native.collection.to-array"](state, new[] { text })!;
        Check(collection["native.collection.array-at"](state, new[] { textArray, StateValue.Int32(0) })!.AsText() == "word", "Reference-array reads unbox stored strings while retaining entity references");
        return count;
    }
}
