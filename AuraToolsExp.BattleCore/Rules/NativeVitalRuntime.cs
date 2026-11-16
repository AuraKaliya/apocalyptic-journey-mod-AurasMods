using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Atomic property operations; gameplay and property callbacks belong to NativeVitalPrograms.</summary>
public static class NativeVitalRuntime
{
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind(Func<SnapshotBuilder, INativeVitalEffects> effects) => new[] {
        "defend", "greater", "positive", "local", "positive-local-hp", "role", "player", "command", "event", "overflow-defence", "overflow-payload", "clamp-hp-command", "update-status",
        "heal-valid", "heal-amount", "heal-adjust", "heal-payload", "heal-effect", "heal-wire", "heal-popup", "heal-ui"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.vital." + key, (s, a) => Apply(s, key, a, effects)));
    private static StateValue? Apply(SnapshotBuilder s, string op, IReadOnlyList<StateValue> a, Func<SnapshotBuilder, INativeVitalEffects> effects)
    {
        var battle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var role = s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        StateEntity Owner() => s.Entities[a[0].AsReference()];
        float Dynamic(string name, float fallback) => Owner().Fields.TryGetValue("status/dynamic/" + name, out var v) ? v.AsFloat32() : fallback;
        switch (op)
        {
            case "heal-valid": return StateValue.Boolean(!Owner().Fields["status/isNull"].AsBoolean() && Owner().Fields["status/hasStatusBar"].AsBoolean());
            case "heal-amount":
                _ = effects(s).DamageType(a[2].AsText()); return StateValue.Int32(NativeCombatNumbers.UncheckedInt((double)(float)a[1].AsInt32() * Dynamic("HealMultiplier", 1)));
            case "heal-adjust": return StateValue.Int32(Owner().Fields["unit/isFightPlayer"].AsBoolean()
                ? NativeCombatNumbers.UncheckedInt(Math.Round((float)((double)(float)a[1].AsInt32() * battle.Fields["debug/playerHealMultiplier"].AsFloat32()), MidpointRounding.ToEven)) : a[1].AsInt32());
            case "heal-payload": return StateValue.Reference(EventPayloadState.Allocate(s, new RuleEventPayload("HealData", new[] { "HealData", "ISourceData", "System.ValueType", "System.Object" },
                new Dictionary<string, StateValue> { ["val"] = StateValue.Text(a[1].AsInt32().ToString(CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText()))), ["Id"] = Owner().Fields["unit/InstanceId"] })));
            case "heal-effect":
                var config = s.Entities[Owner().Fields["status/mirrorConfig"].AsReference()]; var executor = config.Fields["executor"].AsReference();
                var self = s.Entities[executor].Fields["Self"].AsReference(); var targets = NativeStatusLists.Read(s, NativeStatusLists.ObjectList(s, executor));
                effects(s).Enqueue("Effect", self, new Dictionary<string, StateValue> { ["name"] = StateValue.Text("heal"), ["self"] = StateValue.Reference(self), ["targets"] = StateValue.References(targets) });
                NativeEffectRules.Play(s, self, targets, "heal"); return null;
            case "heal-wire": case "heal-popup":
                effects(s).Enqueue(op == "heal-wire" ? "DamageTextWire" : "DamagePopup", Owner().Id, new Dictionary<string, StateValue> {
                    ["hit"] = a[1], ["originalVal"] = a[1], ["from/isNull"] = StateValue.Boolean(true), ["to"] = Owner().Fields["unit/InstanceId"], ["damageType"] = a[2],
                    ["x"] = Owner().Fields["presentation/statusBar/x"], ["y"] = Owner().Fields["presentation/statusBar/y"] }); return null;
            case "heal-ui": return StateValue.Boolean(battle.Fields["ui/present"].AsBoolean() && battle.Fields["fight/fightType"].AsInt64() != 8 && !Owner().Fields["status/isNull"].AsBoolean() && Owner().Fields["status/hasStatusBar"].AsBoolean());
            case "greater": return StateValue.Boolean(a[0].AsInt32() > a[1].AsInt32());
            case "positive": return StateValue.Int32(Math.Max(0, a[0].AsInt32()));
            case "local": return Owner().Fields["unit/isFightPlayer"];
            case "positive-local-hp": return StateValue.Boolean(Owner().Fields["unit/isFightPlayer"].AsBoolean() && Owner().Fields["status/maxHp"].AsInt32() > 0);
            case "role":
                
                return StateValue.Reference(role.Id);
            case "player": return battle.Fields["fight/fightType"].AsInt64()==0?StateValue.Reference(0):battle.Fields["localPlayer"];
            case "defend": new NativeVitalRules(s, effects(s)).SetDefend(a[0].AsReference(), a[1].AsInt32()); return null;
            case "command":
                if (!Owner().Fields["status/destroyed"].AsBoolean() && !Owner().Fields["status/IsApplyingAuthoritativeStatus"].AsBoolean())
                    effects(s).Enqueue(a[1].AsText(), Owner().Id, new Dictionary<string, StateValue> { ["value"] = a[2] }); return null;
            case "event": return StateValue.Text(a[1].AsText() + Owner().Fields["unit/InstanceId"].AsText());
            case "overflow-defence":
                var rate = Owner().Fields["status/dynamic/ConversionRate"].AsFloat32(); if (rate <= 0) return null;
                var amount = NativeCombatNumbers.UncheckedInt((double)(float)unchecked(a[1].AsInt32() - Owner().Fields["status/maxHp"].AsInt32()) * rate);
                var shield = NativeCombatNumbers.Defence(amount, Owner().Fields["unit/isFightPlayer"].AsBoolean(), battle.Fields["temporaryAttributes/Perceive"].AsInt32(), Dynamic("DefendPercent", 1), battle.Fields["debug/playerDefendGainMultiplier"].AsFloat32(), CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText()));
                new NativeVitalRules(s, effects(s)).SetDefend(Owner().Id, unchecked(Owner().Fields["status/defend"].AsInt32() + shield)); return null;
            case "overflow-payload":
                return StateValue.Reference(EventPayloadState.Allocate(s, new RuleEventPayload("OutHealData", new[] { "OutHealData", "ISourceData", "System.ValueType", "System.Object" },
                    new Dictionary<string, StateValue> { ["val"] = StateValue.Text(unchecked(a[1].AsInt32() - Owner().Fields["status/maxHp"].AsInt32()).ToString(CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText()))), ["Id"] = Owner().Fields["unit/InstanceId"] })));
            case "clamp-hp-command": return StateValue.Int32(Math.Max(a[1].AsInt32(), unchecked(-Owner().Fields["status/maxHp"].AsInt32())));
            case "update-status": effects(s).UpdateStatus(Owner().Id); return null;
            default: throw new NotSupportedException(op);
        }
    }
}
