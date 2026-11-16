using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class BuffLifecycleTests
{
    private sealed class Effects : INativeBuffEffects
    {
        internal NativeBuffLifecycle Controller = null!;
        internal readonly List<string> Trace = new();
        public void Emit(string name) { Trace.Add("emit:" + name); Controller.ClearContributions("pfixture"); }
        public void ClearExecutor(long executor) => Trace.Add("clear-executor");
        public void RunScript(long config, string phase) { Trace.Add(phase); Controller.Clear(10); }
        public void Enqueue(string command, long owner, IReadOnlyDictionary<string, StateValue> fields) => Trace.Add(command + ":" + owner);
        public void ScheduleDestroy(long buff) => Trace.Add("destroy-scheduled");
    }
    internal static int Run()
    {
        var count = 0;
        void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); count++; }
        Dictionary<string,StateValue> Fields(params (string Key, StateValue Value)[] items) => items.ToDictionary(x => x.Key, x => x.Value);
        var entities = new Dictionary<long, StateEntity>();
        void Entity(long id, EntityKind kind, long owner, Dictionary<string,StateValue> fields, string definition = "native:fixture") => entities[id] = new StateEntity(id, kind, definition, owner, StateLifetime.Battle, fields);
        Entity(1, EntityKind.Adventure, 0, Fields());
        Entity(2, EntityKind.Battle, 0, Fields(("statusOrder", StateValue.References(new long[] {6,5}))));
        Entity(3, EntityKind.Interaction, 0, Fields()); Entity(4, EntityKind.ControlBudget, 0, Fields());
        Entity(5, EntityKind.Unit, 0, Fields(("unit/InstanceId", StateValue.Text("p")), ("buffs", StateValue.References(new long[] {10})), ("effects", StateValue.References(new long[] {20,20})),
            ("status/dynamic/X", StateValue.Float32(1.5f)), ("status/contributions/pfixture", StateValue.Reference(13))));
        Entity(6, EntityKind.Unit, 0, Fields(("unit/InstanceId", StateValue.Text("e")), ("buffs", StateValue.References(Array.Empty<long>())), ("effects", StateValue.References(Array.Empty<long>())),
            ("status/dynamic/X", StateValue.Float32(3.5f)), ("status/contributions/pfixture", StateValue.Reference(14))));
        Entity(10, EntityKind.Buff, 5, Fields(("BuffId", StateValue.Text("fixture")), ("level", StateValue.Int32(3)), ("UpperBound", StateValue.Int32(5)),
            ("CanZero", StateValue.Boolean(false)), ("HasClear", StateValue.Boolean(false)), ("isDisplay", StateValue.Boolean(false)), ("config", StateValue.Reference(11)),
            ("effects", StateValue.References(new long[] {21,22})), ("ReducePerTurn", StateValue.Int32(1)), ("ReducePerUse", StateValue.Int32(0)), ("ReducePerAttacked", StateValue.Int32(2))));
        Entity(11, EntityKind.StateBlock, 5, Fields(("definitionId", StateValue.Text("fixture")), ("executor", StateValue.Reference(12)), ("vars/stack", StateValue.Text("3"))), "buff-definition");
        Entity(12, EntityKind.StateBlock, 11, Fields());
        Entity(13, EntityKind.StateBlock, 5, Fields(("count", StateValue.Int32(1)), ("key/0", StateValue.Text("X")), ("value/X", StateValue.Float32(.5f))));
        Entity(14, EntityKind.StateBlock, 6, Fields(("count", StateValue.Int32(1)), ("key/0", StateValue.Text("X")), ("value/X", StateValue.Float32(1.5f))));
        Entity(20, EntityKind.Card, 5, Fields()); Entity(21, EntityKind.PendingEffect, 10, Fields(("config", StateValue.Reference(20)))); Entity(22, EntityKind.PendingEffect, 10, Fields(("config", StateValue.Reference(20))));
        var initial = new BattleSnapshot(new RuleIdentity(new string('a',64), new string('b',64), new string('c',64)), new ExecutionStamp("r", "b", "c", 0), DecisionBoundary.Action,
            entities.Values, Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string,int>>(), Array.Empty<ContinuationFrame>());
        var definitions = new Dictionary<string,IReadOnlyDictionary<string,string>> { ["buff-definition"] = new Dictionary<string,string> { ["ClearScript"] = "fixture-clear" } };
        (SnapshotBuilder Branch, Effects Hooks, NativeBuffLifecycle Controller) Start()
        {
            var branch = initial.Fork(); var hooks = new Effects(); var controller = new NativeBuffLifecycle(branch, definitions, hooks); hooks.Controller = controller;
            return (branch, hooks, controller);
        }
        var run = Start(); run.Controller.SetLevel(10, 99);
        Check(run.Branch.Entities[10].Fields["level"].AsInt32() == 5 && run.Branch.Entities[11].Fields["vars/stack"].AsText() == "3", "Level changes clamp without prematurely rewriting the tooltip's cached stack.");
        Check(run.Hooks.Trace.SequenceEqual(new[] { "emit:fixtureOnLevelChangep", "DynamicVariableSync:6", "DynamicVariableSync:5", "UpdateBuff:5" }), "Level callbacks and cross-unit contribution reversal precede UpdateBuff.");
        Check(run.Branch.Entities[13].Fields["count"].AsInt32() == 0 && run.Branch.Entities[5].Fields.ContainsKey("status/contributions/pfixture"), "Clearing contributions retains the empty source dictionary.");
        run.Hooks.Trace.Clear(); run.Controller.SetLevel(10, 5); Check(run.Hooks.Trace.Count == 0, "Identical native level produces no event.");
        run = Start(); run.Controller.Clear(10); run.Controller.Clear(10);
        Check(run.Hooks.Trace.SequenceEqual(new[] { "destroy-scheduled", "clear-executor", "ClearScript", "RemoveBuff:5", "ClearBuffVar:5", "DynamicVariableSync:6", "DynamicVariableSync:5" }), "Clear marks itself before callback reentry and follows native cleanup order exactly once.");
        Check(run.Branch.Entities[10].Fields["HasClear"].AsBoolean() && run.Branch.Entities[5].Fields["buffs"].AsReferences().Count == 0 && run.Branch.Entities[5].Fields["effects"].AsReferences().Count == 0,
            "Clear removes membership and every owned effect occurrence.");
        run.Controller.Destroy(10); Check(run.Hooks.Trace.Last() == "clear-executor" && run.Branch.Entities[10].Fields["destroyed"].AsBoolean(), "Native destruction performs a second executor cleanup after ClearScript.");
        run = Start(); Check(!run.Controller.DurationCheck(10, "ReducePerAttacked") && run.Branch.Entities[10].Fields["level"].AsInt32() == 1, "Duration return remains false; setters own lifetime transitions.");
        Check(!run.Controller.DurationCheck(10, "ReducePerAttacked") && run.Branch.Entities[10].Fields["HasClear"].AsBoolean(), "Duration reaching zero invokes clear through the setter.");
        run = Start(); run.Branch.Entities[10] = run.Branch.Entities[10].WithField("CanZero", StateValue.Boolean(true)).WithField("level", StateValue.Int32(0));
        run.Controller.SetLevel(10, -1);
        Check(!run.Branch.Entities[10].Fields["HasClear"].AsBoolean() && run.Hooks.Trace[0].StartsWith("emit:", StringComparison.Ordinal), "Native equality happens before the lower clamp, including zero-capable buffs.");
        Check(initial.Entities.Single(x => x.Id == 10).Fields["level"].AsInt32() == 3 && initial.Entities.Single(x => x.Id == 5).Fields["buffs"].AsReferences().Count == 1, "Lifecycle branches do not mutate their source.");
        SnapshotCodec.Encode(run.Branch.Build());
        return count;
    }
}
