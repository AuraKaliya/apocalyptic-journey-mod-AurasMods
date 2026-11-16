using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore;

public static class SnapshotDiff
{
    public static IReadOnlyList<string> Compare(BattleSnapshot expected, BattleSnapshot actual)
    {
        if (expected == null || actual == null) throw new ArgumentNullException(nameof(expected));
        var left = Flatten(expected); var right = Flatten(actual);
        return left.Keys.Union(right.Keys, StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
            .Where(key => !left.TryGetValue(key, out var a) || !right.TryGetValue(key, out var b) || a != b).ToArray();
    }

    private static Dictionary<string, string> Flatten(BattleSnapshot s)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["rules/universe"] = s.Rules.UniverseHash, ["rules/encoding"] = s.Rules.EncodingHash,
            ["rules/scenario"] = s.Rules.ScenarioHash, ["boundary"] = s.Boundary.ToString()
        };
        foreach (var entity in s.Entities)
        {
            var path = "entity/" + entity.Id.ToString(CultureInfo.InvariantCulture) + "/";
            result[path + "kind"] = entity.Kind.ToString(); result[path + "definition"] = entity.Definition;
            result[path + "owner"] = entity.OwnerId.ToString(CultureInfo.InvariantCulture); result[path + "lifetime"] = entity.Lifetime.ToString();
            AddFields(result, path + "field/", entity.Fields);
        }
        foreach (var zone in s.Zones) result["zone/" + zone.OwnerId.ToString(CultureInfo.InvariantCulture) + "/" + zone.Kind] = Refs(zone.Cards);
        foreach (var random in s.RandomStreams)
        {
            result["random/" + random.Id + "/algorithm"] = random.Algorithm;
            result["random/" + random.Id + "/bytes"] = Convert.ToBase64String(random.State.ToArray());
        }
        foreach (var pair in s.RandomAliases) result["random-alias/" + Escape(pair.Key)] = pair.Value.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < s.Frames.Count; i++)
        {
            var frame = s.Frames[i]; var path = "frame/" + i + "/";
            result[path + "id"] = frame.Id.ToString(CultureInfo.InvariantCulture); result[path + "program"] = frame.Program;
            result[path + "pc"] = frame.Instruction.ToString(CultureInfo.InvariantCulture); result[path + "owner"] = frame.OwnerId.ToString(CultureInfo.InvariantCulture);
            result[path + "parent-action"] = frame.ParentActionId;
            AddFields(result, path + "local/", frame.Locals); AddFields(result, path + "committed/", frame.CommittedEffects);
            if (frame.Prompt == null) continue;
            result[path + "prompt/id"] = frame.Prompt.Id.ToString(CultureInfo.InvariantCulture);
            result[path + "prompt/candidates"] = Refs(frame.Prompt.Candidates); result[path + "prompt/selected"] = Refs(frame.Prompt.Selected);
            result[path + "prompt/limits"] = frame.Prompt.Minimum + ":" + frame.Prompt.Maximum;
            result[path + "prompt/ordered"] = frame.Prompt.Ordered.ToString(); result[path + "prompt/cancel"] = frame.Prompt.CanCancel.ToString();
        }
        return result;
    }
    private static void AddFields(Dictionary<string, string> result, string prefix, IReadOnlyDictionary<string, StateValue> fields)
    {
        foreach (var pair in fields) result[prefix + Escape(pair.Key)] = Value(pair.Value);
    }
    private static string Value(StateValue v)
    {
        switch (v.Kind)
        {
            case StateValueKind.Boolean: return "bool:" + v.AsBoolean();
            case StateValueKind.Int32: return "i32:" + v.AsInt32().ToString(CultureInfo.InvariantCulture);
            case StateValueKind.Int64: return "i64:" + v.AsInt64().ToString(CultureInfo.InvariantCulture);
            case StateValueKind.Float64:return "f64:"+v.AsFloat64Bits().ToString("X16",CultureInfo.InvariantCulture);
            case StateValueKind.Float32: return "f32:" + v.AsFloat32Bits().ToString("X8", CultureInfo.InvariantCulture);
            case StateValueKind.Text: case StateValueKind.Symbol: return v.Kind + ":" + v.AsText();
            case StateValueKind.EntityReference: return "ref:" + v.AsReference().ToString(CultureInfo.InvariantCulture);
            case StateValueKind.ReferenceList: return "refs:" + Refs(v.AsReferences());
            default: throw new ArgumentOutOfRangeException();
        }
    }
    private static string Refs(IEnumerable<long> ids) => string.Join(",", ids.Select(x => x.ToString(CultureInfo.InvariantCulture)));
    private static string Escape(string key) => key.Replace("~", "~0").Replace("/", "~1");
}
