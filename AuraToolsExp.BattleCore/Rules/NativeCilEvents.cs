using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>ScriptExecutor.AddEvent's ForEachObjectNative registration contract; dispatch is owned by the event scheduler.</summary>
public static class NativeCilEvents
{
    public static long Wrap(SnapshotBuilder state, long callback, int disposal)
    {
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Closure", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["type"] = StateValue.Text(disposal == 1 ? "ScriptExecutor+<>c__DisplayClass39_0" : "ScriptExecutor+<>c__DisplayClass38_0"), ["script"] = StateValue.Reference(callback) });
        return CilHeap.CreateDelegate(state, NativeBuffPrograms.All.Single(p => p.Id == NativeBuffPrograms.Prefix + "forward-event"), id, 0);
    }
    public static void Register(SnapshotBuilder state, IReadOnlyList<StateValue> args, int disposal, Action<string, long, long, int> register, bool typed = false)
    {
        if (args.Count != 3) throw new ArgumentException("Invalid native event registration arguments.");
        var executor = args[0].AsReference(); var callback = args[2].AsReference();
        if (callback != 0 && (state.Entities[callback].Definition != "cil:delegate/v1" || state.Entities[callback].Fields["arity"].AsInt32() != (typed ? 1 : 0)))
            throw new NotSupportedException("Event callback must have its frozen native payload signature.");
        void Register(long target)
        {
            if (target == 0) throw new NullReferenceException();
            var name = string.Concat(NativeCilPrimitives.Text(args[1]), state.Entities[target].Fields["unit/InstanceId"].AsText());
            register(name, executor, typed ? callback : Wrap(state, callback, disposal), disposal);
        }
        var current = state.Entities[executor].Fields["status"].AsReference();
        if (current != 0) { Register(current); return; }
        var self = state.Entities[executor].Fields["Self"].AsReference();
        if (self == 0 || state.Entities[self].Fields["status/isNull"].AsBoolean()) return;
        var targets = state.Entities[NativeStatusLists.ObjectList(state, executor)].Fields["items"].AsReferences()
            .Where(id => id != 0 && !state.Entities[id].Fields["status/isNull"].AsBoolean()).ToArray();
        try
        {
            foreach (var target in targets)
            { state.Entities[executor] = state.Entities[executor].WithField("status", StateValue.Reference(target)); Register(target); }
        }
        finally { state.Entities[executor] = state.Entities[executor].WithField("status", StateValue.Reference(0)); }
    }
}
