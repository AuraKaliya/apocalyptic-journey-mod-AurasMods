using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeScalarPrimitives
{
    private static CultureInfo Culture(SnapshotBuilder state) => CultureInfo.GetCultureInfo(state.Entities.Values.Single(x => x.Kind == EntityKind.Adventure).Fields[NativeDifficultyPrograms.CultureField].AsText());
    public static IReadOnlyDictionary<string, RulePrimitive> All { get; } = new System.Collections.ObjectModel.ReadOnlyDictionary<string, RulePrimitive>(
        new Dictionary<string, RulePrimitive>(StringComparer.Ordinal)
        {
            ["native.scalar.text-to-int"] = (s, a) => { Count(a, 1); return StateValue.Int32(NativeCombatNumbers.TextToInt(NativeCilPrimitives.Text(a[0]), Culture(s))); },
            ["native.scalar.int-to-text"] = (s, a) => { Count(a, 1); return StateValue.Text(a[0].AsInt32().ToString(Culture(s))); },
            ["native.scalar.int-multiply"] = (_, a) => { Count(a, 2); return StateValue.Int32(unchecked(a[0].AsInt32() * a[1].AsInt32())); },
            ["native.scalar.actor-attack"] = (s,a) => ActorValue(s,a,"Attack",true),
            ["native.scalar.actor-defend"] = (s,a) => ActorValue(s,a,"Defend",false),
            ["native.scalar.vars-try-add"] = (s, a) =>
            {
                Count(a, 3); var entity = s.Entities[a[0].AsReference()]; var key = NativeCilPrimitives.Key(a[1]);
                var added = !NativeStringMaps.TryRead(s, entity.Id, key, out _); if (added) NativeCilPrimitives.Write(s, entity.Id, key, a[2]);
                return StateValue.Boolean(added);
            },
            ["native.scalar.vars-has"] = (s, a) => { Count(a, 2); return StateValue.Boolean(NativeStringMaps.TryRead(s, a[0].AsReference(), NativeCilPrimitives.Key(a[1]), out _)); },
            ["native.scalar.description-value"] = (s, a) =>
            {
                Count(a, 2); var index = a[1].AsText(); int.TryParse(index, NumberStyles.Integer, Culture(s), out var number);
                if (number == 0 && index != "0") return StateValue.Text("");
                var fields = s.Entities[a[0].AsReference()].Fields;
                return StateValue.Text(fields.TryGetValue("vars/DesVal" + index, out var value) ? Regex.Replace(value.AsText(), "<.*?>", "") : "0");
            },
            [NativeDescriptionRules.PrimitiveId] = NativeDescriptionRules.Apply,
            ["native.targets.select"] = (s, a) => { Count(a, 2); NativeTargetRules.Select(s, a[0].AsReference(), a[1].AsText()); return StateValue.Reference(NativeStatusLists.ObjectList(s,s.Entities[a[0].AsReference()].Fields["executor"].AsReference())); }
        }.Concat(NativeCilPrimitives.Bindings).Concat(NativeIntegerMaps.Bindings).Concat(NativeRuntimeData.Bindings).Concat(NativeActorPrimitives.Bindings).Concat(NativeLuaDispatch.Bindings).Concat(NativeStringMaps.Bindings).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));
    private static StateValue ActorValue(SnapshotBuilder state,IReadOnlyList<StateValue> arguments,string field,bool acceptsNull)
    {
        Count(arguments,1);var config=state.Entities[arguments[0].AsReference()];var executor=state.Entities[config.Fields["executor"].AsReference()];var self=executor.Fields["Self"].AsReference();
        if(self==0){if(acceptsNull)return StateValue.Text("0");throw new NativeRuleFaultException("Native def() dereferences a null Self.");}
        var unit=state.Entities[self];
        if((unit.Fields["unit/isEnemy"].AsBoolean()||unit.Fields["unit/isPartner"].AsBoolean())&&!unit.Fields["unit/destroyed"].AsBoolean())
            return StateValue.Text(unit.Fields["intent/"+field].AsInt32().ToString(Culture(state)));
        return StateValue.Text("0");
    }
    private static void Count(IReadOnlyList<StateValue> arguments, int expected)
    { if (arguments.Count != expected) throw new ArgumentException("Invalid native scalar argument count."); }
}
