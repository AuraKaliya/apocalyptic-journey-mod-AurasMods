// Test-only synchronous reference retained for regression; product execution uses NativeBuffPrograms and NativeBuffRuntime.
using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Required, synchronous pure-rule effects. An unresolved hook must throw, never act as a no-op.</summary>
public interface INativeBuffEffects
{
    void Emit(string eventName);
    void ClearExecutor(long executor);
    void RunScript(long config, string phase);
    void Enqueue(string command, long owner, IReadOnlyDictionary<string, StateValue> fields);
    void ScheduleDestroy(long buff);
}

public interface INativeBuffActivationEffects : INativeBuffEffects
{
    void RegisterLevelCleanup(long buff, long executor, string eventName);
    void RegisterEffectAnimation(long buff, long executor, string eventName);
}

/// <summary>Native level/duration/clear operations on an isolated branch; the caller binds all dependent effects.</summary>
public sealed class NativeBuffLifecycle
{
    private readonly SnapshotBuilder state;
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> definitions;
    private readonly INativeBuffEffects effects;
    private int remaining;
    public NativeBuffLifecycle(SnapshotBuilder branch, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> definitions, INativeBuffEffects effects, int budget = 8192)
    {
        state = branch ?? throw new ArgumentNullException(nameof(branch)); this.definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
        this.effects = effects ?? throw new ArgumentNullException(nameof(effects)); if (budget <= 0) throw new ArgumentOutOfRangeException(nameof(budget)); remaining = budget;
    }
    private void Step() { if (--remaining < 0) throw new RuleBudgetExceededException(); }
    private StateEntity Buff(long id)
    { var entity = state.Entities[id]; if (entity.Kind != EntityKind.Buff) throw new ArgumentException("Expected a buff instance."); return entity; }
    private string Instance(long unit) => state.Entities[unit].Fields["unit/InstanceId"].AsText();
    private void Write(long id, string field, StateValue value) => state.Entities[id] = state.Entities[id].WithField(field, value);
    private long Config(long buff) => Buff(buff).Fields["config"].AsReference();
    private long Executor(long buff) => state.Entities[Config(buff)].Fields["executor"].AsReference();
    private bool Display(long buff) => Buff(buff).Fields["isDisplay"].AsBoolean();
    private string Source(long buff) => Instance(Buff(buff).OwnerId) + state.Entities[Config(buff)].Fields["definitionId"].AsText();
    private static Dictionary<string, StateValue> Fields(params (string Key, StateValue Value)[] items) => items.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);

    // BuffItem.BuffProcess: cleanup callback precedes ApplyScript, presentation
    // listener follows it. Unknown activation dependencies may not be skipped.
    public void SetActive(long id, bool active)
    {
        Step(); if (Display(id)) return;
        if (!active) { effects.ClearExecutor(Executor(id)); return; }
        if (effects is not INativeBuffActivationEffects activation) throw new NotSupportedException("Buff activation effects are unbound.");
        var buff = Buff(id); var executor = Executor(id); var suffix = Instance(buff.OwnerId); var name = buff.Fields["BuffId"].AsText();
        activation.RegisterLevelCleanup(id, executor, name + "OnLevelChange" + suffix);
        effects.RunScript(Config(id), "ApplyScript");
        activation.RegisterEffectAnimation(id, executor, name + "_OnTriggerEffect" + suffix);
    }

    public void SetLevel(long id, int requested)
    {
        Step(); var buff = Buff(id); var value = requested;
        if (value > buff.Fields["UpperBound"].AsInt32()) value = buff.Fields["UpperBound"].AsInt32();
        // Native checks equality before clamping negative values to zero.
        if (value == buff.Fields["level"].AsInt32()) return;
        Write(id, "level", StateValue.Int32(Math.Max(0, value)));
        if (Buff(id).Fields["level"].AsInt32() == 0 && !Buff(id).Fields["CanZero"].AsBoolean()) { Clear(id); return; }
        Write(id, "ui/isDirty", StateValue.Boolean(true));
        Write(buff.OwnerId, "buffBar/isDirty", StateValue.Boolean(true));
        Write(buff.OwnerId, "buffBar/statusDisplayDirty", StateValue.Boolean(true));
        effects.Emit(Buff(id).Fields["BuffId"].AsText() + "OnLevelChange" + Instance(buff.OwnerId));
        if (!Display(id))
        {
            var battle = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle);
            Write(battle.Id, "ui/NeedUpdateCardMsg", StateValue.Boolean(true));
            effects.Enqueue("UpdateBuff", buff.OwnerId, Fields(("buff", StateValue.Reference(id)), ("level", Buff(id).Fields["level"])));
        }
    }

    public bool DurationCheck(long id, string way)
    {
        Step(); if (Display(id)) return false;
        if (way == "ReducePerTurn" || way == "ReducePerUse" || way == "ReducePerAttacked")
            SetLevel(id, unchecked(Buff(id).Fields["level"].AsInt32() - Buff(id).Fields[way].AsInt32()));
        return false; // The native setter, not this return value, owns zero-level clearing.
    }

    public void Clear(long id)
    {
        Step(); var buff = Buff(id); if (buff.Fields["HasClear"].AsBoolean()) return;
        if (Display(id)) { RemoveByKey(id); effects.ScheduleDestroy(id); return; }
        effects.ScheduleDestroy(id);
        Write(id, "HasClear", StateValue.Boolean(true));
        effects.ClearExecutor(Executor(id));
        var config = state.Entities[Config(id)];
        if (!definitions.TryGetValue(config.Definition, out var data)) throw new NotSupportedException("Missing effective buff definition.");
        if (data["ClearScript"] != "") effects.RunScript(config.Id, "ClearScript");
        RemoveByKey(id);
        effects.Enqueue("RemoveBuff", buff.OwnerId, Fields(("buff", StateValue.Reference(id))));
        var source = Source(id);
        effects.Enqueue("ClearBuffVar", buff.OwnerId, Fields(("source", StateValue.Text(source))));
        ClearContributions(source);
        var pending = Buff(id).Fields["effects"].AsReferences().ToArray();
        if (pending.Length == 0) return;
        var ownerEffects = state.Entities[buff.OwnerId].Fields["effects"].AsReferences().ToList();
        foreach (var effect in pending) { Step(); ownerEffects.Remove(state.Entities[effect].Fields["config"].AsReference()); }
        Write(buff.OwnerId, "effects", StateValue.References(ownerEffects));
        Write(id, "effects", StateValue.References(Array.Empty<long>()));
    }

    // Called by the simulated end-of-frame destruction queue. ClearScript may
    // have registered another listener after ClearExecutor; native OnDestroy clears again.
    public void Destroy(long id)
    {
        Step(); effects.ClearExecutor(Executor(id));
        Write(Buff(id).OwnerId, "buffBar/statusDisplayDirty", StateValue.Boolean(true));
        Write(id, "destroyed", StateValue.Boolean(true));
    }

    public void ClearContributions(string source)
    {
        Step(); var battle = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle);
        foreach (var owner in battle.Fields["statusOrder"].AsReferences())
        {
            Step(); var unit = state.Entities[owner];
            if (!unit.Fields.TryGetValue("status/contributions/" + source, out var reference)) continue;
            var contribution = state.Entities[reference.AsReference()];
            var count = contribution.Fields["count"].AsInt32();
            for (var index = 0; index < count; index++)
            {
                Step(); var key = contribution.Fields["key/" + index].AsText();
                var previous = state.Entities[owner].Fields.TryGetValue("status/dynamic/" + key, out var old) ? old.AsFloat32() : 0f;
                var delta = (float)(0d - contribution.Fields["value/" + key].AsFloat32());
                var next = (float)((double)previous + delta);
                Write(owner, "status/dynamic/" + key, StateValue.Float32(next));
                effects.Enqueue("DynamicVariableSync", owner, Fields(("key", StateValue.Text(key)), ("value", StateValue.Float32(next))));
            }
            // Keep the empty source dictionary and its aliases; native calls Clear(), not Remove(source).
            state.Entities[contribution.Id] = new StateEntity(contribution.Id, contribution.Kind, contribution.Definition, contribution.OwnerId, contribution.Lifetime,
                Fields(("count", StateValue.Int32(0))));
        }
    }
    private void RemoveByKey(long id)
    {
        var buff = Buff(id); var key = buff.Fields["BuffId"].AsText();
        if (state.Entities[buff.OwnerId].Fields.ContainsKey("buffBar/dictionary")) { NativeBuffDictionary.Remove(state, buff.OwnerId, key); return; }
        // Native removes the dictionary key, even if a callback replaced its object.
        var current = state.Entities[buff.OwnerId].Fields["buffs"].AsReferences().Where(item => Buff(item).Fields["BuffId"].AsText() != key);
        Write(buff.OwnerId, "buffs", StateValue.References(current));
    }
}
