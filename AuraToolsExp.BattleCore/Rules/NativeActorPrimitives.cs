using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeActorPrimitives
{
    public static bool IsNull(SnapshotBuilder state, long id) => id == 0 ||
        state.Entities[id].Fields.TryGetValue("unit/destroyed", out var unit) && unit.AsBoolean() ||
        state.Entities[id].Fields.TryGetValue("destroyed", out var view) && view.AsBoolean();
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings =>
        new[] { "enemy", "partner", "get-Attack", "set-Attack", "get-Defend", "set-Defend", "get-ActionCount", "set-ActionCount", "get-MaxActionCount", "set-MaxActionCount" }
            .Select(name => new KeyValuePair<string, RulePrimitive>("native.actor." + name, (s, a) => {
                var id = a[name == "enemy" || name == "partner" ? 1 : 0].AsReference();
                if (id == 0) throw new NullReferenceException();
                var actor = s.Entities[id];
                if (name == "enemy" || name == "partner") return StateValue.Reference(actor.Fields["unit/is" + (name == "enemy" ? "Enemy" : "Partner")].AsBoolean() ? id : 0);
                if (!actor.Fields["unit/isOtherObj"].AsBoolean()) throw new NotSupportedException("Actor statistics require a native OtherObj.");
                var field = "intent/" + name.Substring(4);
                if (name.StartsWith("get-", StringComparison.Ordinal)) return actor.Fields[field];
                s.Entities[id] = actor.WithField(field, StateValue.Int32(a[1].AsInt32())); return null;
            }));
}
