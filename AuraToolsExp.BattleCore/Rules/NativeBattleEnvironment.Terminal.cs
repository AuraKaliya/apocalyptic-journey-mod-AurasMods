using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> TerminalBindings => new[] {
        "victory-check", "wheel-available", "wheel-pop", "can-win", "battle", "request-win", "receive-win", "store-win", "mark-player-dead", "loss-check", "win-begin", "win-none", "animations-finished", "clear-cooldowns", "remaining-enemies",
        "level-event", "player-event", "reward-multiplier", "win-narration", "score", "win-ui", "win-finish", "loss-begin", "is-fake", "loss-finish", "role-cards", "reset-card", "clear-executor", "blessings", "fight-disposal", "trigger-disposal", "close-ui", "cancel-selections", "ui-owner", "ui-cards", "ui-statuses", "ui-cleared"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.terminal." + key, (s, a) => new NativeBattleEnvironment(s, this).TerminalStep(key, a)));
    private bool TombEnabled => state.Entities[adventure].Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix + "TombUse", out var flag) && bool.TryParse(flag.AsText(), out var enabled) && enabled;
    private void ResetNativeSelection()
    {
        Write(interaction, "ui/SpecialCount", StateValue.Int32(0)); Write(interaction, "ui/CanBeforeEnd", StateValue.Boolean(false)); Write(interaction, "ui/selectConfirmed", StateValue.Boolean(false));
        Write(interaction, "ui/InIEn", StateValue.Boolean(false)); Write(interaction, "selection/selected", StateValue.References(Array.Empty<long>()));
        RemoveFields(interaction, key => key == "ui/SelectType"); Write(interaction, "ui/SelectType/isNull", StateValue.Boolean(true));
    }
    private StateValue? TerminalStep(string operation, IReadOnlyList<StateValue> args)
    {
        var owner = args.Count > 0 && args[0].Kind == StateValueKind.EntityReference ? args[0].AsReference() : player;
        switch (operation)
        {
            case "victory-check": return StateValue.Boolean(Int(battle, "enemy/count") == 0 && Bool(battle, "ui/present"));
            case "wheel-available": return StateValue.Boolean(Bool(battle, "enemy/wheelEnabled") && Int(battle, "enemy/pendingCount") > 0 && Bool(battle, "network/playerIsServer"));
            case "wheel-pop":
                var count = Int(battle, "enemy/pendingCount"); if (count == 0) throw new InvalidOperationException("Wheel request is empty.");
                var next = Field(battle, "enemy/pending/0"); for (var i = 1; i < count; i++) Write(battle, "enemy/pending/" + (i - 1), Field(battle, "enemy/pending/" + i));
                RemoveFields(battle, k => k == "enemy/pending/" + (count - 1)); Write(battle, "enemy/pendingCount", StateValue.Int32(count - 1)); return next;
            case "can-win":
                ResetNativeSelection(); Write(interaction, "deck/open", StateValue.Boolean(false));
                if (Bool(battle, "ui/isWin")) return StateValue.Boolean(false);
                Write(battle, "ui/isWin", StateValue.Boolean(true)); var type = Field(battle, "fight/fightType").AsInt64(); return StateValue.Boolean(Bool(battle, "fight/present") && type != 7 && type != 8);
            case "battle": return StateValue.Reference(battle);
            case "request-win":
                var request = CilHeap.Next(state);
                state.Entities[request] = new StateEntity(request, EntityKind.PendingEffect, "aura:native-win-command/v1", battle, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["frame"] = StateValue.Int32(NativeFrameSchedule.Clock(state).Frame), ["state"] = StateValue.Symbol("queued") });
                var requests = state.Entities[battle].Fields.TryGetValue("flow/terminalRequests", out var queued) ? queued.AsReferences() : Array.Empty<long>();
                Write(battle, "flow/terminalRequests", StateValue.References(requests.Concat(new[] { request }))); return null;
            case "receive-win":
                var pending = state.Entities[battle].Fields.TryGetValue("flow/terminalRequests", out var queue) ? queue.AsReferences() : Array.Empty<long>();
                var nextRequest = pending.FirstOrDefault(id => Int(id, "frame") < Int(battle, "clock/frame")); if (nextRequest == 0) return StateValue.Reference(0);
                Write(nextRequest, "state", StateValue.Symbol("delivered")); Write(battle, "flow/terminalRequests", StateValue.References(pending.Where(id => id != nextRequest))); return StateValue.Reference(battle);
            case "store-win": Write(battle, "flow/winTask", args[0]); return null;
            case "mark-player-dead":
                if (TombEnabled && Field(battle, "fight/fightType").AsInt64() == 3 && Field(battle, "roster/players").AsReferences().Contains(owner) && !Bool(owner, "status/firstDeadReviveMarked") && !Bool(owner, "status/firstDeadReviveConsumed"))
                { Write(battle, "turn/firstDeadPlayer", StateValue.Reference(owner)); Write(owner, "status/firstDeadReviveMarked", StateValue.Boolean(true)); }
                if (owner == player) Write(adventure, "role/isDead", StateValue.Boolean(true));
                Write(owner, "role/isDead", StateValue.Boolean(true));
                return StateValue.Boolean(owner == player && Field(battle, "fight/fightType").AsInt64() == 3);
            case "loss-check": return StateValue.Boolean(Bool(battle, "fight/present") && Field(battle, "roster/players").AsReferences().All(id => !Living(id)) && Field(battle, "fight/fightType").AsInt64() != 7 && Field(battle, "fight/fightType").AsInt64() != 0);
            case "win-begin":
                if (!Bool(battle, "fight/present") || Field(battle, "fight/fightType").AsInt64() == 0 || Field(battle, "fight/fightType").AsInt64() == 7) return StateValue.Boolean(false);
                InitializeFlowQueues(); Write(battle, "fight/fightType", StateValue.Int64(7));
                if (Bool(adventure, "role/isDead") || Int(adventure, "role/san") <= 0) { Write(adventure, "role/isDead", StateValue.Boolean(false)); new NativeVitalRules(state, this).SetRoleSan(5); }
                Write(battle, "turn/donePlayers", StateValue.References(Array.Empty<long>())); Write(battle, "turn/announceCount", StateValue.Int32(0)); return StateValue.Boolean(true);
            case "win-none": Write(battle, "fight/fightType", StateValue.Int64(0)); RecordNativeFightWon(); return null;
            case "animations-finished": return StateValue.Boolean(!Bool(battle, "ui/present") || !Bool(battle, "ui/NowAnimation"));
            case "clear-cooldowns": foreach (var key in state.Entities[adventure].Fields.Keys.Where(key => key.StartsWith("skillTime/", StringComparison.Ordinal)).ToArray()) Write(adventure, key, StateValue.Int32(0)); return null;
            case "remaining-enemies": return Field(battle, "roster/enemies");
            case "level-event": var level = Field(battle, "fight/level").AsText(); return StateValue.Text("Win" + (level == "level_10046" || level == "level_10051" ? "level_*0" : level));
            case "player-event": return StateValue.Text("Win" + Id(player));
            case "reward-multiplier": Write(battle, "win/rewardMultiplier", Field(battle, "enemy/settlementMultiplier")); return null;
            case "win-narration": PlayWinNarration(); return null;
            case "score":
                Write(adventure, "role/sumFeat", StateValue.Int32(unchecked(Int(adventure, "role/sumFeat") + 150 * Int(battle, "win/rewardMultiplier") + Int(battle, "win/settlementScoreBonus")))); return null;
            case "win-ui":
                Write(battle, "actionOrder", StateValue.References(Array.Empty<long>())); ResetNativeSelection();
                var stage = Field(battle, "fight/level").AsText(); var close = new[] { "level_*0", "level_10046", "level_10048", "level_10051" }.Contains(stage);
                if (close) Write(adventure, "role/InHighTide", StateValue.Boolean(true)); else Write(battle, "ui/ShowReward", StateValue.Boolean(true)); return StateValue.Boolean(close);
            case "win-finish": Write(battle, "flow/terminal", StateValue.Symbol("BattleWon")); state.Boundary = DecisionBoundary.PostAction; return null;
            case "is-fake":return Field(battle,"fight/IsFake");
            case "loss-begin":
                if (Field(battle, "fight/fightType").AsInt64() == 7 || Field(battle, "fight/fightType").AsInt64() == 0) return StateValue.Boolean(false);
                
                InitializeFlowQueues(); Write(battle, "fight/fightType", StateValue.Int64(8)); return StateValue.Boolean(true);
            case "loss-finish": Write(battle, "fight/fightType", StateValue.Int64(0)); Write(battle, "actionOrder", StateValue.References(Array.Empty<long>())); Write(battle, "flow/terminal", StateValue.Symbol("BattleLost")); Write(battle, "ui/gameExitPresent", StateValue.Boolean(true)); return null;
            case "role-cards": return StateValue.References(Cards(CardZoneKind.PermanentDeck).Concat(Cards(CardZoneKind.Reserve)).Concat(Field(adventure, "role/enchantmentOrder").AsReferences()).Where(id => id != 0));
            case "reset-card":
                foreach (var key in new[] { "ThisCount", "ExCost", "OnceExCost" }) NativeCilPrimitives.Write(state, owner, key, StateValue.Text("0"));
                foreach (var key in new[] { "SpecialTag", "DesVal1", "DesVal2", "DesVal3", "DesVal4" }) NativeCilPrimitives.Write(state, owner, key, StateValue.Text("")); return Field(owner, "executor");
            case "clear-executor":
                NativeRoleWatchers.Clear(state, owner); foreach (var key in new[] { "status", "Self", "Target" }) Write(owner, key, StateValue.Reference(0));
                var list = NativeStatusLists.ObjectList(state, owner); if (list != 0) NativeStatusLists.Clear(state, list); return null;
            case "blessings": return Field(battle, "blessingRuntimeConfigs");
            case "fight-disposal": return StateValue.Int32(2);
            case "trigger-disposal": return StateValue.Int32(1);
            case "close-ui":
                Write(battle, "ui/present", StateValue.Boolean(false)); Write(battle, "ui/NowAnimation", StateValue.Boolean(false)); Write(interaction, "card/canUse", StateValue.Boolean(false)); ResetNativeSelection(); NativePresentationTimeline.KillOwner(state, battle);
                return Field(battle, "flow/destroyToken");
            case "ui-owner": return Field(battle, "ui/nativeIdentity");
            case "ui-cards": return StateValue.References(state.Entities.Values.Where(e => e.Kind == EntityKind.Card && e.Fields.ContainsKey("hand/viewIdentity")).Select(e => e.Id));
            case "ui-statuses": return Field(battle, "statusOrder");
            case "ui-cleared":
                Zone(CardZoneKind.Hand, Array.Empty<long>()); Zone(CardZoneKind.InPlay, Array.Empty<long>());
                Write(interaction, "deck/open", StateValue.Boolean(false)); Write(battle, "ui/activeActionCount", StateValue.Int32(0)); return null;
            case "cancel-selections": return StateValue.References(NativeCoroutineState.Choices(state).Select(choice => choice.Task).Where(task => state.Entities[state.Entities[task].OwnerId].Definition != NativeSkillSelection.Definition));
            default: throw new NotSupportedException(operation);
        }
    }
}
