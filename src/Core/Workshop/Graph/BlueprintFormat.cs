using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Workshop;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop.Graph;

internal static class BlueprintFormat
{
    private static double Number(JToken obj, string field, double fallback)
    {
        if (obj[field] == null) return fallback;
        if (obj[field]!.Type is not (JTokenType.Float or JTokenType.Integer)) throw new InvalidDataException("蓝图数字字段损坏 " + field);
        double n = (double)obj[field]!;
        if (!double.IsFinite(n)) throw new InvalidDataException("蓝图数字不是有限值 " + field);
        return n;
    }
    private static bool Flag(JToken obj, string field, bool fallback = false) => obj[field] == null ? fallback :
        obj[field]!.Type == JTokenType.Boolean ? (bool)obj[field]! : throw new InvalidDataException("蓝图布尔字段损坏 " + field);
    private static string Text(JToken obj, string field, string fallback = "") =>
        obj[field] == null ? fallback : WorkFormat.RequiredText(obj, field);

    internal static JObject Write(WorkBlueprint graph, bool canonical)
    {
        if (graph.Nodes == null || graph.Nodes.Any(n => n == null || n.Numbers == null || n.Numbers.Values.Any(v => v == null)) ||
            graph.Edges == null || graph.Edges.Any(e => e == null) || graph.Groups == null || graph.Groups.Any(g => g == null) ||
            graph.Nodes.Count > 1024 || graph.Edges.Count > 4096 || graph.Groups.Count > 128)
            throw new InvalidDataException("蓝图节点、连线或分组清单超出范围。");
        IEnumerable<WorkBlueprintNode> nodes = graph.Nodes;
        IEnumerable<WorkEdge> edges = graph.Edges;
        IEnumerable<WorkBlueprintGroup> groups = graph.Groups;
        if (canonical)
        {
            nodes = nodes.OrderBy(n => n.Id, StringComparer.Ordinal);
            edges = edges.OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.Output, StringComparer.Ordinal)
                .ThenBy(e => e.To, StringComparer.Ordinal).ThenBy(e => e.Input, StringComparer.Ordinal);
            groups = groups.OrderBy(g => g.Id, StringComparer.Ordinal);
        }
        return new JObject
        {
            ["version"] = 2, ["targeted"] = graph.Targeted,
            ["nodes"] = new JArray(nodes.Select(n => new JObject { ["id"] = n.Id, ["type"] = n.TypeId, ["version"] = n.Version,
                ["actor"] = n.Actor, ["status"] = n.StatusId, ["label"] = n.Label, ["variable"] = n.VariableName,
                ["x"] = n.X, ["y"] = n.Y, ["width"] = n.NoteWidth, ["height"] = n.NoteHeight, ["group"] = n.Group,
                ["numbers"] = new JObject(n.Numbers.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new JProperty(p.Key,
                    new JObject { ["value"] = p.Value.Value, ["filled"] = p.Value.Filled, ["ratio"] = p.Value.Ratio, ["percent"] = p.Value.Percent }))) })),
            ["edges"] = new JArray(edges.Select(e => new JObject { ["from"] = e.From, ["output"] = e.Output, ["to"] = e.To, ["input"] = e.Input })),
            ["groups"] = new JArray(groups.Select(g => new JObject { ["id"] = g.Id, ["name"] = g.Name, ["collapsed"] = g.Collapsed }))
        };
    }

    internal static WorkBlueprint Read(JToken token)
    {
        if (token is not JObject || WorkFormat.Integer(token, "version") != 2) throw new InvalidDataException("不支持此节点图版本。");
        var list = WorkFormat.Array(token, "nodes");
        var edges = WorkFormat.Array(token, "edges");
        var groups = token["groups"] == null ? new JArray() : WorkFormat.Array(token, "groups");
        if (list.Count > 1024 || edges.Count > 4096 || groups.Count > 128) throw new InvalidDataException("蓝图节点、连线或分组清单超出范围。");
        var graph = new WorkBlueprint { Targeted = Flag(token, "targeted", true) };
        // Loading must yield an addressable canvas. Unfinished wiring, missing
        // providers and other repairable gameplay errors belong to ValidateDraft.
        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in list)
        {
            if (n is not JObject) throw new InvalidDataException("蓝图包含损坏的节点。");
            var node = new WorkBlueprintNode { Id = WorkFormat.RequiredText(n, "id"), TypeId = WorkFormat.RequiredText(n, "type"),
                Version = WorkFormat.Integer(n, "version"), Actor = Text(n, "actor", "Self"), StatusId = Text(n, "status"),
                Label = Text(n, "label"), VariableName = Text(n, "variable"), X = Number(n, "x", 0), Y = Number(n, "y", 0),
                NoteWidth = Number(n, "width", 320), NoteHeight = Number(n, "height", 160), Group = Text(n, "group") };
            if (!BlueprintPalette.Identifier(node.Id) || !nodeIds.Add(node.Id))
                throw new InvalidDataException("蓝图节点标识无效或重复。");
            if (string.IsNullOrWhiteSpace(node.TypeId)) throw new InvalidDataException("蓝图节点缺少类型。");
            if (Math.Abs(node.X) > 1_000_000 || Math.Abs(node.Y) > 1_000_000)
                throw new InvalidDataException("蓝图节点位置超出画布范围。");
            if (node.TypeId == "node.Note" && (node.NoteWidth is < 180 or > 1400 || node.NoteHeight is < 96 or > 1400))
                throw new InvalidDataException("蓝图注释尺寸无效，宽度应为 180–1400，高度应为 96–1400。");
            if (n["numbers"] != null)
            {
                if (n["numbers"] is not JObject numbers || numbers.Count > 3) throw new InvalidDataException("节点数字端口无效。");
                foreach (var p in numbers.Properties())
                {
                    if (p.Name is not ("a" or "b" or "c") || p.Value is not JObject value || value["value"] == null)
                        throw new InvalidDataException("节点数字值或端口无效。");
                    node.Numbers.Add(p.Name, new WorkOperand { Value = Number(value, "value", 0), Filled = Flag(value, "filled"),
                        Ratio = Flag(value, "ratio"), Percent = Flag(value, "percent") });
                }
            }
            graph.Nodes.Add(node);
        }
        foreach (var e in edges)
        {
            if (e is not JObject) throw new InvalidDataException("蓝图包含损坏的连线。");
            var edge = new WorkEdge { From = WorkFormat.RequiredText(e, "from"), To = WorkFormat.RequiredText(e, "to"),
                Input = WorkFormat.RequiredText(e, "input"), Output = WorkFormat.RequiredText(e, "output") };
            if (!BlueprintPalette.Identifier(edge.From) || !BlueprintPalette.Identifier(edge.To) ||
                string.IsNullOrWhiteSpace(edge.Input) || string.IsNullOrWhiteSpace(edge.Output))
                throw new InvalidDataException("蓝图连线缺少有效的节点或端口。");
            graph.Edges.Add(edge);
        }
        var groupIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in groups)
        {
            if (g is not JObject) throw new InvalidDataException("蓝图包含损坏的分组。");
            var group = new WorkBlueprintGroup { Id = WorkFormat.RequiredText(g, "id"), Name = WorkFormat.RequiredText(g, "name"),
                Collapsed = Flag(g, "collapsed") };
            if (!BlueprintPalette.Identifier(group.Id) || !groupIds.Add(group.Id))
                throw new InvalidDataException("蓝图分组标识无效或重复。");
            graph.Groups.Add(group);
        }
        return graph;
    }
}
