using System.Reflection;
using System.Runtime.CompilerServices;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

internal static class CommonApiRepairTests
{
    private sealed class Bindings : ICilEffectBindings
    {
        public string TypeOf(Type type) => type == typeof(int) ? "i4" : type == typeof(double) ? "f8" : type == typeof(float) ? "f4" : "opaque:" + type.FullName;
        public CilEffectBinding? Resolve(MemberInfo member) => null;
    }
    private static double LocalAndArguments(int n)
    {
        static double Scale(int value) => (double)value * 1.25d;
        n = unchecked(n + 3);
        return Scale(n) + 0.125d;
    }
    private static double WideCapture(double input)
    { double value = input; Func<double> next = () => value += 0.125d; return next() + next(); }

    internal static int Run(BattleSnapshot input)
    {
        var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        void Reject<T>(Action action, string why) where T : Exception
        { try { action(); } catch (T) { checks++; return; } throw new InvalidOperationException(why); }
        var state = input.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        foreach (var name in new[] { nameof(LocalAndArguments), nameof(WideCapture) })
        {
            var binding = new CilClosureBindings(new Bindings(), t => t.DeclaringType == typeof(CommonApiRepairTests) && t.Name.Contains("DisplayClass"),
                m => m.DeclaringType == typeof(CommonApiRepairTests) && m.Name.Contains(">g__") && m.IsDefined(typeof(CompilerGeneratedAttribute), false));
            var method = typeof(CommonApiRepairTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
            var compiled = CilRuleCompiler.Compile(method, "repair:" + name, new[] { "input" }, binding);
            Check(compiled.Program != null, string.Join(";", compiled.Issues));
            var programs = binding.Programs.Append(compiled.Program!).Select(p => RuleProgramJson.Decode(RuleProgramJson.Encode(p))).ToArray();
            foreach (var seed in new[] { 0, -5, int.MaxValue })
            {
                var argument = name == nameof(LocalAndArguments) ? StateValue.Int32(seed) : StateValue.Float64(seed + 0.00000001d);
                var expected = name == nameof(LocalAndArguments) ? LocalAndArguments(seed) : WideCapture(argument.AsFloat64());
                var machine = RuleMachine.Start(state.Build(), programs, compiled.Program!.Id, 5, new[] { argument }, "repair");
                for (var i = 0; i < 500; i++)
                {
                    var progress = machine.Advance(1);
                    if (progress.Kind == RuleAdvanceKind.Completed) break;
                    Check(progress.Kind == RuleAdvanceKind.BudgetIncomplete, progress.Detail);
                    machine = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs);
                }
                Check(machine.ReturnValue?.AsFloat64() == expected, "Argument reassignment/local functions/Double closure agree with CLR across transport");
            }
        }
        foreach (var delta in new[] { -10, 0, 4, int.MaxValue })
        {
            state.Entities[5] = state.Entities[5].WithField("player/curPowerCount", StateValue.Int32(2)).WithField("player/maxPowerCount", StateValue.Int32(3));
            NativeCommonApi.ChangeMaximumPower(state, 5, delta);
            var nativeMaximum = unchecked(3 + delta); var nativeCurrent = unchecked(2 + nativeMaximum - 3);
            Check(state.Entities[5].Fields["player/curPowerCount"].AsInt32() == nativeCurrent && state.Entities[5].Fields["player/maxPowerCount"].AsInt32() == Math.Max(0, nativeMaximum), "MaxPower setter preserves backing-field arithmetic and clamping order");
        }
        state.Entities[63000] = Entity(63000, NativeFloatMaps.Definition, ("valueOwner", StateValue.Reference(5)), ("prefix", StateValue.Text("status/dynamic/")), ("comparer", StateValue.Text("ordinal")));
        NativeFloatMaps.Set(state, 63000, StateValue.Text("damage"), StateValue.Float32(1.25f));
        state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
        Check(NativeFloatMaps.Get(state, 63000, StateValue.Text("damage")).AsFloat32() == 1.25f && state.Entities[5].Fields["status/dynamic/damage"].AsFloat32() == 1.25f, "Captured float dictionary and status share one value store");
        Reject<KeyNotFoundException>(() => NativeFloatMaps.Get(state, 63000, StateValue.Text("Damage")), "Float dictionary indexer preserves ordinal and missing-key behavior");
        Reject<ArgumentNullException>(() => NativeFloatMaps.Get(state, 63000, StateValue.Reference(0)), "Null float map key must fail");
        Check(NativeFloatMaps.Get(state, 63000, StateValue.Text("missing"), StateValue.Float32(-1)).AsFloat32() == -1, "Float dictionary fallback is explicit");
        var createdMap = NativeFloatMaps.BindNewStatus(state, 5);
        Check(state.Entities[5].Fields["status/dynamicMap"].AsReference() == createdMap && NativeFloatMaps.Get(state, createdMap, StateValue.Text("damage")).AsFloat32() == 1.25f, "New battle/status constructors bind the same dictionary contract as captured units");
        Reject<InvalidOperationException>(() => NativeFloatMaps.BindNewStatus(state, 5), "A second owner must not replace a retained dictionary alias");
        var maps = NativeIntegerMaps.Bindings.ToDictionary(p => p.Key, p => p.Value);
        var map = maps["native.int-map.new"](state, Array.Empty<StateValue>())!;
        maps["native.int-map.add"](state, new[] { map, StateValue.Text("x"), StateValue.Int32(0) });
        Check(maps["native.int-map.get-or-default"](state, new[] { map, StateValue.Text("x"), StateValue.Int32(9) })!.AsInt32() == 0 && maps["native.int-map.get-or-default"](state, new[] { map, StateValue.Text("missing"), StateValue.Int32(9) })!.AsInt32() == 9, "Dictionary default does not replace an existing zero");
        Reject<ArgumentException>(() => maps["native.int-map.add"](state, new[] { map, StateValue.Text("x"), StateValue.Int32(7) }), "Duplicate Add must fail");
        Reject<KeyNotFoundException>(() => maps["native.int-map.get"](state, new[] { map, StateValue.Text("missing") }), "Missing indexer must fail");
        Check(maps["native.int-map.count"](state, new[] { map })!.AsInt32() == 1, "Failed Add preserves the map");

        var emptyHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
        var evidence = new JObject { ["schema"] = "aura.lua-dispatch-source.v1", ["source"] = "", ["sourceSha256"] = emptyHash, ["chunkName"] = "BaseScript", ["origin"] = "observed-load-string-result", ["wrapperVerified"] = true, ["disposed"] = false };
        Check(NativeLuaDispatch.Compile("repair:lua", "BaseScript", evidence).Program != null, "Observed empty Lua body can lower with a runtime environment guard");
        var changed = (JObject)evidence.DeepClone(); changed["source"] = "PlayerInfo.WinTheFight()";
        Check(!NativeLuaDispatch.Verify(changed, "BaseScript") && !NativeLuaDispatch.Verify(evidence, "EndScript") && NativeLuaDispatch.Compile("repair:lua", "BaseScript", null).Program == null, "Text hashes, phase and actual function provenance are mandatory");
        state.Entities[61000] = Entity(61000, "native:VisualScriptExecutor", ("lua/environment", StateValue.Reference(61001)), ("lua/function/BaseScript", StateValue.Reference(61002)));
        state.Entities[61001] = Entity(61001, NativeLuaDispatch.EnvironmentDefinition, ("disposed", StateValue.Boolean(false)));
        state.Entities[61002] = Entity(61002, NativeLuaDispatch.FunctionDefinition, ("sourceSha256", StateValue.Text(emptyHash)), ("disposed", StateValue.Boolean(false)), ("environment", StateValue.Reference(0)));
        state.Entities[100] = state.Entities[100].WithField("executor", StateValue.Reference(61000));
        var lua = NativeLuaDispatch.Bindings.Single().Value; var args = new[] { StateValue.Reference(100), StateValue.Text("BaseScript"), StateValue.Text(emptyHash) };
        lua(state, args); state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
        Check(state.Entities[61002].Fields["environment"].AsReference() == 61001, "Lua SetEnv effect retains physical function/environment aliases after transport");
        state.Entities[61000] = state.Entities[61000].WithField("lua/environment", StateValue.Reference(0));
        Reject<NotSupportedException>(() => lua(state, args), "Uninitialized environment must not become a no-op");
        state.Entities[61000] = state.Entities[61000].WithField("lua/environment", StateValue.Reference(61001));
        state.Entities[61002] = state.Entities[61002].WithField("disposed", StateValue.Boolean(true));
        Reject<System.IO.InvalidDataException>(() => lua(state, args), "Disposed or replaced function must reject");

        const long roundCallback = 61003;
        const string roundSubscribers = "lifecycle/playerRoundStartingSubscribers";
        var battle = state.Entities.Values.Single(entity => entity.Kind == EntityKind.Battle);
        state.Entities[battle.Id] = battle.WithField("action/routerAssembly",
            StateValue.Text("6c765ccb7a125ae205942e40db5624f87cbeab8ff17493667643c470cb0e966b"));
        state.Entities[roundCallback] = Entity(roundCallback, "native:Delegate", ("assembly", StateValue.Text("Aura.Shared")),
            ("method", StateValue.Text("AuraShared.Core.AuraBattleLifecycleRouter.OnPlayerRoundStarting")),
            ("static", StateValue.Boolean(true)), ("target", StateValue.Reference(0)));
        var actionPrograms = NativeActionPrograms.All.ToDictionary(program => program.Id);
        Reject<NotSupportedException>(() => CilHeap.Resolve(state, roundCallback, actionPrograms), "Missing round subscriber evidence must block dispatch");
        state.Entities[battle.Id] = state.Entities[battle.Id].WithField(roundSubscribers, StateValue.Int32(1));
        Reject<NotSupportedException>(() => CilHeap.Resolve(state, roundCallback, actionPrograms), "A subscribed round hook cannot use the passive adapter");
        state.Entities[battle.Id] = state.Entities[battle.Id].WithField(roundSubscribers, StateValue.Int32(0));
        Check(CilHeap.Resolve(state, roundCallback, actionPrograms).Program.Id == NativeActionPrograms.Prefix + "passive-router",
            "The pinned native round router with no subscribers binds to the passive adapter");

        state.Entities[62000] = Entity(62000, "native:ScriptExecutor", ("Self", StateValue.Reference(5)));
        state.Entities[62001] = Entity(62001, "fixture:buff", ("BuffId", StateValue.Text("echo")), ("level", StateValue.Int32(3)));
        state.Entities[5] = state.Entities[5].WithField("buffs", StateValue.References(new long[] { 62001 })).WithField("buffBar/isDirty", StateValue.Boolean(false));
        var callback = new RuleProgram("repair:repeat-callback", Array.Empty<string>(), new[] {
            new RuleInstruction(RuleCode.Invoke, key: "repair:mutate-buff"),
            new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 100 })),
            new RuleInstruction(RuleCode.Choice, input: "choices", canCancel: true), new RuleInstruction(RuleCode.Return) });
        var callable = CilHeap.CreateDelegate(state, callback, 0, 0);
        Check(NativeCommonApi.RepeatCount(state, 62000, StateValue.Text("echo"), StateValue.Reference(0)) == 0, "Null repeat callback is ignored");
        var repeat = NativeCombatExtensionPrograms.All.Single(p => p.Id == NativeCombatExtensionPrograms.Prefix + "repeat-buff");
        var repeatPrograms = new[] { repeat, callback };
        var effects = new Dictionary<string, RulePrimitive> {
            ["native.extension.repeat-count"] = (s, a) => StateValue.Int32(NativeCommonApi.RepeatCount(s, a[0].AsReference(), a[1], a[2])),
            ["native.extension.repeat-more"] = (_, a) => StateValue.Boolean(a[0].AsInt32() < a[1].AsInt32()),
            ["repair:mutate-buff"] = (s, _) => { s.Entities[5] = s.Entities[5].WithField("buffs", StateValue.References(Array.Empty<long>())); return null; } };
        var repeating = RuleMachine.Start(state.Build(), repeatPrograms, repeat.Id, 5, new[] { StateValue.Reference(62000), StateValue.Text("echo"), StateValue.Reference(callable) }, "repeat", effects);
        var choices = 0; var completed = false;
        for (var i = 0; i < 300; i++)
        {
            var progress = repeating.Advance(1);
            if (progress.Kind == RuleAdvanceKind.Completed) { completed = true; break; }
            Check(progress.Kind is RuleAdvanceKind.BudgetIncomplete or RuleAdvanceKind.AwaitingSelection, progress.Detail);
            repeating = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(repeating.Snapshot())), repeatPrograms, effects);
            if (progress.Kind == RuleAdvanceKind.AwaitingSelection) { choices++; repeating.Resume(repeating.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>()); }
        }
        Check(completed && choices == 3, "Repeat count is captured once even after buff removal and cancellation at each callback");
        return checks;
    }
    private static StateEntity Entity(long id, string definition, params (string Name, StateValue Value)[] fields)
        => new(id, EntityKind.StateBlock, definition, 0, StateLifetime.Instance, fields.ToDictionary(p => p.Name, p => p.Value));
}
