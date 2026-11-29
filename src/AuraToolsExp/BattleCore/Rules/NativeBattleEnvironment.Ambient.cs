using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> AmbientBindings => new[] { "consume", "entry", "owner-creation", "owner-bored", "owner-chat", "dispatch-round", "dispatch-waiting-ui", "dispatch-config", "player-ended", "config-cancelled", "bored-alive", "bored-tick", "chat-tick", "actor", "old-bored-token", "new-bored", "chat-message", "new-chat" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.ambient." + key, (s,a) => new NativeBattleEnvironment(s, this).AmbientStep(key,a.Count == 0 ? 0 : a[0].AsReference())));
    private StateValue? AmbientStep(string operation, long context)
    {
        switch (operation)
        {
            case "actor": return Field(context, "actor");
            case "old-bored-token": return state.Entities[battle].Fields.TryGetValue("flow/boredToken", out var oldToken) ? oldToken : StateValue.Reference(0);
            case "new-bored":
                var token = NativeCancellationSource.Create(state, player, Int(battle, "flow/cancellationBuckets")); Write(battle, "flow/boredToken", StateValue.Reference(token));
                var linked = NativeTaskCompletion.CreateCallback(state, token, programs[NativeAmbientPrograms.Prefix + "cancel-source"]);
                NativeCancellationSource.Register(state, Ref(battle, "flow/destroyToken"), linked, Int(battle, "flow/cancellationBucket"));
                var child = CilHeap.Next(state); state.Entities[child] = new StateEntity(child, EntityKind.PendingEffect, "aura:bored-context/v1", player, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["actor"] = StateValue.Reference(player), ["flow/destroyToken"] = StateValue.Reference(token) }); return StateValue.Reference(child);
            case "chat-message":
                if (!Bool(battle, "chat/present")) return StateValue.Boolean(false);
                Write(battle, "chat/nowTime", StateValue.Float32(0)); Write(battle, "chat/outputVisible", StateValue.Boolean(true));
                if (Bool(battle, "chat/isTimerRunning")) return StateValue.Boolean(false); Write(battle, "chat/isTimerRunning", StateValue.Boolean(true)); return StateValue.Boolean(true);
            case "new-chat":
                var chat = CilHeap.Next(state); state.Entities[chat] = new StateEntity(chat, EntityKind.PendingEffect, "aura:chat-context/v1", battle, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["flow/destroyToken"] = state.Entities[battle].Fields.TryGetValue("flow/chatToken", out var chatToken) ? chatToken : Field(battle, "flow/destroyToken") }); return StateValue.Reference(chat);
            case "consume":
                var result = NativePromiseLifetime.GetResult(state, Ref(context, "source"), checked((short)Int(context, "token"))); return StateValue.Boolean(result.Status == NativeTaskStatus.Succeeded);
            case "entry": return StateValue.Symbol(NativeAmbientPrograms.Prefix + Field(context, "kind").AsText());
            case "owner-creation": return StateValue.Reference(player);
            case "owner-bored": case "owner-chat": return StateValue.Reference(context);
            case "dispatch-round":
                Write(battle, "turn/resuming", StateValue.Boolean(true));
                var callback = NativeTaskCompletion.CreateCallback(state, battle, programs[NativeAmbientPrograms.Prefix + "start-round"]);
                NativeUnityCoroutineQueue.EnqueueInvocation(state, NativeTaskCompletion.ScheduleCallback(state, context, callback)); return null;
            case "dispatch-waiting-ui": Write(battle, "ui/waitingPresent", StateValue.Boolean(false)); return null;
            case "dispatch-config": Trace("native:application-cancellation-observed"); return null;
            case "player-ended": return Field(player, "player/isEnd");
            case "config-cancelled": return StateValue.Boolean(state.Entities[Ref(context, "flow/destroyToken")].Fields["requested"].AsBoolean());
            case "bored-alive": return StateValue.Boolean(Bool(battle, "ui/present") && Field(battle, "fight/fightType").AsInt64() == 3 && !state.Entities[Ref(context, "flow/destroyToken")].Fields["requested"].AsBoolean());
            case "bored-tick":
                if (ScaledTime - Field(player, "narration/boredLastAction").AsFloat32() >= 20f) { PlayRoleVocal(player, "Bored"); Write(player, "narration/boredLastAction", StateValue.Float32(ScaledTime)); } return null;
            case "chat-tick":
                var time = Field(battle, "chat/nowTime").AsFloat32() + 1; Write(battle, "chat/nowTime", StateValue.Float32(time));
                var again = Bool(battle, "chat/present") && !Bool(battle, "chat/isOpen") && time <= 100;
                if (!again) { Write(battle, "chat/isTimerRunning", StateValue.Boolean(false)); if (!Bool(battle, "chat/isOpen")) Write(battle, "chat/outputVisible", StateValue.Boolean(false)); }
                return StateValue.Boolean(again);
            default: throw new NotSupportedException(operation);
        }
    }
}
