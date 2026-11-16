using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Newtonsoft.Json.Linq;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator LiteralProgramComparison(BattleSnapshot original, RuleArchiveCandidate candidate)
    {
        var programs = candidate.Programs.Where(x => x.Parameters.SequenceEqual(new[] { "config" })).ToDictionary(x => x.Id, StringComparer.Ordinal);
        var coverage = Encoding.UTF8.GetString(candidate.Files["coverage.jsonl"].ToArray()).Split('\n').Select(JObject.Parse).ToArray();
        var registry = (IDictionary)typeof(ScriptExecutor).GetField("AllScriptDict", All)!.GetValue(null);
        var baseline = NativeInventory();
        var count = 0; var assignments = 0;
        var observations = new List<object>();
        var requiresBattleHost = new List<string>();
        foreach (var binding in coverage.Where(x => x["loweredProgram"]?.Type == JTokenType.String && programs.ContainsKey((string)x["loweredProgram"]!)))
        {
            var id = (string)binding["loweredProgram"]!;
            if (programs[id].Instructions.Any(op => op.Code == RuleCode.BindDelegate || op.Code == RuleCode.Event || op.Code == RuleCode.Call && op.Key.StartsWith("native:framework/", StringComparison.Ordinal) || op.Code == RuleCode.Invoke && (op.Key.StartsWith("native.combat.", StringComparison.Ordinal) || op.Key.StartsWith("native.events.", StringComparison.Ordinal) || op.Key == "native.int-map.set" || op.Key == "native.cil.get-buff" || op.Key == "native.cil.buff-level")))
            { requiresBattleHost.Add(id); continue; }
            var parts = ((string)binding["id"]!).Substring("binding:".Length).Split('/');
            var type = (DataType)Enum.Parse(typeof(DataType), parts[0]);
            var config = new DataConfig(parts[1], type);
            config.scriptExecutor.Self = FightPlayer.Instance.Status;
            // Preserve native defaults while testing replacement of pre-existing values.
            config.Vars["BaseScript"] = "literal-test-before";
            config.Vars["DesVal1"] = "17";
            var state = original.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
            var configId = state.Entities.Keys.Max() + 1;
            var executorId = configId + 1;
            var localPlayer = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle).Fields["localPlayer"].AsReference();
            var fields = config.Vars.ToDictionary(x => "vars/" + x.Key, x => StateValue.Text(x.Value));
            fields["executor"] = StateValue.Reference(executorId);
            fields["definitionId"] = StateValue.Text(parts[1]); fields["dataType"] = StateValue.Text(parts[0]);
            state.Entities.Add(configId, new StateEntity(configId, EntityKind.StateBlock, "native:literal-test-config", 0, StateLifetime.Instance,
                fields));
            state.Entities.Add(executorId, new StateEntity(executorId, EntityKind.StateBlock, "native:ScriptExecutor", configId, StateLifetime.Instance,
                new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(configId), ["Self"] = StateValue.Reference(localPlayer), ["Target"] = StateValue.Reference(0), ["ObjectList"] = StateValue.Reference(executorId+1) }));
            state.Entities.Add(executorId+1,new StateEntity(executorId+1,EntityKind.StateBlock,NativeStatusLists.Definition,configId,StateLifetime.Instance,
                new Dictionary<string,StateValue>{["items"]=StateValue.References(Array.Empty<long>()),["version"]=StateValue.Int32((int)typeof(List<IStatusManager>).GetField("_version",All)!.GetValue(config.scriptExecutor.Object))}));
            var program = programs[id];
            var machine = RuleMachine.Start(state.Build(), new[] { program }, program.Id, configId, new[] { StateValue.Reference(configId) }, "literal-native-comparison", NativeScalarPrimitives.All);
            var result = machine.Advance(4096);
            if (result.Kind != RuleAdvanceKind.Completed && result.Kind != RuleAdvanceKind.Faulted) throw new InvalidOperationException(id + ": " + result.Detail);
            // Only whole-method compiled scalar effects are admitted. Native faults
            // must match their VM counterpart and retain identical preceding writes.
            var executor = (ScriptExecutor)config.scriptExecutor;
            var callback = executor.ScriptDict.TryGetValue(parts[2], out var cached) ? cached : registry[(string)binding["compiledKey"]!] as Delegate;
            Exception? nativeFault = null;
            if ((string)binding["dispatch"]! == "empty")
            {
                if (callback != null || config.data[parts[2]].Length != 0 || program.Instructions.Count != 1)
                    throw new InvalidOperationException("Empty native binding changed before comparison: " + id);
                executor.RunScript(parts[2]);
            }
            else
            {
                if (callback == null || !NativeValueProgramLowerer.TryLower(id, callback, out var current, out var reason) || current!.Fingerprint != program.Fingerprint)
                    throw new InvalidOperationException("Native binding changed before comparison: " + id);
                try { ((Action<ScriptExecutor>)callback)(executor); } catch (Exception error) { nativeFault = error; }
            }
            if ((nativeFault == null) != (result.Kind == RuleAdvanceKind.Completed) || nativeFault != null && nativeFault.GetType().FullName != result.FaultType)
                throw new InvalidOperationException("Native/VM fault differs: " + id + "; native=" + nativeFault + "; VM=" + result.FaultType + ":" + result.Detail);
            var expected = machine.Snapshot().Entities.Single(x => x.Id == configId).Fields.Where(x => x.Key.StartsWith("vars/", StringComparison.Ordinal)).ToDictionary(x => x.Key, x => x.Value);
            if (expected.Count != config.Vars.Count || config.Vars.Any(x => !expected.TryGetValue("vars/" + x.Key, out var value) || value.AsText() != x.Value))
                throw new InvalidOperationException("Native literal program differs: " + id);
            long Unit(IStatusManager? unit) => unit == null ? 0 : state.Entities.Values.Single(x => x.Kind == EntityKind.Unit && x.Fields["unit/InstanceId"].AsText() == unit.InstanceId).Id;
            var predictedExecutor = machine.Snapshot().Entities.Single(x => x.Id == executorId);
            var predictedList=machine.Snapshot().Entities.Single(x=>x.Id==predictedExecutor.Fields["ObjectList"].AsReference());
            if(predictedList.Fields["version"].AsInt32()!=(int)typeof(List<IStatusManager>).GetField("_version",All)!.GetValue(executor.Object))throw new InvalidOperationException("Native scalar list mutation version differs: "+id);
            if (!machine.Snapshot().Entities.Single(x=>x.Id==predictedExecutor.Fields["ObjectList"].AsReference()).Fields["items"].AsReferences().SequenceEqual(executor.Object.Select(Unit)) || predictedExecutor.Fields["Target"].AsReference() != Unit(executor.Target))
                throw new InvalidOperationException("Native scalar program target state differs: " + id);
            var writes = program.Instructions.Count(x => x.Code == RuleCode.WriteField || x.Code == RuleCode.Invoke && x.Key == "native.cil.vars-set");
            observations.Add(new { id, program.Fingerprint, writes, outcome = result.Kind.ToString(), faultType = result.FaultType }); count++; assignments += writes;
            if (count % 100 == 0) yield return null;
        }
        Check(count > 500 && assignments > 0 && NativeInventory() == baseline, "every compiled scalar script matches native results or faults without changing the battle");
        // A real complex body must be rejected as a whole, not partially lowered.
        var complex = (Delegate)registry["careercard_23_UseScript"];
        Check(!NativeValueProgramLowerer.TryLower("native:careercard_23/UseScript", complex, out _, out _), "unadapted native IL cannot become a partial executable program");
        details["literalProgramComparisons"] = new { count, assignments, observations, requiresBattleHost };
    }
}
