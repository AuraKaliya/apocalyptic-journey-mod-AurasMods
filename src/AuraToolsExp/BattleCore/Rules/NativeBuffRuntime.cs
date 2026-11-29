using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Atomic host effects only. Events and scripts belong to the saved VM, not C# callback stacks.</summary>
public interface INativeBuffRuntimeHost
{
    string ResolveScript(SnapshotBuilder state, long config, string phase);
    void PrepareCreate(SnapshotBuilder state, long owner, NativeBuffDefinition definition);
    void Present(SnapshotBuilder state, string phase, long buff);
    void Enqueue(SnapshotBuilder state, string command, long owner, IReadOnlyDictionary<string, StateValue> fields);
    void ClearWatchers(SnapshotBuilder state, long executor);
    void ScheduleDestroy(SnapshotBuilder state, long buff);
}

public sealed class NativeBuffRuntime
{
    private readonly NativeBuffCatalogue catalogue;
    private readonly INativeBuffRuntimeHost host;
    public NativeBuffRuntime(NativeBuffCatalogue catalogue, INativeBuffRuntimeHost host) { this.catalogue = catalogue; this.host = host; }
    public IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings
    {
        get
        {
            var keys = new[] { "level-begin", "zero-clear", "level-event", "level-finish", "reduced-level", "executor", "config", "watchers-clear", "cleanup-delegate", "animation-delegate",
                "effect-event", "script", "clear-presentation", "clear-begin", "has-clear-script", "clear-membership", "cleanup", "clear-effects", "clear-display", "animation", "destroy-finish",
                "get-event", "find", "nonnull", "can-create", "merge-level", "construct", "init", "gain-presentation", "init-finish", "create-finish", "status-valid", "config-status-valid", "is-zero", "narration", "check-content", "check-more", "check-next", "update-msg", "check-finish" };
            return keys.Select(key => new KeyValuePair<string, RulePrimitive>("native.buff." + key, (s, a) => Execute(s, key, a))).ToArray();
        }
    }
    private StateValue? Execute(SnapshotBuilder s, string operation, IReadOnlyList<StateValue> a)
    {
        long Id(int n = 0) => a[n].AsReference();
        StateEntity Buff() { var buff = s.Entities[Id()]; if (buff.Kind != EntityKind.Buff) throw new ArgumentException("Expected BUFF."); return buff; }
        long Config() => Buff().Fields["config"].AsReference();
        long Executor() => s.Entities[Config()].Fields["executor"].AsReference();
        void Write(long id, string key, StateValue value) => s.Entities[id] = s.Entities[id].WithField(key, value);
        string Unit(long owner) => s.Entities[owner].Fields["unit/InstanceId"].AsText();
        string Source() => Unit(Buff().OwnerId) + s.Entities[Config()].Fields["definitionId"].AsText();
        bool Display() => Buff().Fields["isDisplay"].AsBoolean();
        var culture = CultureInfo.GetCultureInfo(s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields[NativeDifficultyPrograms.CultureField].AsText());
        NativeBuffDefinition Definition() => catalogue.Definitions[s.Entities[Config()].Fields["definitionId"].AsText()];
        void Command(string name, params (string Key, StateValue Value)[] fields) => host.Enqueue(s, name, Buff().OwnerId, fields.ToDictionary(p => p.Key, p => p.Value));
        void Dirty(bool statusDisplay = true) { var owner = Buff().OwnerId; Write(Id(), "ui/isDirty", StateValue.Boolean(true)); Write(owner, "buffBar/isDirty", StateValue.Boolean(true)); if (statusDisplay) Write(owner, "buffBar/statusDisplayDirty", StateValue.Boolean(true)); if (Buff().Fields.TryGetValue("ui/levelPresent", out var present) && present.AsBoolean()) Write(Id(), "ui/levelText", StateValue.Text(NativeDisplayText.Digits(Buff().Fields["level"].AsInt32().ToString(culture)))); }
        void Schedule()
        {
            var battle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
            var pending = battle.Fields.TryGetValue("rule/buff/destroy", out var queued) ? queued.AsReferences().ToList() : new List<long>();
            if (!pending.Contains(Id())) pending.Add(Id()); Write(battle.Id, "rule/buff/destroy", StateValue.References(pending)); host.ScheduleDestroy(s, Id());
        }
        switch (operation)
        {
            case "check-content": case "check-more": case "check-next":
                var barOwner = s.Entities[Id()];
                if (!barOwner.Fields.TryGetValue("buffBar/contentPresent", out var content)) throw new NotSupportedException("BUFF hierarchy was not captured.");
                if (operation == "check-content") return content;
                var children = barOwner.Fields["buffBar/children"].AsReferences(); var index = a[1].AsInt32();
                if (operation == "check-more") return StateValue.Boolean(index < children.Count);
                return StateValue.Reference(children[index]);
            case "update-msg": Dirty(false); return null;
            case "check-finish": Write(s.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id, "ui/NeedUpdateCardMsg", StateValue.Boolean(true)); return null;
            case "status-valid":
                var unit = s.Entities[Id()];
                if (!unit.Fields.TryGetValue("buffBar/available", out var available)) throw new NotSupportedException("Uncaptured BUFF bar lifetime.");
                return StateValue.Boolean(available.AsBoolean() && !unit.Fields["unit/destroyed"].AsBoolean() && !unit.Fields["status/isNull"].AsBoolean());
            case "config-status-valid": if (!s.Entities[Id()].Fields["buffBar/available"].AsBoolean()) throw new NullReferenceException(); return null;
            case "is-zero": return StateValue.Boolean(a[0].AsInt32() == 0);
            case "narration": host.Present(s, "status-narration", Id()); return null;
            case "level-begin":
                var value = Math.Min(a[1].AsInt32(), Buff().Fields["UpperBound"].AsInt32());
                if (value == Buff().Fields["level"].AsInt32()) return StateValue.Boolean(false);
                Write(Id(), "level", StateValue.Int32(Math.Max(0, value)));
                if (Buff().Fields["level"].AsInt32() != 0 || Buff().Fields["CanZero"].AsBoolean()) Dirty();
                return StateValue.Boolean(true);
            case "zero-clear": return StateValue.Boolean(Buff().Fields["level"].AsInt32() == 0 && !Buff().Fields["CanZero"].AsBoolean());
            case "level-event": return StateValue.Text(Buff().Fields["BuffId"].AsText() + "OnLevelChange" + Unit(Buff().OwnerId));
            case "effect-event": return StateValue.Text(Buff().Fields["BuffId"].AsText() + "_OnTriggerEffect" + Unit(Buff().OwnerId));
            case "level-finish":
                if (!Display())
                { Write(s.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id, "ui/NeedUpdateCardMsg", StateValue.Boolean(true)); Command("UpdateBuff", ("buff", a[0]), ("level", Buff().Fields["level"])); host.Present(s, "level-text", Id()); }
                return null;
            case "reduced-level":
                var way = a[1].AsText(); return StateValue.Int32(way == "ReducePerTurn" || way == "ReducePerUse" || way == "ReducePerAttacked"
                    ? unchecked(Buff().Fields["level"].AsInt32() - Buff().Fields[way].AsInt32()) : Buff().Fields["level"].AsInt32());
            case "executor": return StateValue.Reference(Executor());
            case "config": return StateValue.Reference(Config());
            case "watchers-clear": host.ClearWatchers(s, Id()); return null;
            case "cleanup-delegate": case "animation-delegate":
                var program = NativeBuffPrograms.All.Single(p => p.Id == NativeBuffPrograms.Prefix + (operation == "cleanup-delegate" ? "cleanup" : "animation"));
                var callback = CilHeap.CreateDelegate(s, program, Id(), 0);
                return StateValue.Reference(operation == "cleanup-delegate" ? NativeCilEvents.Wrap(s, callback, 2) : callback);
            case "script": return StateValue.Symbol(host.ResolveScript(s, Config(), a[1].AsText()));
            case "has-clear-script": return StateValue.Boolean(Definition().Fields["ClearScript"] != "");
            case "clear-presentation": if (Buff().Fields["Type"].AsText() == "负面") host.Present(s, "purify", Id()); return null;
            case "clear-begin": host.Present(s, "detach-tooltip", Id()); Schedule(); Write(Id(), "HasClear", StateValue.Boolean(true)); return null;
            case "clear-membership":
                NativeBuffDictionary.Remove(s, Buff().OwnerId, Buff().Fields["BuffId"].AsText());
                Command("RemoveBuff", ("buff", a[0])); host.Present(s, "remove-notice", Id()); Command("ClearBuffVar", ("source", StateValue.Text(Source()))); return null;
            case "cleanup": ClearContributions(s, Source()); return null;
            case "clear-effects":
                if (Buff().Fields["BuffId"].AsText() == "buff_timelock") host.Present(s, "timelock-clear", Id());
                var pending = Buff().Fields["effects"].AsReferences().ToArray();Write(Id(),"effects/version",StateValue.Int32(unchecked(Buff().Fields["effects/version"].AsInt32()+1))); if (pending.Length == 0) return null;
                var effects = s.Entities[Buff().OwnerId].Fields["effects"].AsReferences().ToList();
                foreach (var item in pending) effects.Remove(s.Entities[item].Fields["config"].AsReference());
                Write(Buff().OwnerId, "effects", StateValue.References(effects)); Write(Id(), "effects", StateValue.References(Array.Empty<long>())); host.Present(s, "effects-changed", Id()); return null;
            case "clear-display": NativeBuffDictionary.Remove(s, Buff().OwnerId, Buff().Fields["BuffId"].AsText()); Schedule(); return null;
            case "animation": host.Present(s, "trigger", Id()); return null;
            case "destroy-finish":
                Write(Buff().OwnerId, "buffBar/statusDisplayDirty", StateValue.Boolean(true)); Write(Id(), "destroyed", StateValue.Boolean(true));
                if (s.Entities[Buff().OwnerId].Fields.TryGetValue("buffBar/children", out var siblings)) Write(Buff().OwnerId, "buffBar/children", StateValue.References(siblings.AsReferences().Where(id => id != Id())));
                var ownerBattle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
                if (ownerBattle.Fields.TryGetValue("rule/buff/destroy", out var queue)) Write(ownerBattle.Id, "rule/buff/destroy", StateValue.References(queue.AsReferences().Where(id => id != Id())));
                return null;
            case "get-event": return StateValue.Text("GetBuff" + Unit(Id()));
            case "find": return StateValue.Reference(NativeBuffDictionary.Find(s, Id(), a[1].AsText()));
            case "nonnull": return StateValue.Boolean(Id() != 0);
            case "can-create": return StateValue.Boolean(a[1].AsInt32() > 0 && catalogue.Definitions.ContainsKey(a[0].AsText()));
            case "merge-level": return StateValue.Int32(unchecked(Buff().Fields["level"].AsInt32() + a[1].AsInt32()));
            case "construct": return StateValue.Reference(Construct(s, Id(), a[1].AsText(), a[2].AsInt32(), culture));
            case "init":
                var buff = Buff(); var executor = Executor(); Write(executor, "Self", StateValue.Reference(buff.OwnerId));
                var list = NativeStatusLists.ObjectList(s, executor); NativeStatusLists.Clear(s, list);
                Write(list, "items", StateValue.References(new[] { buff.OwnerId })); Write(list, "version", StateValue.Int32(unchecked(s.Entities[list].Fields["version"].AsInt32() + 1)));
                NativeTargetRules.Select(s, Config(), "Self"); NativeCilPrimitives.Write(s, Config(), "stack", StateValue.Text(buff.Fields["level"].AsInt32().ToString(culture))); Dirty(false); return null;
            case "gain-presentation": host.Present(s, "gain-notice", Id()); return null;
            case "init-finish": host.Present(s, "init-finish", Id()); return null;
            case "create-finish": Write(Buff().OwnerId, "buffBar/statusDisplayDirty", StateValue.Boolean(true)); if (!Display()) Command("UpdateBuff", ("buff", a[0]), ("level", Buff().Fields["level"])); return null;
            default: throw new NotSupportedException("Unknown BUFF phase.");
        }
    }
    private long Construct(SnapshotBuilder state, long owner, string name, int level, CultureInfo culture)
    {
        var definition = catalogue.Definitions[name]; var unit = state.Entities[owner];
        if (!unit.Fields.TryGetValue("buffBar/available", out var available) || !available.AsBoolean() || !unit.Fields.ContainsKey("buffBar/dictionary")) throw new NotSupportedException("BUFF creation requires a captured live bar.");
        host.PrepareCreate(state, owner, definition);
        var config = catalogue.CreateConfig(state, definition, owner); var id = CilHeap.Next(state);
        int Number(string key) => int.Parse(definition.Fields[key], culture);
        var language = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields["native/language"].AsText();
        var type = definition.Fields.TryGetValue("Type_" + language, out var localized) ? localized : definition.Fields["Type"];
        type = type.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\r", "\n");
        state.Entities[id] = new StateEntity(id, EntityKind.Buff, "native:BuffItem", owner, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["config"] = StateValue.Reference(config), ["BuffId"] = StateValue.Text(definition.Id), ["level"] = StateValue.Int32(Math.Min(level, Number("UpperBound"))),
            ["UpperBound"] = StateValue.Int32(Number("UpperBound")), ["ReducePerTurn"] = StateValue.Int32(Number("ReducePerTurn")), ["ReducePerUse"] = StateValue.Int32(Number("ReducePerUse")),
            ["ReducePerAttacked"] = StateValue.Int32(Number("ReducePerAttacked")), ["CanZero"] = StateValue.Boolean(definition.Fields.TryGetValue("CanZero", out var zero) && zero == "True"),
            ["Type"] = StateValue.Text(type), ["HasClear"] = StateValue.Boolean(false), ["destroyed"] = StateValue.Boolean(false), ["ui/isDirty"] = StateValue.Boolean(true), ["isDisplay"] = unit.Fields["buffBar/isDisplay"], ["effects"] = StateValue.References(Array.Empty<long>()), ["effects/version"]=StateValue.Int32(0) });
        host.Present(state, "construct", id);
        NativeBuffDictionary.Insert(state, owner, id);
        if (unit.Fields.TryGetValue("buffBar/children", out var siblings)) state.Entities[owner] = state.Entities[owner].WithField("buffBar/children", StateValue.References(siblings.AsReferences().Concat(new[] { id })));
        return id;
    }
    public void ClearContributions(SnapshotBuilder state, string source)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        foreach (var owner in battle.Fields["statusOrder"].AsReferences())
        {
            if (!state.Entities[owner].Fields.TryGetValue("status/contributions/" + source, out var reference)) continue;
            var contribution = state.Entities[reference.AsReference()];
            for (var i = 0; i < contribution.Fields["count"].AsInt32(); i++)
            {
                var key = contribution.Fields["key/" + i].AsText(); var old = state.Entities[owner].Fields.TryGetValue("status/dynamic/" + key, out var value) ? value.AsFloat32() : 0f;
                var next = (float)((double)old + (float)(0d - contribution.Fields["value/" + key].AsFloat32()));
                state.Entities[owner] = state.Entities[owner].WithField("status/dynamic/" + key, StateValue.Float32(next));
                host.Enqueue(state, "DynamicVariableSync", owner, new Dictionary<string, StateValue> { ["key"] = StateValue.Text(key), ["value"] = StateValue.Float32(next) });
            }
            state.Entities[contribution.Id] = new StateEntity(contribution.Id, contribution.Kind, contribution.Definition, contribution.OwnerId, contribution.Lifetime, new Dictionary<string, StateValue> { ["count"] = StateValue.Int32(0) });
        }
    }
}
