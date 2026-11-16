using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Product-owned common BUFF program host. Content and every atomic external effect must be explicitly bound.</summary>
public sealed class NativeBuffEnvironment : INativeBuffRuntimeHost
{
    private readonly Dictionary<string, RuleProgram> programs;
    private readonly Dictionary<string, JObject> bindings;
    private readonly NativeBuffCatalogue catalogue;
    private readonly INativeBuffRuntimeHost effects;
    private readonly KeyValuePair<string, RulePrimitive>[] primitives;
    public NativeBuffEnvironment(RuleArchiveCandidate archive, INativeBuffRuntimeHost effects, Func<SnapshotBuilder, INativeScriptCombatEffects> combat)
    {
        this.effects = effects; catalogue = NativeBuffCatalogue.Read(archive); var transport = NativeBuffTransport.Read(archive);
        programs = archive.Programs.Concat(NativeBuffPrograms.All).Concat(NativeVitalPrograms.All).Concat(NativeRoleWatchers.Programs).GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => {
            if (g.Select(p => p.Fingerprint).Distinct().Count() != 1) throw new InvalidOperationException("BUFF framework program content changed."); return g.First();
        }, StringComparer.Ordinal);
        bindings = Encoding.UTF8.GetString(archive.Files["coverage.jsonl"].ToArray()).Split('\n').Where(s => s.Length > 0).Select(JObject.Parse)
            .Where(r => ((string)r["id"]!).StartsWith("binding:", StringComparison.Ordinal)).ToDictionary(r => (string)r["id"]!, StringComparer.Ordinal);
        primitives = NativeScalarPrimitives.All.Concat(new NativeBuffRuntime(catalogue, this).Bindings).Concat(new NativeScriptBuffRuntime(catalogue, transport).Bindings)
            .Concat(transport.Bindings).Concat(NativeRoleWatchers.Bindings).Concat(NativeScriptCombatPrimitives.Bind(combat)).Concat(NativeVitalRuntime.Bind(combat)).Concat(NativeHitRuntime.Bind(combat)).Concat(NativeScriptDamageRuntime.Bind(combat)).Concat(NativeScriptDefenceRuntime.Bind(combat)).ToArray();
    }
    public EventRuleMachine Start(BattleSnapshot state, string operation, long owner, params StateValue[] arguments) =>
        EventRuleMachine.StartProgram(state, CapturedEventRegistry.ReadAll(state.Fork()), programs.Values, NativeBuffPrograms.Prefix + operation, owner, arguments, primitives);
    public EventRuleMachine Restore(BattleSnapshot state) => EventRuleMachine.Restore(state, programs.Values, primitives);
    public string ResolveScript(SnapshotBuilder state, long config, string phase)
    {
        var definition = state.Entities[config].Fields["definitionId"].AsText(); var id = "native:" + definition + "/" + phase;
        if (!programs.ContainsKey(id)) throw new NotSupportedException("Unbound BUFF content program: " + id);
        if (!bindings.TryGetValue("binding:Buff/" + definition + "/" + phase, out var binding)) throw new NotSupportedException("Missing frozen BUFF dispatch binding.");
        var executorId = state.Entities[config].Fields["executor"].AsReference(); var executor = state.Entities[executorId];
        if (!executor.Fields.ContainsKey("program/" + phase) && binding["method"] is JObject method)
        {
            if ((string?)method["assembly"] != "AllScripts" || method["targetType"]?.Type != JTokenType.Null || (int?)method["invocationCount"] != 1)
                throw new NotSupportedException("Unbound BUFF script cache method.");
            var name = (string)method["type"]! + "." + (string)method["method"]!;
            var callback = NativeScriptDelegate.GetOrCreate(state, name);
            state.Entities[executorId] = executor.WithField("program/" + phase, StateValue.Reference(callback));
        }
        return id;
    }
    public void PrepareCreate(SnapshotBuilder state, long owner, NativeBuffDefinition definition) => effects.PrepareCreate(state, owner, definition);
    public void Present(SnapshotBuilder state, string phase, long buff) => effects.Present(state, phase, buff);
    public void Enqueue(SnapshotBuilder state, string command, long owner, IReadOnlyDictionary<string, StateValue> fields) => effects.Enqueue(state, command, owner, fields);
    public void ClearWatchers(SnapshotBuilder state, long executor) => NativeRoleWatchers.Clear(state, executor);
    public void ScheduleDestroy(SnapshotBuilder state, long buff) => effects.ScheduleDestroy(state, buff);
}
