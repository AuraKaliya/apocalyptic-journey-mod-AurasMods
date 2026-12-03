using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeRuntimeData
{
    public const string Definition = "native:GameRuntimeData/v1";
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new Dictionary<string, RulePrimitive> {
        ["native.runtime.instance"] = (s, _) => s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields.TryGetValue("account/runtime", out var runtime)
            ? runtime : throw new NotSupportedException("Recapture the native account singleton identity before executing Getsave."),
        ["native.runtime.gain"] = (s, a) => {
            if (a[0].AsReference() == 0) throw new NullReferenceException();
            var runtime = s.Entities[a[0].AsReference()];
            if (runtime.Definition != Definition) throw new NotSupportedException("Unbound native account singleton identity.");
            return runtime.Fields["gain"]; }
    };
}
