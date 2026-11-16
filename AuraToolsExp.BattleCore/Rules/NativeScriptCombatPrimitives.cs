using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public interface INativeScriptCombatEffects : INativeVitalEffects, INativeTargetDice
{
    bool TrySendOnline(long executor, string method, IReadOnlyList<string> arguments);
}

/// <summary>Only atomic selector/contribution bodies. Damage, defence and target iteration use saved programs.</summary>
public static class NativeScriptCombatPrimitives
{
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind(Func<SnapshotBuilder, INativeScriptCombatEffects> host) => new Dictionary<string, RulePrimitive> {
        ["native.combat.targets"] = (s, a) => {
            if (a.Count != 2) throw new ArgumentException(); var executor = s.Entities[a[0].AsReference()]; var config = executor.Fields["config"].AsReference();
            if (s.Entities[config].Fields["executor"].AsReference() != executor.Id) throw new NotSupportedException("Rebound target-selector executor needs its alias adapter.");
            NativeTargetRules.Select(s, config, a[1].AsText(), host(s)); return StateValue.Reference(NativeStatusLists.ObjectList(s, executor.Id)); },
        ["native.buff.dynamic-one"] = (s, a) => { ChangeDynamic(s, a, host(s), true); return null; },
        ["native.buff.dynamic-flat-one"] = (s, a) => { ChangeDynamic(s, a, host(s), false); return null; }
    };
    private static void ChangeDynamic(SnapshotBuilder state, IReadOnlyList<StateValue> args, INativeScriptCombatEffects effects, bool percent)
    {
        if (args.Count != 3) throw new ArgumentException();
        var executor = state.Entities[args[0].AsReference()]; var target = executor.Fields["status"].AsReference();
        if (target == 0) throw new InvalidOperationException("Dynamic body requires an owned target scope.");
        var role = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        var culture = CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText());
        var key = NativeCilPrimitives.Text(args[1]); var value = NativeCilPrimitives.Text(args[2]);
        var delta = percent ? (float)((double)float.Parse(value!, culture) / 100f) : float.Parse(value!, culture);
        if (key == null) throw new ArgumentNullException("key");
        var previousValue = state.Entities[target].Fields.TryGetValue("status/dynamic/" + key, out var current) ? current.AsFloat32() : 0;
        var next = (float)((double)previousValue + delta);
        state.Entities[target] = state.Entities[target].WithField("status/dynamic/" + key, StateValue.Float32(next));
        effects.Enqueue("DynamicVariableSync", target, new Dictionary<string, StateValue> { ["key"] = StateValue.Text(key), ["value"] = StateValue.Float32(next) });
        var config = state.Entities[executor.Fields["config"].AsReference()]; var bound = state.Entities[config.Fields["executor"].AsReference()];
        var self = bound.Fields["Self"].AsReference(); if (self == 0) throw new NullReferenceException();
        var source = state.Entities[self].Fields["unit/InstanceId"].AsText() + config.Fields["definitionId"].AsText();
        if (!state.Entities[target].Fields.TryGetValue("status/contributions/" + source, out var reference))
        {
            var id = CilHeap.Next(state); state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:DynamicContribution", target, StateLifetime.Battle, new Dictionary<string, StateValue> { ["count"] = StateValue.Int32(0) });
            reference = StateValue.Reference(id); state.Entities[target] = state.Entities[target].WithField("status/contributions/" + source, reference);
        }
        var contribution = state.Entities[reference.AsReference()]; var previous = 0f;
        if (contribution.Fields.TryGetValue("value/" + key, out var old)) previous = old.AsFloat32();
        else { var count = contribution.Fields["count"].AsInt32(); contribution = contribution.WithField("key/" + count, StateValue.Text(key)).WithField("count", StateValue.Int32(count + 1)); }
        // Native contribution accumulation keeps the percent division in the CIL
        // evaluation stack; the status write above rounds its delta first.
        state.Entities[contribution.Id] = contribution.WithField("value/" + key, StateValue.Float32((float)((double)previous + (percent ? (double)float.Parse(value!, culture) / 100f : float.Parse(value!, culture)))));
    }
}
