using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Newtonsoft.Json.Linq;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator PrimitiveCase()
    {
        stage = "native random arithmetic";
        var length = TempDataManager.seeds.Length;
        var pure = new PooledRandom(TempDataManager.seeds, new Dictionary<int, int> { [1] = length - 3, [2] = length / 3 },
            new Dictionary<string, int> { ["default"] = 1, ["check"] = 1, ["independent"] = 2 });
        Dice Cursor(Dice source, int position) => (Dice)typeof(Dice).GetMethod("WithCursor", All)!.Invoke(source, new object[] { position });
        Dice Type(Dice source, string type) => (Dice)typeof(Dice).GetMethod("WithType", All)!.Invoke(source, new object[] { type });
        var shared = Cursor(Dice.Default, length - 3);
        var ordinary = shared.WithRange(-3, 7); var check = Type(shared, "Check");
        var independent = Cursor(Dice.Default, length / 3).WithRange(2, 11);
        var lucky = FightManager.Instance.TempVarsMap["Lucky"];
        var sequence = new List<int>();
        for (var index = 0; index < 512; index++)
        {
            var expected = index % 3 == 0 ? pure.RollDefault("default", -3, 7) : index % 3 == 1 ? pure.RollCheck("check", lucky) : pure.RollDefault("independent", 2, 11);
            var actual = index % 3 == 0 ? ordinary.Roll() : index % 3 == 1 ? check.Roll() : independent.Roll();
            if (actual.Value != expected.Value || actual.Bonus != expected.Bonus) throw new InvalidOperationException("Native random sequence differs at " + index);
            sequence.Add(actual.Value);
        }
        Check(pure.Position("default") == NativeCursor(ordinary) && NativeCursor(ordinary) == NativeCursor(check) && pure.Position("independent") == NativeCursor(independent),
            "pooled random arithmetic aliases and wraparound match native");
        var parentPosition = pure.Position("default"); var nativePosition = NativeCursor(ordinary); var branch = pure.Fork();
        for (var i = 0; i < 10; i++) branch.RollDefault("default", 1, 100);
        Check(pure.Position("default") == parentPosition && NativeCursor(ordinary) == nativePosition && branch.Position("default") != parentPosition,
            "random search fork leaves parent and native state unchanged");
        details["nativeRandomSequence"] = sequence.ToArray();

        stage = "native discard refill";
        var manager = FightCardManager.Instance;
        var moved = manager.cardList.Take(3).ToArray();
        if (moved.Length != 3) throw new InvalidOperationException("Refill fixture has too few cards.");
        foreach (var card in moved) { manager.cardList.Remove(card); manager.usedCardList.Add(card); }
        var inherent = moved[1];
        if (!manager.CardTags.TryGetValue(inherent, out var tags)) manager.CardTags.Add(inherent, tags = new HashSet<string>());
        tags.Add("Inherent");
        var before = Capture("refill-before");
        Check(before.Snapshot.Entities.Any(x => x.Definition == "native:EventRegistryGroup" && x.Fields.ContainsKey("slotCount")) &&
            !before.Document.Gaps.Any(x => x.Code == "event-dictionary-layout-unmapped"), "native event owner slots and free lists are captured");
        Check(before.Snapshot.Entities.Any(x => x.Definition == "native:CommandRecord" && x.Fields["type"].AsText() == "StatusDataTransfer"),
            "native authoritative status data is captured separately");
        using var queueObservation = new NativeCommandCapture();
        FightManager.Instance.EnqueueEvent(new Fight.StatusCommand.CurHp().Create(0, FightPlayer.Instance.Status.InstanceId));
        yield return Until(() => queueObservation.Result != null || queueObservation.Error != null, "native server command arrival");
        if (queueObservation.Error != null) throw queueObservation.Error;
        var queued = queueObservation.Result!;
        System.IO.File.WriteAllText(System.IO.Path.Combine(Output, "queued-status-command.aurabattle.json"), Newtonsoft.Json.JsonConvert.SerializeObject(queued.Document, Newtonsoft.Json.Formatting.Indented));
        Check(queued.Snapshot.Entities.Single(x => x.Kind == EntityKind.Battle).Fields["pending/eventList/records"].AsReferences().Count > 0,
            "native queued status command payloads survive capture");
        var nativeBeforeInterpreter = NativeInventory();
        details["ruleInterpreterAssertions"] = RuleMachineScenario.Verify(before.Snapshot);
        details["ruleArchiveAssertions"] = RuleArchiveScenario.Verify();
        Check(true, "candidate rule archive validates without self-promotion");
        Check(NativeInventory() == nativeBeforeInterpreter, "resumable rule interpreter leaves native state unchanged");
        var battle = before.Snapshot.Entities.Single(x => x.Kind == EntityKind.Battle);
        var shuffleName = "listeners/Shuffle" + FightPlayer.Instance.Status.InstanceId;
        Check(!battle.Fields.TryGetValue(shuffleName, out var listeners) || listeners.AsReferences().Count == 0, "refill fixture has no unmodeled Shuffle listeners");
        var piles = new DeckPiles(before.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards,
            before.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Discard).Cards);
        var random = CapturedRandom(before);
        var inherentIds = before.Snapshot.Entities.Where(x => x.Kind == EntityKind.Card && x.Fields.ContainsKey("cachedTag/Inherent")).Select(x => x.Id).ToArray();
        var expectedPiles = DeckRefillRules.RefillAfterEvent(piles, inherentIds, random, "fight/default");
        manager.RandomIndex();
        var after = Capture("refill-after");
        Check(after.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.SequenceEqual(expectedPiles.Draw) &&
            after.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Discard).Cards.SequenceEqual(expectedPiles.Discard) &&
            CapturedRandom(after).Position("fight/default") == random.Position("fight/default"), "native refill order and random consumption match");
        var predictedDraw = expectedPiles.DrawTop();
        var cardDrawn = manager.DrawCard();
        var drawn = Capture("draw-after-refill");
        Check(CardId(after.Snapshot, cardDrawn.InstanceID) == predictedDraw.Card && drawn.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.SequenceEqual(predictedDraw.State.Draw),
            "native draw removes the final ordered instance");
        yield return Stable();
        yield return RepeatedNativeOccurrences();
    }

    private IEnumerator RepeatedNativeOccurrences()
    {
        var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
        while (FightUI.cardItemList.Count + ui.createCardQueue.Count < ui.CardTopCount) ui.CreateCardItem(new DataConfig("card_1", DataType.Card));
        yield return Stable();
        var config = new DataConfig("card_1", DataType.Card);
        ui.CreateCardItem(config);
        var before = Capture("overflow-first-occurrence");
        var card = CardId(before.Snapshot, config.InstanceID);
        var battle = before.Snapshot.Entities.Single(x => x.Kind == EntityKind.Battle);
        var player = battle.Fields["localPlayer"].AsReference();
        var expected = before.Snapshot.Fork();
        NativeRetrievalProgram.RequestCreation(expected, battle.Id, player, card);
        NativeRetrievalProgram.RequestCreation(expected, battle.Id, player, card);
        ui.CreateCardItem(config); ui.CreateCardItem(config);
        var repeated = Capture("overflow-repeated-occurrences");
        Check(repeated.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.SequenceEqual(expected.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards) &&
            repeated.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.Count(x => x == card) == 3,
            "native full-hand overflow retains repeated physical occurrences");
        NativeRetrievalProgram.Primitives["native.cards.get-from-deck"](expected,
            new[] { StateValue.Reference(battle.Id), StateValue.Reference(player), StateValue.References(new[] { card }) });
        ((ScriptExecutor)config.scriptExecutor).GetCardFromDeck(config);
        var retrieved = Capture("overflow-retrieval");
        Check(retrieved.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.SequenceEqual(expected.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards),
            "native retrieval removes one occurrence before overflow reappend");
        var pile = new DeckPiles(expected.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards, Array.Empty<long>()).DrawTop();
        var drawn = FightCardManager.Instance.DrawCard();
        var final = Capture("overflow-one-drawn");
        Check(ReferenceEquals(drawn, config) && pile.Card == card && final.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.SequenceEqual(pile.State.Draw),
            "native draw consumes one repeated occurrence");
        while (FightCardManager.Instance.cardList.Remove(config)) { }
    }
    private static int NativeCursor(Dice dice)
    {
        var cursor = typeof(Dice).GetField("_cursor", All)!.GetValue(dice);
        return (int)cursor.GetType().GetField("val", All)!.GetValue(cursor);
    }
    private static PooledRandom CapturedRandom(BattleCaptureResult capture)
    {
        var streams = capture.Snapshot.RandomStreams.Where(x => x.Algorithm == "native:pooled-f32-v25641160").ToArray();
        var states = streams.ToDictionary(x => x.Id, x => JObject.Parse(Encoding.UTF8.GetString(x.State.ToArray())));
        var hashes = states.Values.Select(x => (string)x["pool"]!).Distinct().ToArray();
        if (hashes.Length != 1) throw new InvalidOperationException("Native fixture contains multiple pooled random sources.");
        var bytes = Convert.FromBase64String(capture.Document.Blobs[hashes[0]]);
        var pool = new float[bytes.Length / 4]; Buffer.BlockCopy(bytes, 0, pool, 0, bytes.Length);
        return new PooledRandom(pool, states.Select(x => new KeyValuePair<int, int>(x.Key, (int)x.Value["cursor"]!)),
            capture.Snapshot.RandomAliases.Where(x => states.ContainsKey(x.Value)));
    }
}
