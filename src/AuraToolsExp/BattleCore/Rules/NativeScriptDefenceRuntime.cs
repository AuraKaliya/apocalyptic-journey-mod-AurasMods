using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeScriptDefenceRuntime
{
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind(Func<SnapshotBuilder, INativeScriptCombatEffects> host) => new[] {
        "targets", "valid", "nonnull", "arguments", "payload", "route", "eclipsed", "amount", "heal-amount", "applicable"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.script-defence." + key, (s, a) => Apply(s, key, a, host)));
    private static StateValue? Apply(SnapshotBuilder s, string op, IReadOnlyList<StateValue> a, Func<SnapshotBuilder, INativeScriptCombatEffects> host)
    {
        var battle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var role = s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        var culture = CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText());
        long Target() => s.Entities[a[0].AsReference()].Fields["status"].AsReference();
        bool Valid(long id) => id != 0 && !s.Entities[id].Fields["status/isNull"].AsBoolean();
        long Buff(long target) => s.Entities[target].Fields["buffs"].AsReferences().FirstOrDefault(id => s.Entities[id].Fields["BuffId"].AsText() == "buff_eclipsedmoon");
        float Dynamic(long id, string key, float fallback) => s.Entities[id].Fields.TryGetValue("status/dynamic/" + key, out var value) ? value.AsFloat32() : fallback;
        switch (op)
        {
            case "targets": return StateValue.References(NativeStatusLists.Read(s, NativeStatusLists.ObjectList(s, a[0].AsReference())).Where(Valid));
            case "valid": return StateValue.Boolean(Valid(a[0].AsReference()));
            case "nonnull": return StateValue.Boolean(a[0].AsReference() != 0);
            case "arguments":
                var argsId = CilHeap.Next(s); s.Entities[argsId] = new StateEntity(argsId, EntityKind.StateBlock, "native:ScriptArguments", 0, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["0"] = a[0], ["length"] = StateValue.Int32(1) }); return StateValue.Reference(argsId);
            case "payload": return StateValue.Reference(EventPayloadState.Allocate(s, new RuleEventPayload("ScriptExecuteData", new[] { "ScriptExecuteData", "ISourceData", "System.ValueType", "System.Object" },
                new Dictionary<string, StateValue> { ["MethodName"] = StateValue.Text("ChangeDefence"), ["Executor"] = a[0], ["Arguments"] = a[1] })));
            case "route":
                var text = NativeCilPrimitives.Text(a[1]) ?? throw new NullReferenceException(); return StateValue.Boolean(host(s).TrySendOnline(a[0].AsReference(), "ChangeDefence", new[] { text }));
            case "eclipsed": return StateValue.Boolean(Buff(Target()) != 0);
            case "heal-amount":
                var eclipsed = Buff(Target()); var rate = (float)(.5d + (double)(float)s.Entities[eclipsed].Fields["level"].AsInt32() * .05f);
                return StateValue.Int32(NativeCombatNumbers.UncheckedInt(Math.Ceiling((float)((double)(float)NativeCombatNumbers.TextToInt(NativeCilPrimitives.Text(a[1]), culture) * rate))));
            case "applicable": return StateValue.Boolean(s.Entities[Target()].Fields["unit/isOtherObj"].AsBoolean() || s.Entities[Target()].Fields["unit/isFightPlayer"].AsBoolean());
            case "amount":
                var target = Target(); var amount = NativeCombatNumbers.TextToInt(NativeCilPrimitives.Text(a[1]), culture); var shield = s.Entities[target].Fields["status/defend"].AsInt32();
                if (s.Entities[target].Fields["unit/isOtherObj"].AsBoolean()) amount = NativeCombatNumbers.UncheckedInt((double)(float)amount * Dynamic(target, "DefendPercent", 1));
                else if (amount > 0)
                {
                    var self = s.Entities[a[0].AsReference()].Fields["Self"].AsReference(); if (self == 0) throw new NullReferenceException();
                    amount = NativeCombatNumbers.Defence(amount, s.Entities[self].Fields["unit/isFightPlayer"].AsBoolean(), battle.Fields["temporaryAttributes/Perceive"].AsInt32(), Dynamic(self, "DefendPercent", 1), battle.Fields["debug/playerDefendGainMultiplier"].AsFloat32(), culture);
                }
                return StateValue.Int32(unchecked(shield + amount));
            default: throw new NotSupportedException(op);
        }
    }
}
