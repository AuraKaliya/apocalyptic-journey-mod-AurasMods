using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Imports already captured native closure graphs without native objects or calls. Unknown layouts stay unsupported.</summary>
public static class CilCapturedHeap
{
    public static void ImportDelegate(SnapshotBuilder state, long id, IReadOnlyList<RuleProgram> programs)
    {
        var staged = state.Build().Fork();
        var layouts = programs.SelectMany(p => p.Instructions).Where(o => o.Code == RuleCode.HeapRead || o.Code == RuleCode.HeapWrite || o.Code == RuleCode.HeapNew)
            .Select(o => CilHeapLayout.Decode(o.Value!.AsText())).Concat(CilStaticCells.Layouts(programs)).GroupBy(l => l.Fingerprint).Select(g => g.First()).ToArray();
        var visited = new HashSet<long>();
        void Closure(long target)
        {
            if (!visited.Add(target)) return;
            var value = staged.Entities[target];
            if (value.Definition.StartsWith("cil:heap/", StringComparison.Ordinal)) return;
            if (value.Definition != "native:Closure") throw new NotSupportedException("Unbound native delegate target.");
            var layout = layouts.SingleOrDefault(l => l.Type.Split(',')[0] == value.Fields["type"].AsText()) ?? throw new NotSupportedException("Captured closure layout is not in the frozen program bundle.");
            if (value.Fields.Count != layout.Fields.Count + 1) throw new NotSupportedException("Captured closure contains flattened or unsupported fields.");
            var fields = new Dictionary<string, StateValue> { ["clrType"] = StateValue.Text(layout.Type), ["layout"] = StateValue.Symbol(layout.Fingerprint) };
            foreach (var field in layout.Fields)
            {
                if (!value.Fields.TryGetValue(field.Name, out var item)) throw new NotSupportedException("Missing captured field: " + field.Name);
                if (item.Kind != field.Kind && !(field.Kind == StateValueKind.Text && item.Kind == StateValueKind.EntityReference && item.AsReference() == 0))
                    throw new NotSupportedException("Captured field type differs: " + field.Name);
                if (item.Kind == StateValueKind.EntityReference && item.AsReference() != 0 && staged.Entities[item.AsReference()].Definition == "native:Closure") Closure(item.AsReference());
                fields.Add("field/" + field.Name, item);
            }
            staged.Entities[target] = new StateEntity(target, EntityKind.StateBlock, layout.Definition, 0, StateLifetime.Instance, fields);
        }
        var callback = staged.Entities[id];
        if (callback.Definition == "cil:delegate/v1") { _ = CilHeap.Resolve(staged, id, programs.ToDictionary(p => p.Id)); return; }
        if (callback.Definition != "native:Delegate" || callback.Fields["assembly"].AsText() != "AllScripts" || callback.Fields.ContainsKey("invocation") || callback.Fields["static"].AsBoolean())
            throw new NotSupportedException("Unbound captured delegate kind.");
        if (!callback.Fields.TryGetValue("moduleMvid", out var module) || !callback.Fields.TryGetValue("metadataToken", out var token))
            throw new NotSupportedException("Legacy capture lacks executable delegate content identity.");
        var identity = "cil:callback/" + module.AsText() + "/" + token.AsInt32() + "/" + callback.Fields["method"].AsText();
        var program = programs.SingleOrDefault(p => p.Id == identity)
            ?? throw new NotSupportedException("Captured delegate method is absent or ambiguous: " + identity);
        var receiver = callback.Fields["target"].AsReference(); Closure(receiver);
        staged.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "cil:delegate/v1", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["program"] = StateValue.Symbol(program.Id), ["fingerprint"] = StateValue.Text(program.Fingerprint), ["target"] = StateValue.Reference(receiver), ["arity"] = StateValue.Int32(program.Parameters.Count - 1) });
        if (callback.Fields.TryGetValue("delegateType", out var signature)) staged.Entities[id] = staged.Entities[id].WithField("delegateType", signature);
        staged.Build();
        state.Entities.Clear(); foreach (var pair in staged.Entities) state.Entities.Add(pair.Key, pair.Value);
    }
}
