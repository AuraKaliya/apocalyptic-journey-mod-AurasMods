using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

internal static partial class NativeActionComparison
{
    private static BattleSnapshot NormalizeExecutableCallbacks(BattleSnapshot snapshot, IReadOnlyList<RuleProgram> source)
    {
        var programs = source.Concat(NativeBuffPrograms.All).Concat(NativeActionPrograms.All).GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => {
            if (g.Select(p => p.Fingerprint).Distinct().Count() != 1) throw new InvalidOperationException("Comparison program bundle differs."); return g.First(); }, StringComparer.Ordinal);
        var state = snapshot.Fork();
        foreach (var callback in snapshot.Entities.Where(e => e.Definition == "native:Delegate" && !e.Fields["static"].AsBoolean()))
        {
            var assembly = callback.Fields["assembly"].AsText(); var method = callback.Fields["method"].AsText();
            var known = assembly == "Witch" && (method == "BuffItem.<BuffProcess>b__23_0" || method == "BuffItem.EffectAnimation" ||
                method == "ScriptExecutor+<>c__DisplayClass38_0.<AddEvent>b__0" || method == "ScriptExecutor+<>c__DisplayClass39_0.<AddTempEvent>b__0");
            if (assembly == "AllScripts" && callback.Fields.TryGetValue("moduleMvid", out var module) && callback.Fields.TryGetValue("metadataToken", out var token))
                known = programs.ContainsKey("cil:callback/" + module.AsText() + "/" + token.AsInt32() + "/" + method);
            if (known) _ = CilHeap.Resolve(state, callback.Id, programs);
        }
        foreach (var listener in state.Entities.Values.Where(e => e.Kind == EntityKind.Listener).ToArray())
        {
            if (!listener.Fields.TryGetValue("callback", out var reference) || state.Entities[reference.AsReference()].Definition != "cil:delegate/v1") continue;
            var callback = CilHeap.Resolve(state, reference.AsReference(), programs);
            if (callback.Arity != 0) throw new NotSupportedException("Typed listener comparison needs its payload contract.");
            var fields = listener.Fields.Where(p => !p.Key.StartsWith("rule/", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value);
            fields["method"] = StateValue.Text(callback.Program.ContinuationKey); fields["assembly"] = StateValue.Text("aura.rule-program");
            state.Entities[listener.Id] = new StateEntity(listener.Id, listener.Kind, listener.Definition, listener.OwnerId, listener.Lifetime, fields);
        }
        return state.Build();
    }
    private static void NameNewEntities(BattleSnapshot snapshot, BattleSnapshot source, Dictionary<long, string> names)
    {
        var previous = new HashSet<long>(source.Entities.Select(e => e.Id)); var entities = snapshot.Entities.ToDictionary(e => e.Id);
        foreach (var id in names.Keys.ToArray()) if (!previous.Contains(id) && names[id] == "id/" + id) names[id] = "";
        var queue = new Queue<long>(names.Where(p => p.Value.Length != 0).OrderBy(p => p.Value, StringComparer.Ordinal).Select(p => p.Key)); var visited = new HashSet<long>();
        void Discover(long id, string path)
        { if (id == 0) return; if (!names.ContainsKey(id)) throw new InvalidOperationException("Unrepresented comparison reference."); if (names[id].Length == 0) names[id] = path; queue.Enqueue(id); }
        while (queue.Count > 0)
        {
            var id = queue.Dequeue(); if (!visited.Add(id)) continue;
            var entity = entities[id];
            foreach (var field in entity.Fields.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (field.Value.Kind == StateValueKind.EntityReference) Discover(field.Value.AsReference(), names[id] + "/" + field.Key);
                else if (field.Value.Kind == StateValueKind.ReferenceList)
                    for (var i = 0; i < field.Value.AsReferences().Count; i++) Discover(field.Value.AsReferences()[i], names[id] + "/" + field.Key + "/" + i);
            }
            Discover(entity.OwnerId, names[id] + "/owner");
        }
        if (names.Values.Any(string.IsNullOrEmpty)) throw new InvalidOperationException("New comparison entities lack a stable root path.");
    }
}
