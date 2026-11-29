using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    public NativeActionSession StartIntentAction(BattleSnapshot source, long actor) => StartIntent(source, actor, "execute");
    public NativeActionSession StartOtherEndRound(BattleSnapshot source, long actor) => StartIntent(source, actor, "end-round");
    /// <summary>ObjectAction.ActionShow selection and target scripts; the outer turn owns the returned display-list assignment.</summary>
    public NativeActionSession StartIntentPlanning(BattleSnapshot source, long actor) => StartIntent(source, actor, "plan");
    public NativeActionSession StartIntentCooldowns(BattleSnapshot source, long actor) => StartIntent(source, actor, "update-cooldowns");
    private NativeActionSession StartIntent(BattleSnapshot source, long actor, string operation) => new(this,
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, NativeIntentPrograms.Prefix + operation,
            actor, new[] { StateValue.Reference(actor) }, AllBindings), DecisionBoundary.PostAction);
    private IEnumerable<KeyValuePair<string, RulePrimitive>> IntentBindings => new[] {
        "prepare", "available", "head", "owned", "self", "target", "event", "payload", "presentation", "consume", "finish", "end-allowed", "positive-hp",
        "plan-begin", "plan-more", "heap-any", "heap-pop", "heap-push", "repeat-last", "off-cooldown", "select", "append", "concat", "more", "at",
        "selected-more", "selected-config", "cooldown"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.intent." + key, (s, a) => new NativeBattleEnvironment(s, this).IntentStep(key, a)));
    private StateValue? IntentStep(string step, IReadOnlyList<StateValue> args)
    {
        var owner = args.Count == 0 || args[0].Kind != StateValueKind.EntityReference ? 0 : args[0].AsReference();
        switch (step)
        {
            case "prepare":
                if (!Bool(owner, "unit/isOtherObj") || !Bool(owner, "intent/actionPresent")) throw new NotSupportedException("Intent execution requires a captured native ObjectAction.");
                if (!Bool(battle, "network/serverActive") || !Bool(battle, "network/playerIsServer")) throw new NotSupportedException("Intent execution requires local authority.");
                foreach (var queue in new[] { "eventList", "targetList", "processingEventList", "processingTargetList" })
                    if (Int(battle, "pending/" + queue + "/count") != 0) throw new NotSupportedException("Finish the native command continuation before starting an intent.");
                if (NativeCommandQueue.Read(state).Count != 0) throw new NotSupportedException("An intent cannot overwrite a pending command frame.");
                RemoveFields(battle, k => k.StartsWith(Prefix, StringComparison.Ordinal));
                Write(battle, Prefix + "afterHit", StateValue.References(Array.Empty<long>())); Write(battle, Prefix + "dirty", StateValue.References(Array.Empty<long>()));
                Trace("intent:begin:" + Id(owner)); return null;
            case "available": return StateValue.Boolean(Field(owner, "intent/CardList").AsReferences().Count != 0 && !Bool(owner, "unit/destroyed") && Field(battle, "roster/enemies").AsReferences().Count != 0);
            case "head": return Field(Field(owner, "intent/CardList").AsReferences()[0], "config");
            case "owned": return Field(owner, "status/roleControlled");
            case "self": Write(Ref(args[1].AsReference(), "executor"), "Self", StateValue.Reference(owner)); return null;
            case "target":
                Write(Ref(args[1].AsReference(), "executor"), "Target", StateValue.Reference(Bool(owner, "unit/isEnemy") ? player : Field(battle, "roster/enemies").AsReferences()[0])); return null;
            case "event": return StateValue.Text(args[1].AsText() + Id(args.Count > 2 ? Ref(Ref(args[2].AsReference(), "executor"), "Self") : owner));
            case "payload":
                var card = args[1].AsReference();
                return StateValue.Reference(EventPayloadState.Allocate(state, new RuleEventPayload("ActionData", new[] { "ActionData", "ISourceData", "System.ValueType", "System.Object" },
                    new Dictionary<string, StateValue> { ["Id"] = StateValue.Text(Id(owner)), ["data"] = args[1], ["dataId"] = Field(card, "definitionId"), ["dataType"] = Field(card, "dataType"),
                        ["rawData"] = NativeCilPrimitives.TryRead(state.Entities[card], "RawData", out var raw) ? raw : StateValue.Text("") })));
            case "presentation": PresentAction(owner); return null;
            case "consume": Write(owner, "intent/CardList", StateValue.References(Field(owner, "intent/CardList").AsReferences().Skip(1))); return null;
            case "finish":
                Trace("intent:fence-drained"); var trace = Field(battle, Prefix + "tracePages"); RemoveFields(battle, k => k.StartsWith(Prefix, StringComparison.Ordinal)); return trace;
            case "end-allowed": return StateValue.Boolean(Field(owner, "status/_state").AsInt64() != 2);
            case "positive-hp": return StateValue.Boolean(Int(owner, "status/curHp") > 0);
            case "plan-begin": Write(owner, "intent/CardList", StateValue.References(Array.Empty<long>())); return null;
            case "plan-more": return StateValue.Boolean(Field(owner, "intent/CardList").AsReferences().Count < Math.Max(0, Int(owner, "intent/ActionCount")));
            case "heap-any": return StateValue.Boolean(Field(owner, "intent/heap").AsReferences().Count != 0);
            case "heap-pop": return StateValue.Reference(NativeIntentHeap.Pop(state, owner));
            case "heap-push": NativeIntentHeap.Push(state, owner, args[1].AsReference()); return null;
            case "repeat-last":
                var list = Field(owner, "intent/CardList").AsReferences(); if (list.Count == 0) return StateValue.Boolean(false);
                Write(owner, "intent/CardList", StateValue.References(list.Concat(new[] { list[list.Count - 1] }))); return StateValue.Boolean(true);
            case "off-cooldown": return StateValue.Boolean(Int(owner, "nowCD") == 0); // isIgnored affects priority only, not availability.
            case "select":
                var intent = args[1].AsReference(); var config = Ref(intent, "config");
                Write(intent, "nowCD", StateValue.Int32(NativeCombatNumbers.TextToInt(NativeCilPrimitives.Text(Field(config, "vars/CD")), culture)));
                Write(owner, "intent/CardList", StateValue.References(Field(owner, "intent/CardList").AsReferences().Concat(new[] { intent }))); return null;
            case "append": return StateValue.References(args[0].AsReferences().Concat(new[] { args[1].AsReference() }));
            case "concat": return StateValue.References(args[0].AsReferences().Concat(args[1].AsReferences()));
            case "more": return StateValue.Boolean(args[1].AsInt32() < args[0].AsReferences().Count);
            case "at": return StateValue.Reference(args[0].AsReferences()[args[1].AsInt32()]);
            case "selected-more": return StateValue.Boolean(args[1].AsInt32() < Field(owner, "intent/CardList").AsReferences().Count);
            case "selected-config": return Field(Field(owner, "intent/CardList").AsReferences()[args[1].AsInt32()], "config");
            case "cooldown":
                var cd = Int(owner, "nowCD"); if (cd > 0) Write(owner, "nowCD", StateValue.Int32(cd - 1)); return Field(owner, "config");
            default: throw new NotSupportedException(step);
        }
    }
    private void PresentAction(long card)
    {
        var executor = Ref(card, "executor"); var self = Ref(executor, "Self");
        foreach (var unit in NativeStatusLists.Read(state, NativeStatusLists.ObjectList(state, executor)).Distinct())
        {
            if (unit == 0 || unit == self || Bool(unit, "status/isNull")) continue;
            var defended = Bool(unit, "status/hasPendingHitReaction") && Bool(unit, "status/pendingHitReactionFullyDefended");
            Write(unit, "status/hasPendingHitReaction", StateValue.Boolean(false)); Write(unit, "status/pendingHitReactionFullyDefended", StateValue.Boolean(false));
            if (defended || Int(unit, "status/defend") > 0)
            {
                var definition = Bool(unit, "unit/isFightPlayer")
                    ? definitions.Values.First(d => (string?)d["id"] == Field(unit, "player/id").AsText())["fields"]!
                    : Definition(Ref(unit, "config"));
                var effect = (string?)definition["DefendEffect"]; if (string.IsNullOrWhiteSpace(effect)) effect = "HitDefend";
                // Status overload sends itself to the wire but uses an empty local target list.
                Enqueue("Effect", unit, new Dictionary<string, StateValue> { ["name"] = StateValue.Text(effect!.Trim()), ["self"] = StateValue.Reference(unit), ["targets"] = StateValue.References(new[] { unit }) });
                NativeEffectRules.Play(state, unit, Array.Empty<long>(), effect!.Trim());
            }
        }
        ScheduleActionPresentation(card, executor);
    }
}
