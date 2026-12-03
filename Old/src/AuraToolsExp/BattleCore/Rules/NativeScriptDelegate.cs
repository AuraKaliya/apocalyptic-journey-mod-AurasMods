using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>The single cached Action&lt;ScriptExecutor&gt; representation used by native content constructors.</summary>
public static class NativeScriptDelegate
{
    public const string Signature = "System.Action`1[[ScriptExecutor, Witch, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null]]";
    public static long GetOrCreate(SnapshotBuilder state, string method)
    {
        if (!method.StartsWith("AllScripts.AllScripts+", StringComparison.Ordinal) || !method.EndsWith(".Execute", StringComparison.Ordinal))
            throw new NotSupportedException("Unknown native static script identity.");
        var existing = state.Entities.Values.FirstOrDefault(e => e.Definition == "native:Delegate" && e.Fields["static"].AsBoolean() &&
            e.Fields["assembly"].AsText() == "AllScripts" && e.Fields["method"].AsText() == method && !e.Fields.ContainsKey("invocation") && !e.Fields.ContainsKey("target"));
        if (existing != null) return existing.Id;
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Delegate", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["method"] = StateValue.Text(method), ["assembly"] = StateValue.Text("AllScripts"), ["static"] = StateValue.Boolean(true),
            ["delegateType"] = StateValue.Text(Signature), ["noOp"] = StateValue.Boolean(false) });
        return id;
    }
}
