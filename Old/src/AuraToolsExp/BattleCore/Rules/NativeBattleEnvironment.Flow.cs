using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> FlowBindings => new[] { "delay", "delay-mode", "yield", "next-frame", "event", "more", "at", "less", "positive", "nonzero", "initialize-queues", "ui-idle", "deferred-parameters", "clock", "is-update" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.flow." + key, (s, a) => new NativeBattleEnvironment(s, this).FlowStep(key, a)));
    private void InitializeFlowQueues()
    {
        foreach (var key in new[] { "afterHit", "dirty" }) if (!state.Entities[battle].Fields.ContainsKey(Prefix + key)) Write(battle, Prefix + key, StateValue.References(Array.Empty<long>()));
        if (!state.Entities[battle].Fields.ContainsKey(Prefix + "tracePages")) Write(battle, Prefix + "tracePages", StateValue.References(Array.Empty<long>()));
    }
    private long FlowDelay(long owner, float seconds, NativeDelayKind kind = NativeDelayKind.Scaled, int frames = 0)
    {
        var runner = Ref(battle, "flow/updateRunner"); var pool = Ref(battle, "flow/pool/" + kind);
        var token = state.Entities[owner].Fields.TryGetValue("flow/destroyToken", out var localToken) ? localToken.AsReference() : Ref(battle, "flow/destroyToken");
        if (token != 0 && state.Entities[token].Fields["requested"].AsBoolean()) return NativePromiseLifetime.RentCancelled(state, owner, Ref(battle, "flow/pool/AutoReset"), token);
        var promise = NativePromiseLifetime.RentDelay(state, owner, pool, kind, Int(battle, "clock/frame"), seconds, frames);
        Write(promise, "cancellation", StateValue.Reference(token)); NativePlayerLoop.Add(state, runner, promise); return promise;
    }
    private StateValue? FlowStep(string operation, IReadOnlyList<StateValue> args)
    {
        switch (operation)
        {
            case "clock":
                Write(battle, "clock/scaledTime", args[1]); Write(battle, "clock/unscaledTime", args[2]); Write(battle, "clock/frame", args[0]); return null;
            case "is-update": return StateValue.Boolean(args[0].AsText() == "Update");
            case "delay": return StateValue.Reference(FlowDelay(args[0].AsReference(), args[1].AsFloat32()));
            case "delay-mode": return StateValue.Reference(FlowDelay(args[0].AsReference(), args[1].AsFloat32(), args[2].AsBoolean() ? NativeDelayKind.Unscaled : NativeDelayKind.Scaled));
            case "next-frame":return StateValue.Reference(FlowDelay(args[0].AsReference(),0,NativeDelayKind.NextFrame));
            case "yield": return StateValue.Reference(FlowDelay(args[0].AsReference(), 0, NativeDelayKind.Frames, 1));
            case "event": return StateValue.Text(args[1].AsText() + Id(args[0].AsReference()));
            case "more": return StateValue.Boolean(args[1].AsInt32() < args[0].AsReferences().Count);
            case "at": return StateValue.Reference(args[0].AsReferences()[args[1].AsInt32()]);
            case "less": return StateValue.Boolean(args[0].AsInt32() < args[1].AsInt32());
            case "positive": return StateValue.Boolean(args[0].AsInt32() > 0);
            case "nonzero": return StateValue.Boolean(args[0].AsInt32() != 0);
            case "initialize-queues": InitializeFlowQueues(); return null;
            case "ui-idle": return StateValue.Boolean(!Bool(battle, "ui/present") || Bool(battle, "ui/isWin") || !Bool(interaction, "ui/InIEn") && Cards(CardZoneKind.PendingCreation).Count == 0);
            case "deferred-parameters":
                var id = CilHeap.Next(state);
                state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, "aura:deferred-flow/v1", args[0].AsReference(), StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["owner"] = args[0], ["program"] = args[1], ["seconds"] = args[2], ["unscaled"] = args[3] });
                return StateValue.Reference(id);
            default: throw new NotSupportedException(operation);
        }
    }
    public NativeActionSession StartPlayerEndTurn(BattleSnapshot source)
    {
        var branch = source.Fork();
        if (!branch.Entities[battle].Fields.TryGetValue("flow/admitted", out var admitted) || !admitted.AsBoolean() || NativeBattleBoundary.Read(branch) != DecisionBoundary.Action)
            throw new InvalidOperationException("End-turn requires an admitted, ready player decision.");
        return StartCoroutine(source, NativeTurnPrograms.Prefix + "end-player", player, new[] { StateValue.Reference(player) }, domain: NativeCoroutineDomain.Unity);
    }
    public NativeActionSession StartNativeRound(BattleSnapshot source) => StartCoroutine(source, NativeTurnPrograms.Prefix + "round", battle, new[] { StateValue.Reference(battle) }, blocksDecision: false, domain: NativeCoroutineDomain.Unity);
}
