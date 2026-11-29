using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeCilPrimitives
{
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new Dictionary<string, RulePrimitive>(StringComparer.Ordinal)
    {
        ["native.cil.self"] = (s, a) => Executor(s, a).Fields["Self"],
        ["native.cil.target"] = (s, a) => Executor(s, a).Fields["Target"],
        ["native.cil.hp"] = (s, a) => s.Entities[a[0].AsReference()].Fields["status/curHp"],
        ["native.cil.max-hp"] = (s, a) => s.Entities[a[0].AsReference()].Fields["status/maxHp"],
        ["native.cil.defend"] = (s, a) => s.Entities[a[0].AsReference()].Fields["status/defend"],
        ["native.cil.state"] = (s, a) => StateValue.Int32(unchecked((int)s.Entities[a[0].AsReference()].Fields["status/_state"].AsInt64())),
        ["native.cil.object-list"] = (s, a) => Executor(s, a).Fields["ObjectList"],
        ["native.cil.executor-config"] = (s, a) => Executor(s, a).Fields["config"],
        ["native.cil.actor-attack"] = (s, a) => ActorValue(s, a, "Attack", true),
        ["native.cil.actor-defend"] = (s, a) => ActorValue(s, a, "Defend", false),
        ["native.cil.targets-select"] = (s, a) => { Count(a, 2); return NativeScalarPrimitives.All["native.targets.select"](s, ConfigArguments(s, a)); },
        ["native.cil.description-value"] = (s, a) => { Count(a, 2); return NativeScalarPrimitives.All["native.scalar.description-value"](s, ConfigArguments(s, a)); },
        ["native.cil.description-string"] = (s, a) => { Count(a, 4); return NativeDescriptionRules.Apply(s, ConfigArguments(s, a)); },
        ["native.cil.status-count"] = (s, a) => { Count(a, 1); return StateValue.Int32(s.Entities[a[0].AsReference()].Fields["items"].AsReferences().Count); },
        ["native.cil.enumerable-status-count"] = (s, a) => { Count(a, 1); if (a[0].AsReference() == 0) throw new ArgumentNullException("source"); return StateValue.Int32(NativeStatusLists.Read(s, a[0].AsReference()).Count); },
        ["native.cil.status-at"] = (s, a) => { Count(a, 2); var list = NativeStatusLists.Read(s, a[0].AsReference()); var index = a[1].AsInt32(); if (index < 0 || index >= list.Count) throw new ArgumentOutOfRangeException("index"); return StateValue.Reference(list[index]); },
        ["native.cil.int-max"] = (s, a) => StateValue.Int32(Math.Max(a[0].AsInt32(), a[1].AsInt32())),
        ["native.cil.int-min"] = (s, a) => StateValue.Int32(Math.Min(a[0].AsInt32(), a[1].AsInt32())),
        ["native.cil.int-parse"] = (s, a) => { Count(a, 1); return StateValue.Int32(int.Parse(Text(a[0])!, NumberStyles.Integer, Culture(s))); },
        ["native.cil.text-equal"] = (_, a) => { Count(a, 2); return StateValue.Boolean(Text(a[0]) == Text(a[1])); },
        ["native.cil.text-not-equal"] = (_, a) => { Count(a, 2); return StateValue.Boolean(Text(a[0]) != Text(a[1])); },
        ["native.cil.ceiling"] = (_, a) => { Count(a, 1); return StateValue.Float64(Math.Ceiling(a[0].AsFloat64())); },
        ["native.cil.text-empty"] = (_, a) => { Count(a, 1); return StateValue.Boolean(string.IsNullOrEmpty(Text(a[0]))); },
        ["native.cil.text-concat"] = (_, a) => { Count(a, 2); return StateValue.Text(string.Concat(Text(a[0]), Text(a[1]))); },
        ["native.cil.vars-get"] = (s, a) => { Count(a, 2); return NativeStringMaps.TryRead(s, a[0].AsReference(), Key(a[1]), out var value) ? value : throw new KeyNotFoundException("Missing native variable: " + Key(a[1])); },
        ["native.cil.vars-get-or-null"] = (s, a) => { Count(a, 2); return NativeStringMaps.TryRead(s, a[0].AsReference(), Key(a[1]), out var value) ? value : StateValue.Reference(0); },
        ["native.cil.vars-get-or-default"] = (s, a) => { Count(a, 3); return NativeStringMaps.TryRead(s, a[0].AsReference(), Key(a[1]), out var value) ? value : a[2]; },
        ["native.cil.get-buff"] = (s, a) => {
            Count(a, 2); var unit = s.Entities[a[0].AsReference()];
            if (!unit.Fields.ContainsKey("buffBar/isDirty")) throw new NotSupportedException("BUFF bar lifetime is not captured for this status.");
            var key = Key(a[1]);
            return StateValue.Reference(unit.Fields["buffs"].AsReferences().FirstOrDefault(id => s.Entities[id].Fields["BuffId"].AsText() == key)); },
        ["native.cil.buff-level"] = (s, a) => { Count(a, 1); return s.Entities[a[0].AsReference()].Fields["level"]; },
        ["native.cil.vars-set"] = (s, a) => { Count(a, 3); Write(s, a[0].AsReference(), Key(a[1]), a[2]); return null; },
        ["native.cil.description-float"] = (s,a)=>NativeDescriptionRules.Apply(s,ConfigArguments(s,new[]{a[0],a[1],a[2],StateValue.Text(a[3].AsFloat32().ToString("G7",Culture(s)))})),
        ["native.cil.description-int"] = (s, a) => { Count(a, 4); return NativeDescriptionRules.Apply(s, ConfigArguments(s, new[] { a[0], a[1], a[2], StateValue.Text(a[3].AsInt32().ToString(Culture(s))) })); }
    };
    private static StateEntity Executor(SnapshotBuilder s, IReadOnlyList<StateValue> a)
    { Count(a, 1); return s.Entities[a[0].AsReference()]; }
    private static StateValue[] ConfigArguments(SnapshotBuilder state, IReadOnlyList<StateValue> arguments)
    {
        var executor = state.Entities[arguments[0].AsReference()]; var config = executor.Fields["config"].AsReference();
        if (state.Entities[config].Fields["executor"].AsReference() != executor.Id)
            throw new NotSupportedException("This native effect needs a rebound-executor alias adapter.");
        var values = arguments.ToArray(); values[0] = StateValue.Reference(config); return values;
    }
    private static StateValue ActorValue(SnapshotBuilder state, IReadOnlyList<StateValue> arguments, string field, bool acceptsNull)
    {
        var self = Executor(state, arguments).Fields["Self"].AsReference();
        if (self == 0) { if (acceptsNull) return StateValue.Text("0"); throw new NullReferenceException(); }
        var unit = state.Entities[self];
        return StateValue.Text((unit.Fields["unit/isEnemy"].AsBoolean() || unit.Fields["unit/isPartner"].AsBoolean()) && !unit.Fields["unit/destroyed"].AsBoolean()
            ? unit.Fields["intent/" + field].AsInt32().ToString(Culture(state)) : "0");
    }
    private static CultureInfo Culture(SnapshotBuilder s) => CultureInfo.GetCultureInfo(s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields[NativeDifficultyPrograms.CultureField].AsText());
    internal static string? Text(StateValue value) => value.Kind == StateValueKind.EntityReference && value.AsReference() == 0 ? null : value.AsText();
    internal static string Key(StateValue value) => Text(value) ?? throw new ArgumentNullException("key");
    internal static bool TryRead(StateEntity entity, string key, out StateValue value)
    {
        if (entity.Fields.TryGetValue("vars/" + key, out var found)) { value = found; return true; }
        value = StateValue.Reference(0);
        return entity.Fields.TryGetValue("vars/" + key + "/isNull", out var marker) && marker.Kind == StateValueKind.Boolean && marker.AsBoolean();
    }
    internal static void Write(SnapshotBuilder state, long id, string key, StateValue value)
    {
        if (state.Entities[id].Definition == NativeStringMaps.Definition) { NativeStringMaps.Write(state, id, key, value); return; }
        if(state.Entities[id].Definition=="native:DefinitionMap")throw new NotSupportedException("Definition dictionaries cannot be mutated through a frozen proxy.");
        var entity = state.Entities[id]; var fields = entity.Fields.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        fields.Remove("vars/" + key); fields.Remove("vars/" + key + "/isNull");
        if (Text(value) == null) fields["vars/" + key + "/isNull"] = StateValue.Boolean(true); else fields["vars/" + key] = value;
        state.Entities[id] = new StateEntity(entity.Id, entity.Kind, entity.Definition, entity.OwnerId, entity.Lifetime, fields);
    }
    private static void Count(IReadOnlyList<StateValue> arguments, int count) { if (arguments.Count != count) throw new ArgumentException("Invalid CIL primitive arity."); }
}
