using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

internal static class NativeCapturedCallbacks
{
    internal static bool IsPassiveRouter(SnapshotBuilder state, StateEntity callback)
    {
        if (callback.Definition != "native:Delegate" || callback.Fields["assembly"].AsText() != "Aura.Shared" ||
            callback.Fields.ContainsKey("invocation")) return false;
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (!battle.Fields.TryGetValue("action/routerAssembly", out var hash) ||
            hash.AsText() != "6c765ccb7a125ae205942e40db5624f87cbeab8ff17493667643c470cb0e966b") return false;
        var subscriberField = callback.Fields["method"].AsText() switch
        {
            "AuraShared.Core.AuraCardActionTransactionRouter.OnNativeStarted" or "AuraShared.Core.AuraCardActionTransactionRouter.OnCommitted"
                => "action/routerGameplaySubscribers",
            // The pinned router only dispatches its PlayerRoundStarting subscribers.
            "AuraShared.Core.AuraBattleLifecycleRouter.OnPlayerRoundStarting" when callback.Fields["static"].AsBoolean()
                => "lifecycle/playerRoundStartingSubscribers",
            _ => null
        };
        return subscriberField != null && battle.Fields.TryGetValue(subscriberField, out var count) && count.AsInt32() == 0;
    }
    internal static void Import(SnapshotBuilder state, long id, IReadOnlyDictionary<string, RuleProgram> programs)
    {
        var callback = state.Entities[id];
        if(callback.Fields.TryGetValue("recipe",out var recipe)&&recipe.AsText()=="instant-use/v2")
        {
            var expectedInstant=NativeComplexCardPrograms.All.Single(p=>p.Id==NativeComplexCardPrograms.Prefix+"instant-execute");if(!programs.TryGetValue(expectedInstant.Id,out var frozen)||frozen.Fingerprint!=expectedInstant.Fingerprint)throw new NotSupportedException("Instant callback recipe changed.");
            state.Entities[id]=new StateEntity(id,EntityKind.StateBlock,"cil:delegate/v1",0,StateLifetime.Instance,new Dictionary<string,StateValue>{["program"]=StateValue.Symbol(frozen.Id),["fingerprint"]=StateValue.Text(frozen.Fingerprint),["target"]=callback.Fields["recipeContext"],["arity"]=StateValue.Int32(0)});return;
        }
        if (callback.Fields["assembly"].AsText() == "AllScripts" && !callback.Fields.ContainsKey("invocation") && callback.Fields["method"].AsText() == "AllScripts.AllScripts+blessing_43_FightScript+<>c.<Execute>b__0_0")
        {
            var blessingProgram = NativeSkillEffectsPrograms.Framework.Single(p => p.Id == NativeSkillEffectsPrograms.Prefix + "blessing-win-money");
            if (!programs.TryGetValue(blessingProgram.Id, out var targetProgram) || targetProgram.Fingerprint != blessingProgram.Fingerprint) throw new NotSupportedException("The frozen blessing callback is absent.");
            state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "cil:delegate/v1", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
                ["program"] = StateValue.Symbol(blessingProgram.Id), ["fingerprint"] = StateValue.Text(blessingProgram.Fingerprint), ["target"] = StateValue.Reference(0), ["arity"] = StateValue.Int32(0) }); return;
        }
        if (callback.Fields["assembly"].AsText() == "AllScripts") { CilCapturedHeap.ImportDelegate(state, id, programs.Values.ToArray()); return; }
        if (callback.Fields["assembly"].AsText() != "Witch" || callback.Fields.ContainsKey("invocation") || callback.Fields["static"].AsBoolean())
            throw new NotSupportedException("Unbound captured callback: " + callback.Fields["method"].AsText());
        var method = callback.Fields["method"].AsText();
        var operation = method switch {
            "BuffItem.<BuffProcess>b__23_0" => "cleanup", "BuffItem.EffectAnimation" => "animation",
            "ScriptExecutor+<>c__DisplayClass38_0.<AddEvent>b__0" => "forward-event",
            "ScriptExecutor+<>c__DisplayClass39_0.<AddTempEvent>b__0" => "forward-event",
            _ => throw new NotSupportedException("Unbound native callback method: " + method)
        };
        var target = callback.Fields["target"].AsReference();
        if (operation == "forward-event")
        {
            if (target == 0 || state.Entities[target].Definition != "native:Closure" || state.Entities[target].Fields.Count != 2 ||
                state.Entities[target].Fields["type"].AsText() != (method.Contains("AddTempEvent") ? "ScriptExecutor+<>c__DisplayClass39_0" : "ScriptExecutor+<>c__DisplayClass38_0") || !state.Entities[target].Fields.ContainsKey("script"))
                throw new NotSupportedException("Native event forwarding closure layout changed.");
            var closure = state.Entities[target]; state.Entities[target] = new StateEntity(closure.Id, closure.Kind, closure.Definition, 0, closure.Lifetime, closure.Fields);
        }
        else if (target == 0 || state.Entities[target].Kind != EntityKind.Buff || state.Entities[target].Definition != "native:BuffItem")
            throw new NotSupportedException("BUFF callback receiver is not captured.");
        var expected = NativeBuffPrograms.All.Single(p => p.Id == NativeBuffPrograms.Prefix + operation);
        if (!programs.TryGetValue(expected.Id, out var program) || program.Fingerprint != expected.Fingerprint) throw new NotSupportedException("BUFF framework callback program is absent or changed.");
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "cil:delegate/v1", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["program"] = StateValue.Symbol(program.Id), ["fingerprint"] = StateValue.Text(program.Fingerprint), ["target"] = StateValue.Reference(target), ["arity"] = StateValue.Int32(0) });
    }
}
