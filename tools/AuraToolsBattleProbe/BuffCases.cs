using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using UnityEngine;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private sealed class BuffEffects : INativeBuffEffects
    {
        internal NativeBuffLifecycle Controller = null!;
        internal SnapshotBuilder State = null!;
        internal long BuffId, ExecutorId;
        internal string Source = "";
        internal int LateListeners, LateCalls, ClearCalls;
        internal readonly List<string> Commands = new();
        public void Emit(string name) { Controller.ClearContributions(Source); Commands.Add("event:" + name); }
        public void ClearExecutor(long executor) { if (executor != ExecutorId) throw new InvalidOperationException("Foreign buff executor."); LateListeners = 0; ClearCalls++; }
        public void RunScript(long config, string phase)
        {
            if (phase != "ClearScript" || !State.Entities[BuffId].Fields["HasClear"].AsBoolean() || !State.Entities[State.Entities[BuffId].OwnerId].Fields["buffs"].AsReferences().Contains(BuffId))
                throw new InvalidOperationException("Clear callback ordering differs.");
            Controller.Clear(BuffId); // The native HasClear guard also protects callback reentry.
            LateListeners++;
        }
        public void Enqueue(string command, long owner, IReadOnlyDictionary<string, StateValue> fields) => Commands.Add(command);
        public void ScheduleDestroy(long buff) => Commands.Add("destroy-scheduled");
        internal void Late() { LateCalls += LateListeners; }
    }

    private IEnumerator BuffCase()
    {
        yield return BuffTransportCase();
        yield return BuffCreationCase();
        yield return CompiledBuffCase();
        var player = (StatusManager)FightPlayer.Instance.Status;
        var enemy = (StatusManager)EnemyManager.Instance.enemyList.First().Status;
        player.AddBuff("buff_VowPower", 3);
        yield return Until(() => player.GetBuff("buff_VowPower") != null, "native buff creation");
        yield return Stable();
        var buff = (BuffItem)player.GetBuff("buff_VowPower");
        var config = (DataConfig)buff.buffConfig.dataConfig;
        var executor = (ScriptExecutor)config.scriptExecutor;
        var source = player.InstanceId + "buff_VowPower";
        var owner = new object(); var levelEvent = "buff_VowPowerOnLevelChange" + player.InstanceId;
        var levels = new List<int>(); var nativeLate = 0; var nativeClearCallbacks = 0;
        // This controlled instance override verifies framework ordering and reentry;
        // it is not exported as a certified native content implementation.
        var data = new Dictionary<string,string>(config.data) { ["ClearScript"] = "controlled-clear-order-fixture" }; config.data = data;
        executor.ScriptDict["ClearScript"] = (Action<ScriptExecutor>)(_ =>
        {
            if (!buff.HasClear || !ReferenceEquals(player.GetBuff("buff_VowPower"), buff)) throw new InvalidOperationException("Native clear callback sees the wrong lifetime phase.");
            nativeClearCallbacks++; buff.ClearBuff();
            Singleton<EventCenter>.Instance.AddEventListener("aura-fixture-late-buff", () => nativeLate++, executor);
        });
        Singleton<EventCenter>.Instance.AddEventListener(levelEvent, () => levels.Add(buff.buffConfig.Level), owner);
        void Contributions()
        {
            player.dynamicVariables["auraFixture"] = 3.5f; enemy.dynamicVariables["auraFixture"] = 6.5f;
            player.dynamicVariablesLog[source] = new Dictionary<string,float> { ["auraFixture"] = .5f };
            enemy.dynamicVariablesLog[source] = new Dictionary<string,float> { ["auraFixture"] = 1.5f };
        }
        (SnapshotBuilder State, BuffEffects Effects, NativeBuffLifecycle Controller) Start(BattleCaptureResult capture)
        {
            var state = capture.Snapshot.Fork();
            var entity = state.Entities.Values.Single(x => x.Kind == EntityKind.Buff && x.Fields["BuffId"].AsText() == "buff_VowPower");
            var definitions = capture.Document.Definitions.ToDictionary(x => x.Key, x => (IReadOnlyDictionary<string,string>)x.Value.Data);
            var hooks = new BuffEffects { State = state, BuffId = entity.Id, ExecutorId = state.Entities[entity.Fields["config"].AsReference()].Fields["executor"].AsReference(), Source = source };
            var controller = new NativeBuffLifecycle(state, definitions, hooks); hooks.Controller = controller;
            return (state, hooks, controller);
        }
        void CompareContributions(SnapshotBuilder expected)
        {
            foreach (var unit in new[] { player, enemy })
            {
                var model = expected.Entities.Values.Single(x => x.Kind == EntityKind.Unit && x.Fields["unit/InstanceId"].AsText() == unit.InstanceId);
                if (model.Fields["status/dynamic/auraFixture"].AsFloat32() != unit.dynamicVariables["auraFixture"] || unit.dynamicVariablesLog[source].Count != 0 ||
                    expected.Entities[model.Fields["status/contributions/" + source].AsReference()].Fields["count"].AsInt32() != 0)
                    throw new InvalidOperationException("Native contribution cleanup differs.");
            }
        }
        try
        {
            Contributions();
            ((BuffItemConfig)buff.buffConfig).ReducePerAttacked = 2;
            var before = Capture("buff-level-before"); var simulation = Start(before);
            var battle = before.Snapshot.Entities.Single(x => x.Kind == EntityKind.Battle);
            Check(battle.Fields["listeners/" + levelEvent].AsReferences().Count == 2, "buff fixture has only the declared native level callbacks");
            var oldStack = config.Vars["stack"];
            simulation.Controller.SetLevel(simulation.Effects.BuffId, 4); buff.buffConfig.Level = 4;
            CompareContributions(simulation.State);
            Check(buff.buffConfig.Level == simulation.State.Entities[simulation.Effects.BuffId].Fields["level"].AsInt32() && config.Vars["stack"] == oldStack && levels.SequenceEqual(new[] { 4 }),
                "native buff level event reverses contributions without rewriting cached stack");
            var result = simulation.Controller.DurationCheck(simulation.Effects.BuffId, "ReducePerAttacked");
            var actual = ((BuffItemConfig)buff.buffConfig).DurationCheck("ReducePerAttacked");
            Check(result == actual && !actual && buff.buffConfig.Level == 2 && levels.SequenceEqual(new[] { 4, 2 }), "native buff duration uses the level setter and returns false");
            Contributions(); before = Capture("buff-clear-before"); simulation = Start(before);
            simulation.Controller.Clear(simulation.Effects.BuffId); simulation.Controller.Clear(simulation.Effects.BuffId);
            buff.ClearBuff(); buff.ClearBuff();
            CompareContributions(simulation.State);
            simulation.Effects.Late(); Singleton<EventCenter>.Instance.EventTrigger("aura-fixture-late-buff", fromNetwork: true);
            Check(nativeClearCallbacks == 1 && player.GetBuff("buff_VowPower") == null && simulation.State.Entities[simulation.State.Entities[simulation.Effects.BuffId].OwnerId].Fields["buffs"].AsReferences().All(id => id != simulation.Effects.BuffId) &&
                simulation.Effects.ClearCalls == 1 && nativeLate == 1 && simulation.Effects.LateCalls == 1,
                "native buff clear is reentrant-safe and retains callbacks registered by ClearScript until destruction");
            yield return Until(() => buff == null, "native buff destruction");
            simulation.Controller.Destroy(simulation.Effects.BuffId);
            simulation.Effects.Late(); Singleton<EventCenter>.Instance.EventTrigger("aura-fixture-late-buff", fromNetwork: true);
            Check(nativeLate == 1 && simulation.Effects.LateCalls == 1 && simulation.Effects.ClearCalls == 2, "native buff destruction clears newly registered callbacks again");
            details["buffLifecycleCommands"] = simulation.Effects.Commands.ToArray();
        }
        finally
        {
            Singleton<EventCenter>.Instance.Clear(owner); Singleton<EventCenter>.Instance.Clear(executor);
            player.dynamicVariables.Remove("auraFixture"); enemy.dynamicVariables.Remove("auraFixture");
            player.dynamicVariablesLog.Remove(source); enemy.dynamicVariablesLog.Remove(source);
        }
        yield return Stable();
        Capture("buff-lifecycle-after");
    }
}
