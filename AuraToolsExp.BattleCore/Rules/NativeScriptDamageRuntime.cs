using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeScriptDamageRuntime
{
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind(Func<SnapshotBuilder, INativeScriptCombatEffects> host) => new[] {
        "objects", "more", "at", "target", "self", "damage-type", "amount", "data-id", "unit-id", "number", "route", "true-payload", "attack-done"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.script-damage." + key, (s, a) => Apply(s, key, a, host)));
    private static StateValue? Apply(SnapshotBuilder s, string op, IReadOnlyList<StateValue> a, Func<SnapshotBuilder, INativeScriptCombatEffects> host)
    {
        var battle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var role = s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        var culture = CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText());
        long Ref(long id, string key) => s.Entities[id].Fields[key].AsReference();
        string Unit(long id) => id == 0 ? throw new NullReferenceException() : s.Entities[id].Fields["unit/InstanceId"].AsText();
        string Data(long executor) => s.Entities[Ref(executor, "config")].Fields["definitionId"].AsText();
        float Dynamic(long id, string key, float fallback) => s.Entities[id].Fields.TryGetValue("status/dynamic/" + key, out var value) ? value.AsFloat32() : fallback;
        switch (op)
        {
            case "objects": return StateValue.References(NativeStatusLists.Read(s, NativeStatusLists.ObjectList(s, a[0].AsReference())));
            case "more": return StateValue.Boolean(a[1].AsInt32() < a[0].AsReferences().Count);
            case "at": return StateValue.Reference(a[0].AsReferences()[a[1].AsInt32()]);
            case "target": if (a[0].AsReference() == 0) throw new NullReferenceException(); _ = s.Entities[a[0].AsReference()].Fields["status/curHp"].AsInt32(); return null;
            case "self": var self = Ref(a[0].AsReference(), "Self"); if (self == 0) throw new NullReferenceException(); return StateValue.Reference(self);
            case "data-id": return StateValue.Text(Data(a[0].AsReference()));
            case "unit-id": return StateValue.Text(Unit(a[0].AsReference()));
            case "number": return StateValue.Int32(NativeCombatNumbers.TextToInt(NativeCilPrimitives.Text(a[0]), culture));
            case "damage-type":
                var source = Ref(a[0].AsReference(), "Self");
                return source != 0 && NativeCilPrimitives.Text(a[1]) != "Dot" && s.Entities[source].Fields["buffs"].AsReferences().Any(id => s.Entities[id].Fields["BuffId"].AsText() == "buff_newmoon") ? StateValue.Text("True") : a[1];
            case "amount":
                var type = NativeCilPrimitives.Text(a[2]); if (type == "Dot") return a[1];
                var actor = Ref(a[0].AsReference(), "Self"); if (actor == 0) throw new NullReferenceException();
                return StateValue.Text(NativeCombatNumbers.Damage(NativeCombatNumbers.TextToInt(NativeCilPrimitives.Text(a[1]), culture), type == "True", s.Entities[actor].Fields["unit/isFightPlayer"].AsBoolean(),
                    battle.Fields["temporaryAttributes/Strength"].AsInt32(), Dynamic(actor, "PercentDamage", 1), Dynamic(actor, "DefaultDamage", 0), Dynamic(actor, "TruePercentDamage", 1)).ToString(culture));
            case "route": return StateValue.Boolean(host(s).TrySendOnline(a[0].AsReference(), "OnlineDamage", new[] { NativeCilPrimitives.Text(a[1])!, a[2].AsText(), a[3].AsText(), NativeCilPrimitives.Text(a[4])! }));
            case "true-payload": return StateValue.Reference(EventPayloadState.Allocate(s, new RuleEventPayload("TrueData", new[] { "TrueData", "ISourceData", "System.ValueType", "System.Object" }, new Dictionary<string, StateValue> {
                ["ToId"] = StateValue.Text(Unit(a[1].AsReference())), ["Value"] = a[2], ["fromId"] = StateValue.Text(Unit(Ref(a[0].AsReference(), "Self"))), ["fromDataId"] = StateValue.Text(Data(a[0].AsReference())) })));
            case "attack-done": return StateValue.Boolean(NativeCilPrimitives.Text(a[0]) is not ("True" or "Dot"));
            default: throw new NotSupportedException(op);
        }
    }
}
