using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Only compiler-generated stateless singleton/delegate-cache cells. No arbitrary static initializer runs.</summary>
public static class CilStaticCells
{
    public const string FieldPrefix = "cil/static/";
    public static string Describe(CilHeapLayout layout, string typeKey, string fieldKey, bool singleton) => new JObject {
        ["layout"] = layout.Encode(), ["type"] = typeKey, ["field"] = fieldKey, ["singleton"] = singleton }.ToString(Newtonsoft.Json.Formatting.None);
    public static IEnumerable<CilHeapLayout> Layouts(IEnumerable<RuleProgram> programs) => programs.SelectMany(p => p.Instructions)
        .Where(i => i.Code == RuleCode.StaticRead || i.Code == RuleCode.StaticWrite).Select(i => CilHeapLayout.Decode((string)Metadata(i.Value!.AsText())["layout"]!));
    private static JObject Metadata(string descriptor)
    {
        var metadata = RuleProgramJson.StrictObject(Encoding.UTF8.GetBytes(descriptor), 65536); RuleProgramJson.Keys(metadata, "layout", "type", "field", "singleton");
        var typeKey = RuleProgramJson.Text(metadata, "type"); var field = RuleProgramJson.Text(metadata, "field");
        if (metadata["singleton"]?.Type != JTokenType.Boolean) throw new ArgumentException("Invalid compiler singleton flag."); var singleton = (bool)metadata["singleton"]!;
        if (CilHeapLayout.Decode(RuleProgramJson.Text(metadata, "layout")).Fields.Count != 0 || !field.StartsWith(typeKey + "/", StringComparison.Ordinal) || singleton && field != typeKey + "/<>9") throw new NotSupportedException("Unbound compiler static-cell descriptor.");
        return metadata;
    }
    public static StateValue Read(SnapshotBuilder state, string descriptor)
    {
        var metadata = Metadata(descriptor); var role = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        var fieldKey = FieldPrefix + (string)metadata["field"]!; var singletonKey = FieldPrefix + (string)metadata["type"]! + "/<>9";
        if (!role.Fields.TryGetValue(singletonKey, out var singleton))
        {
            var instance = CilHeap.Allocate(state, CilHeapLayout.Decode((string)metadata["layout"]!)); singleton = StateValue.Reference(instance);
            state.Entities[role.Id] = role.WithField(singletonKey, singleton); role = state.Entities[role.Id];
        }
        if (singleton.Kind != StateValueKind.EntityReference || singleton.AsReference() == 0) throw new NotSupportedException("The compiler singleton was replaced with an incompatible value.");
        var layout = CilHeapLayout.Decode((string)metadata["layout"]!); var owner = state.Entities[singleton.AsReference()];
        if (owner.Definition != layout.Definition && !(owner.Definition == "native:Closure" && owner.Fields["type"].AsText() == layout.Type.Split(',')[0])) throw new NotSupportedException("The compiler singleton layout changed.");
        if ((bool)metadata["singleton"]!) return singleton;
        return role.Fields.TryGetValue(fieldKey, out var cached) ? cached : StateValue.Reference(0);
    }
    public static void Write(SnapshotBuilder state, string descriptor, StateValue value)
    {
        var metadata = Metadata(descriptor);
        if ((bool)metadata["singleton"]! || value.Kind != StateValueKind.EntityReference || value.AsReference() != 0 && state.Entities[value.AsReference()].Definition != "cil:delegate/v1") throw new InvalidOperationException("Invalid compiler delegate cache write.");
        _ = Read(state, descriptor); var role = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        state.Entities[role.Id] = role.WithField(FieldPrefix + (string)metadata["field"]!, value);
    }
}
