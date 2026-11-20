using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> SkillBindings => new[] {
        "prepare", "vocal", "refresh", "presentation", "self", "begin-retrieve", "begin-convert", "pay-calamity", "deck", "spend-popularity", "popularity", "popularity-buff", "generate", "buff-views", "cancelled-choices", "choice-token", "closing-choice", "closing-prompt", "event-owner", "toggle-view", "choice-views", "imported-task", "context-token",
        "selection-context", "selection-available", "selection-acquire", "selection-open", "selection-delegate", "selection-commit", "selection-completion", "selection-cleanup", "rethrow", "has-delay",
        "retrieve-complete", "generate-complete", "conversion-begin", "remove-permanent", "conversion-pile", "conversion-remove-pile", "conversion-pile-visual", "conversion-view", "conversion-fight-config"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.skill." + key, (s, a) => new NativeBattleEnvironment(s, this).SkillStep(key, a)));
    public NativeActionSession StartSkill(long skill, long target = 0) => new(this, EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programSet,
        NativeSkillPrograms.Prefix + "use", player, new[] { StateValue.Reference(skill), StateValue.Reference(target) }, AllBindings), DecisionBoundary.PostAction, true);
    private int SkillTime(string id) => state.Entities[adventure].Fields.TryGetValue("skillTime/" + id, out var value) ? value.AsInt32() : 0;
    private int Popularity => NativeCombatNumbers.TextToInt(state.Entities[adventure].Fields.TryGetValue("role/special/popularity", out var value) ? value.AsText() : "0", culture);
    private void RefreshSkillViews()
    {
        foreach (var skill in Field(battle, "skills").AsReferences())
        {
            var config = Ref(skill, "config"); var id = Field(config, "definitionId").AsText();
            if (state.Entities[adventure].Fields.ContainsKey("skillTime/" + id))
            { Write(skill, "ui/cooldown", StateValue.Int32(SkillTime(id))); Write(skill, "ui/cooldownVisible", StateValue.Boolean(SkillTime(id) > 0)); }
        }
    }
    private long SelfConfig(long config)
    {
        var executor = Ref(config, "executor"); NativeTargetRules.Select(state, config, "Self", this); return executor;
    }
    private void RequestCreatedCard(long card) => NativeRetrievalProgram.RequestCreation(state, battle, player, card);
    private StateValue? SkillStep(string op, IReadOnlyList<StateValue> a)
    {
        var first = a.Count > 0 && a[0].Kind == StateValueKind.EntityReference ? a[0].AsReference() : 0;
        switch (op)
        {
            case "prepare":
                if (!state.Entities[battle].Fields.TryGetValue("skill/contractsVersion", out var version) || version.AsInt32() != 1) throw new NotSupportedException("Recapture the native skill contracts with diagnostic v18.");
                if (NativeBattleBoundary.Read(state) != DecisionBoundary.Action || !Field(battle, "skills").AsReferences().Contains(first)) throw new InvalidOperationException("The requested skill no longer owns a ready player boundary.");
                var config = Ref(first, "config"); var id = Field(config, "definitionId").AsText();
                if (!state.Entities[adventure].Fields.ContainsKey("skillTime/" + id) || SkillTime(id) > 0) throw new InvalidOperationException("The native skill is cooling down or was not initialized.");
                if (id == "careercard_1" && (!state.Entities[battle].Fields.TryGetValue("achievement/retrievalSkillHooksExact", out var hooks) || !hooks.AsBoolean()))
                    throw new NotSupportedException("The retrieval skill's achievement hooks were not captured with reviewed identities.");
                var executor = Ref(config, "executor"); if (Ref(executor, "Self") != player) throw new NotSupportedException("The skill owner differs from the local player.");
                if (NativeCilPrimitives.TryRead(state.Entities[config], "IdolPopularityBaseCost", out var baseCost) && NativeCilPrimitives.TryRead(state.Entities[config], "IdolPopularityCostStep", out var step) &&
                    Popularity < unchecked(NativeCombatNumbers.TextToInt(baseCost.AsText(), culture) + NativeCombatNumbers.TextToInt(step.AsText(), culture) * Variable(config, "IdolPopularitySpendCount"))) throw new InvalidOperationException("Insufficient native popularity.");
                var target = a[1].AsReference(); if (target != 0 && (!state.Entities.ContainsKey(target) || !Living(target))) throw new InvalidOperationException("The skill target is unavailable.");
                InitializeFlowQueues();
                if (id == "careercard_1") Write(config, "achievement/cooldownBeforeUse", StateValue.Int32(SkillTime(id)));
                Write(executor, "Target", StateValue.Reference(target)); return StateValue.Reference(config);
            case "vocal": PlayRoleVocal(Ref(Ref(first, "executor"), "Self"), "Skill"); return null;
            case "refresh": RefreshSkillViews(); return null;
            case "buff-views":
                if (Bool(player, "buffBar/contentPresent")) foreach (var buff in Field(player, "buffBar/children").AsReferences().Where(id => id != 0)) Write(buff, "ui/isDirty", StateValue.Boolean(true)); return null;
            case "presentation":
                ScheduleActionPresentation(first, Ref(first, "executor"));
                // TrueUse's After hook runs when the skill returns, before any later choice cancellation.
                if (state.Entities[first].Fields.TryGetValue("achievement/cooldownBeforeUse", out var before))
                {
                    RemoveFields(first, key => key == "achievement/cooldownBeforeUse");
                    if (SkillTime("careercard_1") > before.AsInt32()) UpdateNativeAchievement("witch_skill", 1, 1);
                }
                return null;
            case "self": return StateValue.Reference(SelfConfig(first));
            case "deck": return StateValue.References(Cards(CardZoneKind.Draw));
            case "begin-retrieve": case "begin-convert":
                if (op == "begin-retrieve") SelfConfig(first);
                if (Cards(CardZoneKind.Draw).Count == 0) { Trace("caption:draw-pile-empty"); return StateValue.Boolean(false); }
                var skillId = op == "begin-retrieve" ? "careercard_1" : "careercard_9"; var previous = SkillTime(skillId); Write(adventure, "skillTime/" + skillId, StateValue.Int32(previous));
                if (op == "begin-retrieve" && (!Bool(battle, "ui/present") || Cards(CardZoneKind.Hand).Count + Cards(CardZoneKind.PendingCreation).Count >= Int(battle, "handCapacity"))) return StateValue.Boolean(false);
                Write(adventure, "skillTime/" + skillId, StateValue.Int32(unchecked(previous + (op == "begin-retrieve" ? 1 : 2)))); return StateValue.Boolean(true);
            case "pay-calamity": Write(adventure, "skillTime/careercard_3", StateValue.Int32(unchecked(SkillTime("careercard_3") + 2))); return null;
            case "spend-popularity":
                var uses = Variable(first, "IdolPopularitySpendCount"); var cost = unchecked(4 + uses); if (Popularity < cost) return StateValue.Boolean(false);
                Write(adventure, "role/special/popularity", StateValue.Text(unchecked(Popularity - cost).ToString(culture)));
                NativeCilPrimitives.Write(state, first, "IdolPopularitySpendCount", StateValue.Text(unchecked(uses + 1).ToString(culture)));
                NativeCilPrimitives.Write(state, first, "DesVal1", StateValue.Text(unchecked(5 + uses).ToString(culture))); return StateValue.Boolean(true);
            case "popularity": return StateValue.Int32(Popularity);
            case "popularity-buff": return StateValue.Reference(Field(player, "buffs").AsReferences().FirstOrDefault(buff => Field(buff, "BuffId").AsText() == "buff_popularity"));
            case "generate": return StateValue.References(new[] { "nocard_9", "nocard_10", "nocard_11", "nocard_12" }.Select(name => NewConfig(name, "Card", player, false)).ToArray());
            case "selection-context":
                var phase = Field(battle, "fight/fightType").AsInt64(); if (!Bool(battle, "fight/present") || phase == 0 || phase == 7 || phase == 8) return StateValue.Reference(0);
                var context = CilHeap.Next(state); var mode = a[1].AsText();
                state.Entities[context] = new StateEntity(context, EntityKind.PendingEffect, NativeSkillSelection.Definition, first, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["config"] = a[0], ["self"] = Field(Ref(first, "executor"), "Self"), ["mode"] = a[1], ["candidates"] = a[2], ["delay"] = a[3],
                        ["selected"] = StateValue.References(Array.Empty<long>()), ["viewOrder"] = StateValue.References(Array.Empty<long>()), ["maximum"] = StateValue.Int32(1), ["eventOwner"] = StateValue.Int64(context), ["acquired"] = StateValue.Boolean(false), ["opened"] = StateValue.Boolean(false), ["callbackDelivered"] = StateValue.Boolean(false),
                        ["flow/destroyToken"] = Field(battle, "flow/configToken"), ["paidCooldown"] = StateValue.Int32(mode == "retrieve" ? 1 : mode == "convert" ? 2 : 0) });
                return StateValue.Reference(context);
            case "has-delay": return StateValue.Boolean(Field(first, "delay").AsFloat32() > 0);
            case "selection-available": return StateValue.Boolean(!Bool(interaction, "script/deckUiSelectBusy") && !Bool(interaction, "deckUiOpen"));
            case "selection-acquire": Write(first, "acquired", StateValue.Boolean(true)); Write(interaction, "script/deckUiSelectBusy", StateValue.Boolean(true)); return null;
            case "selection-open":
                var external=Field(first,"mode").AsText()=="external";var currentSelf = external?0:Ref(Ref(Ref(first, "config"), "executor"), "Self");if(external&&Int(first,"maximum")==0)return StateValue.Boolean(false);
                if (Field(first, "candidates").AsReferences().Count == 0 || !external && Field(first, "mode").AsText() != "generate" && (!Bool(battle, "ui/topBarPresent") || currentSelf == 0 || Bool(currentSelf, "status/isNull")))
                { Write(first, "outcome", StateValue.Symbol("open-rejected-no-callback")); return StateValue.Boolean(false); }
                NativeSkillSelection.CreateViews(state, first); Write(interaction, "deckUiOpen", StateValue.Boolean(true)); Write(interaction, "selection/skillContext", StateValue.Reference(first)); Write(first, "opened", StateValue.Boolean(true)); return StateValue.Boolean(true);
            case "selection-delegate": return StateValue.Reference(CilHeap.CreateDelegate(state, programs[NativeSkillPrograms.Prefix + "select-callback"], first, 0));
            case "selection-commit": NativeSkillSelection.Commit(state, first, a[1].AsReferences()); Write(first, "outcome", StateValue.Symbol(Field(first, "selected").AsReferences().Count == 0 ? "callback-empty" : "callback-selected")); Write(interaction, "deckUiOpen", StateValue.Boolean(false)); return null;
            case "event-owner": return Field(first, "eventOwner");
            case "toggle-view": return StateValue.Boolean(state.Entities[state.Entities[first].OwnerId].Definition==NativeHandSelectionPrograms.Definition?NativeHandSelectionState.Toggle(state,first,a[1].AsInt64(),a[2].AsReference()):NativeSkillSelection.Toggle(state, first, a[1].AsInt64(), a[2].AsReference()));
            case "choice-views": return StateValue.References(state.Entities[state.Entities[first].OwnerId].Definition==NativeHandSelectionPrograms.Definition?NativeHandSelectionState.Selected(state):NativeSkillSelection.SelectedViews(state, state.Entities[first].OwnerId));
            case "imported-task": return Field(first, "task");
            case "context-token": return Field(first, "flow/destroyToken");
            case "selection-completion":
                if (Bool(first, "callbackDelivered")) throw new InvalidOperationException("The skill selection callback was already delivered."); Write(first, "callbackDelivered", StateValue.Boolean(true));
                return StateValue.Symbol(NativeSkillPrograms.Prefix + Field(first, "mode").AsText() + "-complete");
            case "selection-cleanup":
                if (state.Entities[first].Fields.TryGetValue("native/cancellationRegistration", out var registration) && registration.AsReference() != 0)
                { if (!Bool(Ref(first, "flow/destroyToken"), "requested")) NativeCancellationSource.Unregister(state, registration.AsReference()); Write(first, "native/cancellationRegistration", StateValue.Reference(0)); }
                if (Bool(first, "acquired")) Write(interaction, "script/deckUiSelectBusy", StateValue.Boolean(false));
                if (state.Entities[interaction].Fields.TryGetValue("selection/skillContext", out var active) && active.AsReference() == first)
                { Write(interaction, "selection/skillContext", StateValue.Reference(0)); Write(interaction, "deckUiOpen", StateValue.Boolean(false)); } return null;
            case "rethrow": throw new NativeRuleFaultException(a[1].AsText(), a[0].AsText(), a[2].AsReference());
            case "cancelled-choices": return StateValue.References(NativeCoroutineState.Choices(state).Select(choice => choice.Task).Where(task => {
                var owner = state.Entities[state.Entities[task].OwnerId]; return (owner.Definition == NativeSkillSelection.Definition || owner.Definition == NativeHandSelectionPrograms.Definition) && Ref(owner.Id,"flow/destroyToken")!=0 && Bool(Ref(owner.Id, "flow/destroyToken"), "requested"); }));
            case "choice-token": return Field(state.Entities[first].OwnerId, "flow/destroyToken");
            case "closing-choice":
                if (!Bool(interaction, "deckUiOpen")) return StateValue.Reference(0);
                if (!state.Entities[interaction].Fields.TryGetValue("selection/skillContext", out var owned) || owned.AsReference() == 0) throw new NotSupportedException("The native DeckUI close callback has no admitted owner.");
                var choice = NativeCoroutineState.Choices(state).SingleOrDefault(item => state.Entities[item.Task].OwnerId == owned.AsReference());
                if (choice == null) throw new InvalidOperationException("The closing deck window has no suspended selection.");
                Write(owned.AsReference(), "closeReason", StateValue.Symbol("battle-window-closed-callback")); return StateValue.Reference(choice.Task);
            case "closing-prompt": return StateValue.Int64(NativeCoroutineState.Choices(state).Single(choice => choice.Task == first).Prompt.Id);
            case "retrieve-complete":
                var retrieved = Field(first, "selected").AsReferences();
                if (retrieved.Count == 0) { Write(adventure, "skillTime/careercard_1", StateValue.Int32(0)); RefreshSkillViews(); }
                else RetrievePhysical(retrieved[0]); return null;
            case "generate-complete":
                var generated = Field(first, "selected").AsReferences();
                foreach (var card in generated) foreach (var zone in new[] { CardZoneKind.Draw, CardZoneKind.Discard }) { var values = Cards(zone); values.Remove(card); Zone(zone, values); }
                foreach (var card in generated) RequestCreatedCard(card); return null;
            case "conversion-begin":
                var chosen = Field(first, "selected").AsReferences();
                if (chosen.Count == 0) { Write(adventure, "skillTime/careercard_9", StateValue.Int32(unchecked(SkillTime("careercard_9") - 2))); RefreshSkillViews(); return StateValue.Reference(0); }
                var data = Definition(chosen[0]); Write(first, "blessing", StateValue.Text(CardConversionRules.Blessing(int.Parse((string?)data["Expend"] ?? "0", culture), int.Parse((string?)data["Rarity"] ?? "1", culture)))); return StateValue.Reference(chosen[0]);
            case "remove-permanent":
                var identity = Field(first, "vars/InstanceID").AsText(); var matched = Cards(CardZoneKind.PermanentDeck).Concat(Cards(CardZoneKind.Reserve)).FirstOrDefault(card => Field(card, "vars/InstanceID").AsText() == identity || (string?)Definition(card)["Id"] == identity);
                if (matched != 0 && !Field(matched, "vars/Tag").AsText().Contains("Eternal")) foreach (var zone in new[] { CardZoneKind.PermanentDeck, CardZoneKind.Reserve }) { var list = Cards(zone); list.Remove(matched); Zone(zone, list); } return null;
            case "conversion-pile":
                return StateValue.References(Cards((CardZoneKind)a[1].AsInt32()).Where(card => Field(card, "vars/InstanceID").AsText() == Field(first, "vars/InstanceID").AsText()));
            case "conversion-remove-pile":
                var selectedZone = (CardZoneKind)a[1].AsInt32(); var pile = Cards(selectedZone); pile.Remove(first); Zone(selectedZone, pile); return null;
            case "conversion-pile-visual":
                var view = CilHeap.Next(state); state.Entities[view] = new StateEntity(view, EntityKind.StateBlock, "aura:detached-card-view/v1", first, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["config"] = a[0], ["destroyed"] = StateValue.Boolean(false) });
                NativePresentationTimeline.Request(state, view, "burn-deck-card", GameDuration(1.8f), NativeSkillEffectsPrograms.Prefix + "destroy-detached-view"); return null;
            case "conversion-view": return StateValue.Reference(Cards((CardZoneKind)a[1].AsInt32()).FirstOrDefault(card => Field(card, "vars/InstanceID").AsText() == Field(first, "vars/InstanceID").AsText()));
            case "conversion-fight-config":
                var blessingConfig = NewConfig(Field(first, "blessing").AsText(), "Bless", player, false); var blessExecutor = Ref(blessingConfig, "executor"); Write(blessExecutor, "Self", Field(first, "self")); NativeStatusLists.ReplaceContents(state, NativeStatusLists.ObjectList(state, blessExecutor), new[] { Ref(first, "self") });
                Write(battle, "blessingRuntimeConfigs", StateValue.References(Field(battle, "blessingRuntimeConfigs").AsReferences().Concat(new[] { blessingConfig }))); Trace("presentation:obtained-blessing:" + Field(first, "blessing").AsText()); return StateValue.Reference(blessingConfig);
            default: throw new NotSupportedException(op);
        }
    }
    private void RetrievePhysical(long card)
    {
        foreach (var zone in new[] { CardZoneKind.Draw, CardZoneKind.Discard }) { var pile = Cards(zone); pile.Remove(card); Zone(zone, pile); }
        RequestCreatedCard(card);
    }
}
