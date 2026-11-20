using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> TurnBindings => new[] {
        "end-prepare", "end-disable", "alive", "announce", "burn-count", "retain-count", "reset-once-cost", "discard-candidates",
        "player-begin", "player-tip", "player-can-act", "player-skip", "player-reset", "player-init-return", "dying-vocal", "draw-count", "role-alive", "start-idle-vocal",
        "other-alive", "other-skip", "set-action-object", "can-intent", "other-continue", "other-update", "round-available", "freeze-order", "publish-intents", "plan-actor", "assign-intents", "next-round",
        "actor-available", "select-actor", "boxed-unit-wait", "actor-this-hp", "is-player", "player-ended", "animation-idle", "unselect-actor", "resume-round", "resume-order", "resume-index", "resume-actor"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.turn." + key, (s, a) => new NativeBattleEnvironment(s, this).TurnStep(key, a)));
    private bool Living(long owner) => owner != 0 && !Bool(owner, "unit/destroyed") && Field(owner, "status/_state").AsInt64() != 2;
    private bool IntentAllowed(long owner) => Living(owner) && Field(owner, "status/_state").AsInt64() != 1 && Int(owner, "status/curHp") > 0 && Field(battle, "fight/fightType").AsInt64() != 8;
    private StateValue? TurnStep(string operation, IReadOnlyList<StateValue> args)
    {
        var owner = args.Count > 0 && args[0].Kind == StateValueKind.EntityReference ? args[0].AsReference() : player;
        switch (operation)
        {
            case "resume-round": var resuming = state.Entities[battle].Fields.TryGetValue("turn/resuming", out var resume) && resume.AsBoolean(); Write(battle, "turn/resuming", StateValue.Boolean(false)); return StateValue.Boolean(resuming);
            case "resume-order": return Field(battle, "turn/resumeOrder");
            case "resume-index": return Field(battle, "turn/resumeIndex");
            case "resume-actor": return StateValue.Reference(player);
            case "end-prepare": InitializeFlowQueues(); return StateValue.References(Cards(CardZoneKind.Hand).Where(id => CardTag(id, "Nihility")));
            case "end-disable":
                if (Field(battle, "fight/fightType").AsInt64() != 3) return StateValue.Boolean(false);
                Write(interaction, "card/canUse", StateValue.Boolean(false)); Write(battle, "ui/turnButtonInteractable", StateValue.Boolean(false)); return StateValue.Boolean(true);
            case "alive": return StateValue.Boolean(Living(owner));
            case "burn-count": return StateValue.Int32(NativeCombatNumbers.UncheckedInt(Dynamic(owner, "BurnCount", 0)));
            case "retain-count":
                var retain = NativeCombatNumbers.UncheckedInt(Dynamic(owner, "RetainCard", 0)); Write(battle, "ui/ShouldCard", StateValue.Int32(retain)); return StateValue.Int32(retain);
            case "reset-once-cost": foreach (var card in Cards(CardZoneKind.Hand)) NativeCilPrimitives.Write(state, card, "OnceExCost", StateValue.Text("0")); return null;
            case "discard-candidates":
                var cards = Cards(CardZoneKind.Hand).Where(id => !CardTag(id, "Retain")).ToArray(); foreach (var id in cards) Write(id, "hand/ignore", StateValue.Boolean(true));
                return StateValue.References(cards.Reverse());
            case "announce":
                var completed = Field(battle, "turn/donePlayers").AsReferences().ToList();
                if (!completed.Contains(owner)) completed.Add(owner);
                Write(battle, "turn/donePlayers", StateValue.References(completed)); Write(battle, "turn/announceCount", StateValue.Int32(completed.Count));
                if (completed.Count >= Int(battle, "network/connectionCount"))
                { Write(battle, "turn/donePlayers", StateValue.References(Array.Empty<long>())); Write(battle, "turn/announceCount", StateValue.Int32(0)); Write(player, "player/isEnd", StateValue.Boolean(true)); }
                return null;
            case "player-begin":
                InitializeFlowQueues(); Write(owner, "player/isEnd", StateValue.Boolean(false)); Write(battle, "fight/fightType", StateValue.Int64(3)); Write(battle, "player/TotalCost", StateValue.Int32(0));
                if (Bool(battle, "ui/IsReset") && Bool(battle, "ui/present")) { Write(battle, "ui/IsReset", StateValue.Boolean(false)); return StateValue.Boolean(true); }
                return StateValue.Boolean(false);
            case "player-tip": NativePresentationTimeline.Request(state, battle, "your-turn-caption", 3f, ""); return null; // ShowTip invokes its callback synchronously.
            case "player-init-return":
                // The native After:Fight_PlayerTurn.Init achievement hook resets the count for this turn.
                if (state.Entities[battle].Fields.ContainsKey("achievement/currentTurnPlayedCards"))
                    Write(battle, "achievement/currentTurnPlayedCards", StateValue.Int32(0));
                return null;
            case "player-can-act": return StateValue.Boolean(Bool(battle, "ui/present") && Field(owner, "status/_state").AsInt64() == 0);
            case "player-skip":
                Write(owner, "status/dynamic/thisHP", StateValue.Float32(0));
                if (Field(owner, "status/_state").AsInt64() == 1) Write(owner, "status/_state", StateValue.Int64(0)); return null;
            case "player-reset":
                if (!Bool(interaction, "ui/InIEn")) Write(interaction, "card/canUse", StateValue.Boolean(true));
                Write(battle, "ui/turnButtonInteractable", StateValue.Boolean(true)); Write(battle, "ui/turnButtonActive", StateValue.Boolean(true)); Write(owner, "status/dynamic/thisHP", StateValue.Float32(0));
                if (Int(owner, "player/curPowerCount") < Int(owner, "player/maxPowerCount")) Write(owner, "player/curPowerCount", Field(owner, "player/maxPowerCount"));
                if (Bool(battle, "debug/clearShieldOnTurnStart")) foreach (var unit in Field(battle, "statusOrder").AsReferences().Where(Living))
                    if (Int(unit, "status/defend") != 0) { new NativeVitalRules(state, this).SetDefend(unit, 0); UpdateStatus(unit); }
                return null;
            case "dying-vocal":
                if (Int(owner, "status/maxHp") > 0 && (float)unchecked(Int(owner, "status/curHp") + Int(owner, "status/defend")) < Int(owner, "status/maxHp") * .2f)
                { PlayRoleVocal(owner, "Dying"); if (!NarrationSuppressed("Dying")) PlayNarration(new[] { 17, 18 }, false); } return null;
            case "draw-count": return StateValue.Int32(NativeCombatNumbers.UncheckedInt(Dynamic(owner, "RoundCard", 0)));
            case "role-alive": return StateValue.Boolean(!Bool(adventure, "role/isDead"));
            case "start-idle-vocal": Write(owner, "narration/boredLastAction", Field(battle, "clock/scaledTime")); return null;
            case "other-alive": return StateValue.Boolean(Living(owner));
            case "other-skip":
                var skip = Field(owner, "status/_state").AsInt64() == 1; if (skip) Write(owner, "status/_state", StateValue.Int64(0)); return StateValue.Boolean(skip);
            case "set-action-object": Write(owner, "presentation/intentVisible", StateValue.Boolean(true)); return null;
            case "can-intent": return StateValue.Boolean(IntentAllowed(owner) && args[1].AsInt32() < Field(owner, "intentCards").AsReferences().Count && Field(owner, "intent/CardList").AsReferences().Count > 0);
            case "other-continue": return StateValue.Boolean(IntentAllowed(owner));
            case "other-update": return StateValue.Boolean(Living(owner) && Int(owner, "status/curHp") > 0 && Field(battle, "fight/fightType").AsInt64() != 8);
            case "round-available": return StateValue.Boolean(Bool(battle, "ui/present") && Int(battle, "enemy/count") > 0 && Field(battle, "roster/enemies").AsReferences().Count != 0);
            case "freeze-order":
                InitializeFlowQueues();
                if (!Bool(battle, "network/serverActive") || !Bool(battle, "network/playerIsServer")) throw new NotSupportedException("Native round authority belongs to the local server profile.");
                var order = Field(battle, "actionOrder").AsReferences().Where(id => Bool(id, "unit/isFightPlayer") || Living(id)).ToArray();
                Write(battle, "turn/frozenOrder", StateValue.References(order)); Write(battle, "actionOrder", StateValue.References(order));
                Write(battle, "turn/nextIntentRevision", StateValue.Int32(unchecked(Int(battle, "turn/nextIntentRevision") + 1))); return StateValue.References(order);
            case "plan-actor":
                var plan = Bool(owner, "unit/isOtherObj") && Living(owner);
                if (plan) Write(owner, "intent/ActionCount", Field(owner, "intent/MaxActionCount")); return StateValue.Boolean(plan);
            case "assign-intents":
                Write(owner, "intentCards", StateValue.References(Field(owner, "intent/CardList").AsReferences())); Write(owner, "intent/ActionIntentRevision", Field(battle, "turn/nextIntentRevision")); return null;
            case "publish-intents":
                Write(battle, "turn/appliedIntentRevision", Field(battle, "turn/nextIntentRevision")); Write(battle, "turn/consumedIntentRevision", Field(battle, "turn/nextIntentRevision")); return null;
            case "next-round":
                var alive = Field(battle, "actionOrder").AsReferences().Where(id => Bool(id, "unit/isFightPlayer") || Living(id)).ToArray(); Write(battle, "actionOrder", StateValue.References(alive));
                return StateValue.Boolean(alive.Length != 0 && Int(battle, "enemy/count") > 0 && Bool(battle, "ui/present"));
            case "actor-available": return StateValue.Boolean(!Bool(owner, "unit/destroyed") && (Bool(owner, "unit/isFightPlayer") || Living(owner)) && Bool(battle, "ui/present"));
            case "select-actor":
                Write(battle, "turn/currentActor", StateValue.Reference(owner)); Write(owner, "presentation/selected", StateValue.Boolean(true));
                Write(battle, "fight/fightType", StateValue.Int64(Bool(owner, "unit/isFightPlayer") ? 3 : Bool(owner, "unit/isEnemy") ? 6 : 5)); return null;
            case "boxed-unit-wait": _ = FlowDelay(owner, 2f); return null; // IEnumerator yields a boxed UniTask, not ToCoroutine: the orphan promise remains owned by its runner.
            case "actor-this-hp": Write(owner, "status/dynamic/thisHP", StateValue.Float32(0)); return null;
            case "is-player": return Field(owner, "unit/isFightPlayer");
            case "player-ended": return StateValue.Boolean(!Bool(battle, "ui/present") || Bool(owner, "player/isEnd"));
            case "animation-idle": return StateValue.Boolean(!Bool(battle, "ui/present") || !Bool(battle, "ui/NowAnimation"));
            case "unselect-actor": if (args[1].AsInt32() < args[2].AsReferences().Count - 1) Write(owner, "presentation/selected", StateValue.Boolean(false)); return null;
            default: throw new NotSupportedException(operation);
        }
    }
}
