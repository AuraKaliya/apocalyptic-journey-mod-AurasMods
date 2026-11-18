using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public interface INativeHitFeedback { void AfterDamage(long owner, int damage, bool ignoreDefend, string source); }

public static class NativeHitRuntime
{
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind(Func<SnapshotBuilder, INativeVitalEffects> effects) => new[] {
        "plan", "cap", "hurt-payload", "post-hp", "popup", "finish", "revive-ready", "consume-revive"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.hit." + key, (s, a) => Apply(s, key, a, effects)));
    private static StateValue? Apply(SnapshotBuilder s, string op, IReadOnlyList<StateValue> a, Func<SnapshotBuilder, INativeVitalEffects> effects)
    {
        var battle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var role = s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        var culture = CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText());
        var ownerId = op == "plan" ? a[0].AsReference() : s.Entities[a[0].AsReference()].Fields["owner"].AsReference();
        if (ownerId == 0) throw new NullReferenceException();
        StateEntity Owner() => s.Entities[ownerId];
        float Dynamic(string key, float fallback) => Owner().Fields.TryGetValue("status/dynamic/" + key, out var value) ? value.AsFloat32() : fallback;
        if (op == "plan")
        {
            var dataId = NativeCilPrimitives.Text(a[3]); var fromId = NativeCilPrimitives.Text(a[4]); var damageType = NativeCilPrimitives.Text(a[2]);
            if (!Owner().Fields["status/destroyed"].AsBoolean() && Owner().Fields["unit/isFightPlayer"].AsBoolean() && !string.IsNullOrWhiteSpace(dataId))
                s.Entities[ownerId] = Owner().WithField("status/dynamic/AchievementDeathSource", StateValue.Float32(dataId == "luckycard_4" ? 1 : dataId is "buff_Lilith's Pact" or "buff_Lilith_s_Pact" or "blood_8" ? 2 : 0));
            var from = fromId != null && battle.Fields.TryGetValue("status/" + fromId, out var source) ? source.AsReference() : 0;
            var roster = battle.Fields["roster/players"].AsReferences();
            var revive = Owner().Fields["status/_state"].AsInt64() == 2 && role.Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix + "TombUse", out var tomb) && bool.TryParse(tomb.AsText(), out var enabled) && enabled &&
                battle.Fields["fight/fightType"].AsInt64() == 3 && Owner().Fields["status/firstDeadReviveMarked"].AsBoolean() && !Owner().Fields["status/firstDeadReviveConsumed"].AsBoolean() && roster.Contains(ownerId) && roster.Contains(from);
            if (Owner().Fields["status/_state"].AsInt64() == 2 && !revive) return StateValue.Reference(0);
            if (Owner().Fields["status/isNull"].AsBoolean() || !Owner().Fields["status/hasStatusBar"].AsBoolean() || from == 0 || s.Entities[from].Fields["status/destroyed"].AsBoolean()) return StateValue.Reference(0);
            if (dataId == null || damageType == null) throw new ArgumentNullException("key");
            var original = a[1].AsInt32();
            if (Owner().Fields.TryGetValue("status/damageFilter/" + dataId, out var byId)) original = NativeCombatNumbers.Filter(original, byId.AsFloat32());
            if (Owner().Fields.TryGetValue("status/damageFilter/" + damageType, out var byType)) original = NativeCombatNumbers.Filter(original, byType.AsFloat32());
            if (original <= 0 || battle.Fields["fight/fightType"].AsInt64() == 0) return StateValue.Reference(0);
            var type = effects(s).DamageType(damageType); var amount = type.IgnoreDefend ? a[1].AsInt32() : NativeCombatNumbers.Received(a[1].AsInt32(), Dynamic("AttackedDefaultDamage", 0), Dynamic("AttackedPercentDamage", 1));
            if (amount < 0) return StateValue.Reference(0);
            if (battle.Fields.ContainsKey("achievement/noCardUsedThisFight"))
            {
                if (amount >= 2000) NativeBattleEnvironment.UpdateNativeAchievement(s, role.Id, "damage_2000", 2000, 2000);
                var maximum = Owner().Fields["status/maxHp"].AsInt32();
                if (Owner().Fields["unit/isEnemy"].AsBoolean() && Owner().Fields["status/curHp"].AsInt32() >= maximum && amount > maximum)
                    NativeBattleEnvironment.UpdateNativeAchievement(s, role.Id, "one_hit_kill", 1, 1);
            }
            var id = CilHeap.Next(s); s.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "aura:hit-context/v1", 0, StateLifetime.Continuation, new Dictionary<string, StateValue> {
                ["owner"] = a[0], ["from"] = StateValue.Reference(from), ["fromId"] = a[4], ["fromDataId"] = a[3], ["type"] = a[2], ["original"] = StateValue.Int32(original),
                ["amount"] = StateValue.Int32(amount), ["reviveHeal"] = StateValue.Boolean(revive), ["ignoreDefend"] = StateValue.Boolean(type.IgnoreDefend), ["oldShield"] = Owner().Fields["status/defend"], ["oldHp"] = Owner().Fields["status/curHp"],
                ["x"] = Owner().Fields["presentation/statusBar/x"], ["y"] = Owner().Fields["presentation/statusBar/y"], ["popUpType"] = StateValue.Text(type.PopUpType),
                ["defended"] = StateValue.Boolean(!type.IgnoreDefend && amount > 0 && Owner().Fields["status/defend"].AsInt32() >= amount) }); return StateValue.Reference(id);
        }
        var plan = s.Entities[a[0].AsReference()]; var fields = plan.Fields;
        switch (op)
        {
            case "cap":
                var damage = a[1].AsInt32(); var cap = Owner().Fields["status/dynamic/MaxChangeHp"].AsFloat32();
                if (cap < 1f)
                {
                    var used = Owner().Fields["status/dynamic/thisHP"].AsFloat32(); var maximum = (double)(float)Owner().Fields["status/maxHp"].AsInt32() * cap;
                    if ((double)used + (float)damage > maximum) damage = NativeCombatNumbers.UncheckedInt(maximum - used);
                    new NativeVitalRules(s, effects(s)).AddDynamic(ownerId, "thisHP", damage);
                }
                return StateValue.Int32(damage);
            case "post-hp":
                if (effects(s) is INativeHitFeedback feedback) feedback.AfterDamage(ownerId, a[1].AsInt32(), fields["ignoreDefend"].AsBoolean(), fields["fromDataId"].AsText());
                else if (Owner().Fields["unit/isFightPlayer"].AsBoolean() && Owner().Fields["status/maxHp"].AsInt32() > 0 && (float)a[1].AsInt32() >= Owner().Fields["status/maxHp"].AsInt32() * .3f ||
                    Owner().Fields["status/curHp"].AsInt32() <= 0 && fields["ignoreDefend"].AsBoolean() && fields["fromDataId"].AsText() is "luckycard_4" or "relic_5" or "relic_28" or "relic_52")
                    throw new NotSupportedException("The owning hit host must bind narration and account progress effects.");
                return null;
            case "revive-ready": return StateValue.Boolean(Owner().Fields["status/curHp"].AsInt32() >= Owner().Fields["status/maxHp"].AsInt32());
            case "consume-revive": s.Entities[ownerId] = Owner().WithField("status/firstDeadReviveMarked", StateValue.Boolean(false)).WithField("status/firstDeadReviveConsumed", StateValue.Boolean(true)); return null;
            case "hurt-payload": return StateValue.Reference(EventPayloadState.Allocate(s, new RuleEventPayload("HurtData", new[] { "HurtData", "ISourceData", "System.ValueType", "System.Object" },
                new Dictionary<string, StateValue> { ["damageType"] = fields["type"], ["val"] = StateValue.Text(a[1].AsInt32().ToString(culture)), ["sourceId"] = s.Entities[fields["from"].AsReference()].Fields["unit/InstanceId"], ["fromDataId"] = fields["fromDataId"] })));
            case "popup":
                if (battle.Fields["ui/present"].AsBoolean() && battle.Fields["fight/fightType"].AsInt64() != 8)
                    effects(s).Enqueue("DamagePopup", ownerId, Popup(fields, a[1], Owner().Fields["unit/InstanceId"])); return null;
            case "finish":
                if (fields["from"].AsReference() != ownerId)
                {
                    var defended = fields["defended"].AsBoolean() && Owner().Fields["status/curHp"].AsInt32() == fields["oldHp"].AsInt32() && Owner().Fields["status/defend"].AsInt32() < fields["oldShield"].AsInt32();
                    if (Owner().Fields["status/hasPendingHitReaction"].AsBoolean()) defended &= Owner().Fields["status/pendingHitReactionFullyDefended"].AsBoolean();
                    s.Entities[ownerId] = Owner().WithField("status/hasPendingHitReaction", StateValue.Boolean(true)).WithField("status/pendingHitReactionFullyDefended", StateValue.Boolean(defended));
                }
                effects(s).Enqueue("DamageTextWire", ownerId, Popup(fields, a[1], Owner().Fields["unit/InstanceId"])); effects(s).ScheduleAfterHit(ownerId); return null;
            default: throw new NotSupportedException(op);
        }
    }
    private static IReadOnlyDictionary<string, StateValue> Popup(IReadOnlyDictionary<string, StateValue> fields, StateValue result, StateValue target) => new Dictionary<string, StateValue> {
        ["hit"] = result, ["originalVal"] = fields["original"], ["from"] = fields["fromId"], ["to"] = target, ["x"] = fields["x"], ["y"] = fields["y"], ["damageType"] = fields["type"], ["popUpType"] = fields["popUpType"]
    };
}
