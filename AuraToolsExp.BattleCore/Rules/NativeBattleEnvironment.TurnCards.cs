using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> TurnCardBindings => new[] {
        "event", "payload", "burn-allowed", "burn-remove", "burn-visual", "discard-remove", "discard-zone", "discard-visual", "fight-active",
        "selection-open", "selection-prepare", "selection-count", "selection-all", "selection-commit", "selection-removals", "selection-finish",
        "capacity", "needs-refill", "has-discard", "shuffle", "has-draw", "draw-one", "enqueue", "full-hand", "ui-started", "creator-alive", "dequeue", "create-bind", "create-view", "view-initialize", "create-finish", "creation-delay", "draw-context", "draw-delay"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.turn-card." + key, (s, a) => new NativeBattleEnvironment(s, this).TurnCardStep(key, a)));
    private bool CardTag(long card, string tag)
    {
        if (!Bool(card, "tagsCached")) RefreshCardTags(card);
        return state.Entities[card].Fields.TryGetValue("cachedTag/" + tag, out var value) && value.AsBoolean();
    }
    private void RefreshCardTags(long card)
    {
        var vars = state.Entities[card].Fields;
        var tag = vars.TryGetValue("vars/Tag", out var value) ? value.AsText() : (string?)Definition(card)["Tag"] ?? "";
        var special = vars.TryGetValue("vars/SpecialTag", out var flags) ? flags.AsText() : "";
        RemoveFields(card, key => key.StartsWith("cachedTag/", StringComparison.Ordinal));
        foreach (var item in DeckRefillRules.ParseUncachedTags(tag, special)) Write(card, "cachedTag/" + item, StateValue.Boolean(true));
        Write(card, "tagsCached", StateValue.Boolean(true));
    }
    private bool RemoveHandCard(long card)
    {
        var hand = Cards(CardZoneKind.Hand); hand.Remove(card); Zone(CardZoneKind.Hand, hand);
        var active = Cards(CardZoneKind.InPlay); active.Remove(card); Zone(CardZoneKind.InPlay, active);
        for (var i = 0; i < hand.Count; i++) Write(hand[i], "hand/index", StateValue.Int32(i));
        return hand.Count == 0;
    }
    private StateValue? TurnCardStep(string operation, IReadOnlyList<StateValue> args)
    {
        var card = args.Count > 0 && args[0].Kind == StateValueKind.EntityReference ? args[0].AsReference() : 0;
        switch (operation)
        {
            case "event": return StateValue.Text(args[0].AsText() + Id(player));
            case "payload":
                var name = args[0].AsText(); if (name != "BurnCard" && name != "CreateInt") return StateValue.Reference(0);
                var config = args[1].AsReference(); var type = name == "BurnCard" ? "BurnData" : "CreateData";
                return StateValue.Reference(EventPayloadState.Allocate(state, new RuleEventPayload(type, new[] { type, "ISourceData", "System.ValueType", "System.Object" },
                    new Dictionary<string, StateValue> { ["Id"] = StateValue.Text(Id(player)), ["data"] = args[1], ["dataId"] = Field(config, "definitionId"), ["dataType"] = Field(config, "dataType") })));
            case "burn-allowed": return StateValue.Boolean((args[1].AsBoolean() || !CardTag(card, "Froze")) && state.Entities[card].Fields.TryGetValue("hand/hasDone", out var done) && !done.AsBoolean() && !Bool(player, "unit/destroyed"));
            case "burn-remove":
                Write(card, "hand/ignore", StateValue.Boolean(true)); Write(card, "hand/hasDone", StateValue.Boolean(true)); Write(card, "hand/enabled", StateValue.Boolean(false));
                var fightCards = Field(battle, "rawCardView/FightcardList").AsReferences().ToList(); fightCards.Remove(card); Write(battle, "rawCardView/FightcardList", StateValue.References(fightCards));
                return StateValue.Boolean(RemoveHandCard(card));
            case "burn-visual":
                BeginCardExit(card, true);
                if (Field(battle, "fight/fightType").AsInt64() != 0 && state.Entities[battle].Fields.ContainsKey("achievement/burnedCardsThisBattle"))
                {
                    var burnCount = unchecked(Int(battle, "achievement/burnedCardsThisBattle") + 1);
                    Write(battle, "achievement/burnedCardsThisBattle", StateValue.Int32(burnCount));
                    UpdateNativeAchievement("burn_20", burnCount, 20);
                }
                return null;
            case "discard-remove": return StateValue.Boolean(RemoveHandCard(card));
            case "discard-zone":
                if (NativeCilPrimitives.TryRead(state.Entities[card], "HasBurn", out var burned) && burned.AsText() == "True") return StateValue.Boolean(false);
                var discarded = Cards(CardZoneKind.Discard); discarded.Add(card); Zone(CardZoneKind.Discard, discarded); return StateValue.Boolean(true);
            case "discard-visual": BeginCardExit(card, false); return null;
            case "fight-active": return StateValue.Boolean(Field(battle, "fight/fightType").AsInt64() != 0);
            case "selection-open": return StateValue.Boolean(Bool(battle, "ui/present") && !Bool(battle, "ui/isWin"));
            case "selection-prepare":
                var retain = args[0].AsBoolean(); var count = args[1].AsInt32(); var available = Cards(CardZoneKind.Hand).Where(id => retain || !CardTag(id, "Froze")).ToArray();
                Write(interaction, "ui/InIEn", StateValue.Boolean(true)); Write(interaction, "ui/CanBeforeEnd", StateValue.Boolean(false)); Write(interaction, "ui/selectConfirmed", StateValue.Boolean(false));
                Write(interaction, "ui/SelectType", StateValue.Text(retain ? "Retain" : "Burn")); RemoveFields(interaction, key => key == "ui/SelectType/isNull");
                Write(interaction, "ui/SpecialCount", StateValue.Int32(Math.Min(count, available.Length))); Write(interaction, "selection/selected", StateValue.References(Array.Empty<long>()));
                return StateValue.References(available);
            case "selection-count": return StateValue.Int32(Math.Max(0, Int(interaction, "ui/SpecialCount")));
            case "selection-all":
                var automatic = !args[0].AsBoolean() && args[1].AsInt32() >= Cards(CardZoneKind.Hand).Count || Cards(CardZoneKind.Hand).Count == 0;
                Write(interaction, "selection/automatic", StateValue.Boolean(automatic)); return StateValue.Boolean(automatic);
            case "selection-commit":
                var selected = args[0].AsReferences(); var maximum = args[1].AsInt32();
                if (selected.Count != maximum || selected.Any(id => !Cards(CardZoneKind.Hand).Contains(id) || !Bool(id, "hand/enabled"))) throw new InvalidOperationException("Native selection count, view readiness or candidates changed.");
                Write(interaction, "selection/selected", StateValue.References(selected)); Write(interaction, "ui/selectConfirmed", StateValue.Boolean(true)); return null;
            case "selection-removals":
                var keep = args[0].AsBoolean(); var chosen = args[1].AsReferences();
                var order = !keep && Bool(interaction, "selection/automatic") ? Cards(CardZoneKind.Hand).AsEnumerable() : Cards(CardZoneKind.Hand).AsEnumerable().Reverse();
                return StateValue.References(order.Where(id => keep ? !chosen.Contains(id) && !CardTag(id, "Retain") : chosen.Contains(id)));
            case "selection-finish":
                RemoveFields(interaction, key => key is "selection/selected" or "selection/viewList"); Write(interaction, "ui/SpecialCount", StateValue.Int32(0));
                Write(interaction, "ui/selectConfirmed", StateValue.Boolean(false)); Write(interaction, "ui/CanBeforeEnd", StateValue.Boolean(false)); Write(interaction, "ui/InIEn", StateValue.Boolean(false));
                RemoveFields(interaction, key => key == "ui/SelectType"); Write(interaction, "ui/SelectType/isNull", StateValue.Boolean(true)); Write(interaction, "card/canUse", StateValue.Boolean(true)); return null;
            case "capacity": return StateValue.Boolean(Cards(CardZoneKind.Hand).Count + Cards(CardZoneKind.PendingCreation).Count < Int(battle, "handCapacity"));
            case "needs-refill": return StateValue.Boolean(Cards(CardZoneKind.Draw).Count == 0 || Cards(CardZoneKind.Draw).Count < Int(battle, "ui/ShouldCard"));
            case "has-discard": return StateValue.Boolean(Cards(CardZoneKind.Discard).Count > 0);
            case "has-draw": return StateValue.Boolean(Cards(CardZoneKind.Draw).Count > 0);
            case "shuffle":
                var remaining = Cards(CardZoneKind.Discard); var shuffled = new List<long>(); Write(battle, "rawCardView/tempList", StateValue.References(remaining));
                while (remaining.Count > 0) { var next = NativeDiceState.Roll(state, "fight/default", 0, remaining.Count - 1); shuffled.Add(remaining[next]); remaining.RemoveAt(next); }
                Write(battle, "rawCardView/tempList", StateValue.References(remaining)); shuffled.AddRange(Cards(CardZoneKind.Draw));
                Zone(CardZoneKind.Draw, shuffled.Where(id => !CardTag(id, "Inherent")).Concat(shuffled.Where(id => CardTag(id, "Inherent")))); Zone(CardZoneKind.Discard, Array.Empty<long>());
                NativePresentationTimeline.Request(state, battle, "shuffle", 1f, NativeTurnCardPrograms.Prefix + "shuffle-finish"); return null;
            case "draw-one":
                var draw = Cards(CardZoneKind.Draw); var drawn = draw[draw.Count - 1]; draw.Remove(drawn); Zone(CardZoneKind.Draw, draw); return StateValue.Reference(drawn);
            case "enqueue":
                var pending = Cards(CardZoneKind.PendingCreation); if (Cards(CardZoneKind.Hand).Contains(card) || pending.Contains(card)) return null;
                if (Cards(CardZoneKind.Hand).Count + pending.Count >= Int(battle, "handCapacity")) { var tail = Cards(CardZoneKind.Draw); tail.Add(card); Zone(CardZoneKind.Draw, tail); }
                else { pending.Add(card); Zone(CardZoneKind.PendingCreation, pending); } return null;
            case "full-hand": PlayNarration(new[] { 21 }, false); return null;
            case "ui-started": return Field(battle, "ui/started");
            case "creator-alive": return StateValue.Boolean(Bool(battle, "ui/present") && !state.Entities[Ref(battle, "flow/destroyToken")].Fields["requested"].AsBoolean());
            case "dequeue":
                var creation = Cards(CardZoneKind.PendingCreation); if (creation.Count == 0) return StateValue.Reference(0);
                var head = creation[0]; creation.RemoveAt(0); Zone(CardZoneKind.PendingCreation, creation); return StateValue.Reference(head);
            case "create-bind": Write(Ref(card, "executor"), "Self", StateValue.Reference(player)); return null;
            case "create-view":
                if (!Bool(battle, "ui/cardContainerPresent")) return StateValue.Boolean(false);
                var view = CilHeap.Next(state); state.Entities[view] = new StateEntity(view, EntityKind.StateBlock, "native:CardView", player, StateLifetime.Instance, new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(card), ["destroyed"] = StateValue.Boolean(false),["controller"]=StateValue.Text(NativeCardControllers.Configured(state.Entities[card])),["enchantment"]=StateValue.Reference(0),["isReverse"]=StateValue.Boolean(false),["enabled"]=StateValue.Boolean(false) });
                Write(card, "hand/viewIdentity", StateValue.Int64(view)); Write(card, "hand/view", StateValue.Reference(view)); foreach (var flag in new[] { "hasUse", "hasDone", "draging", "ignore" }) Write(card, "hand/" + flag, StateValue.Boolean(false));
                Write(card, "hand/enabled", StateValue.Boolean(false)); return StateValue.Boolean(true);
            case "view-initialize":
                var executor = Ref(card, "executor"); var attackView = NativeCardControllers.Existing(state, card) == "AttackCardItem";
                if (attackView) NativeCilPrimitives.Write(state, card, "HasBurn", StateValue.Text("False"));
                Write(executor, "Self", StateValue.Reference(player));
                var enchantment = state.Entities[adventure].Fields.TryGetValue("role/enchantment/" + Field(card, "vars/InstanceID").AsText(), out var enchanted) ? Ref(enchanted.AsReference(), "executor") : state.Entities[card].Fields.TryGetValue("hand/enchantmentExecutor",out var priorEnch)?priorEnch.AsReference():0;
                Write(card, "hand/enchantmentExecutor", StateValue.Reference(enchantment));
                Write(Field(card,"hand/viewIdentity").AsInt64(),"enchantment",StateValue.Reference(enchantment));
                if (enchantment != 0) { Write(enchantment, "Self", StateValue.Reference(player)); if (attackView) NativeStatusLists.Clear(state, NativeStatusLists.ObjectList(state, enchantment)); }
                NativeStatusLists.Clear(state, NativeStatusLists.ObjectList(state, executor));
                if (!attackView) { RefreshCardTags(card); AddStatus(NativeStatusLists.ObjectList(state, executor), player); }
                NativeCilPrimitives.Write(state, card, "Usable", StateValue.Text("1")); return null;
            case "draw-context":
                return StateValue.Reference(NativeCardViewLifetime.Capture(state, card, Ref(battle, "flow/destroyToken")));
            case "draw-delay": return StateValue.Float32(NativeCardControllers.Existing(state, card) == "AttackCardItem" ? .1f : .2f);
            case "create-finish":
                if (NativeCardControllers.Existing(state, card) == "AttackCardItem") RefreshCardTags(card);
                else
                {
                    NativeCilPrimitives.Write(state, card, "HasBurn", StateValue.Text("False"));
                    var enemies = Field(battle, "roster/enemies").AsReferences(); if (enemies.Count > 0) Write(Ref(card, "executor"), "Target", StateValue.Reference(enemies[0]));
                }
                var hand = Cards(CardZoneKind.Hand); Write(card, "hand/index", StateValue.Int32(hand.Count)); hand.Add(card); Zone(CardZoneKind.Hand, hand);
                return null;
            case "creation-delay": return StateValue.Float32(.15f + .4f / (Cards(CardZoneKind.PendingCreation).Count + 1));
            default: throw new NotSupportedException(operation);
        }
    }
    private void BeginCardExit(long card, bool burn)
    {
        Write(card, "hand/ignore", StateValue.Boolean(true)); Write(card, "hand/hasDone", StateValue.Boolean(true)); Write(card, "hand/enabled", StateValue.Boolean(false));Write(CardView(card),"enabled",StateValue.Boolean(false));
        NativeCardViewLifetime.KillPresentation(state, card);
        var view = NativeCardViewLifetime.Capture(state, card, Ref(battle, "flow/destroyToken"));
        NativePresentationTimeline.Request(state, view, burn ? "burn-card" : "discard-card", GameDuration(burn ? 1.8f : 1f), NativeTurnCardPrograms.Prefix + "card-destroy");
    }
    private float GameDuration(float seconds) => seconds / Field(battle, "presentation/gameSpeed").AsFloat32();
}
