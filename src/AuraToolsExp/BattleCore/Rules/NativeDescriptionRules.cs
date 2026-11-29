using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Exact AddDescription string overload, operating on captured mechanical fields.</summary>
public static class NativeDescriptionRules
{
    public const string PrimitiveId = "native.description.add-string";
    public static KeyValuePair<string, RulePrimitive> Primitive => new(PrimitiveId, Apply);
    public static StateValue? Apply(SnapshotBuilder state, IReadOnlyList<StateValue> arguments)
    {
        if (arguments.Count != 4) throw new ArgumentException("AddDescription needs config, index, type and value.");
        var config = state.Entities[arguments[0].AsReference()];
        var adventure = state.Entities.Values.Single(x => x.Kind == EntityKind.Adventure);
        var culture = CultureInfo.GetCultureInfo(adventure.Fields[NativeDifficultyPrograms.CultureField].AsText());
        var index = arguments[1].AsText();
        int.TryParse(index, NumberStyles.Integer, culture, out var parsedIndex);
        if (parsedIndex == 0 && index != "0") return null;
        var type = arguments[2].AsText(); var value = arguments[3].AsText();
        var battle = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle);
        var executor = state.Entities[config.Fields["executor"].AsReference()];
        var selfId = executor.Fields["Self"].AsReference(); var targetId = executor.Fields["Target"].AsReference();
        var self = selfId == 0 ? null : state.Entities[selfId];
        if (config.Fields["dataType"].AsText() == "EnemyCard" && self?.Definition == "native:Enemy")
        {
            var local = battle.Fields["localPlayer"].AsReference();
            if (local != 0) targetId = local;
        }
        var target = targetId == 0 ? null : state.Entities[targetId];
        var sourceId = config.Fields["definitionId"].AsText();
        int Int(string text) => NativeCombatNumbers.TextToInt(text, culture);
        string Text(int number) => number.ToString(culture);
        float Dynamic(StateEntity? entity, string key, float fallback) => entity != null && entity.Fields.TryGetValue("status/dynamic/" + key, out var number) ? number.AsFloat32() : fallback;
        bool NewMoon() => self != null && self.Fields["buffs"].AsReferences().Any(id => state.Entities[id].Fields["BuffId"].AsText() == "buff_newmoon");
        int Damage(int basis, bool trueDamage) => self == null ? basis : NativeCombatNumbers.Damage(basis, trueDamage, self.Definition == "native:FightPlayer",
            battle.Fields["temporaryAttributes/Strength"].AsInt32(), Dynamic(self, "PercentDamage", 1), Dynamic(self, "DefaultDamage", 0), Dynamic(self, "TruePercentDamage", 1));
        int Filter(int number)
        {
            if (target == null) return number;
            if (target.Fields.TryGetValue("status/damageFilter/" + sourceId, out var byId)) number = NativeCombatNumbers.Filter(number, byId.AsFloat32());
            // Native TrueDamage description also uses the Normal filter.
            if (target.Fields.TryGetValue("status/damageFilter/Normal", out var normal)) number = NativeCombatNumbers.Filter(number, normal.AsFloat32());
            return number;
        }
        int Received(int number) => target == null ? number : Math.Max(0, NativeCombatNumbers.Received(number, Dynamic(target, "AttackedDefaultDamage", 0), Dynamic(target, "AttackedPercentDamage", 1)));
        string Color(string text, string color = "white") => "<color=" + color + ">" + text + "</color>";
        if ((type == "Damage" || type == "MultiDamage") && NewMoon()) type = type == "Damage" ? "TrueDamage" : "MulTrueDamage";
        switch (type)
        {
            case "Damage":
                var basis = Damage(Int(value), false); value = Text(basis);
                if (target != null)
                {
                    var final = Received(Filter(basis)); var delta = unchecked(final - basis);
                    value = Color(Text(final), delta > 0 ? "green" : delta == 0 ? "white" : "red");
                }
                break;
            case "TrueDamage": value = Text(Filter(Damage(Int(value), true))); break;
            case "MultiDamage": case "MulTrueDamage":
                var parts = value.Split('*');
                var first = Damage(Int(parts[0]), type == "MulTrueDamage");
                if (target != null) first = Received(Filter(first));
                value = Text(first) + "*" + parts[1]; break;
            case "Defence":
                value = Text(self == null ? Int(value) : NativeCombatNumbers.Defence(Int(value), self.Definition == "native:FightPlayer",
                    battle.Fields["temporaryAttributes/Perceive"].AsInt32(), Dynamic(self, "DefendPercent", 1),
                    battle.Fields["debug/playerDefendGainMultiplier"].AsFloat32(), culture)); break;
            case "Hp": case "Heal": value = Color(Text(self == null ? Int(value) : NativeCombatNumbers.UncheckedInt((double)(float)Int(value) * Dynamic(self, "HealMultiplier", 1)))); break;
            case "Power": case "Draw": case "Money": case "Buff": case "Value": value = Color(Text(Int(value))); break;
            case "Percent":
                // Culture-specific percent formatting needs a captured Mono number
                // format profile; the lowerer excludes this case until it is supplied.
                throw new NotSupportedException("Native percent-format profile is not bound.");
        }
        state.Entities[config.Id] = config.WithField("vars/DesVal" + index, StateValue.Text(value));
        return null;
    }
}
