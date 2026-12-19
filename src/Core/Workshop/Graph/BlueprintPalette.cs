using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;

namespace Aura.Core.Workshop.Graph;

internal static class BlueprintPalette
{
    private static readonly IReadOnlyDictionary<string, CardGraphNode> Templates = CardNodeCatalog.Library()
        .ToDictionary(CardNodeCatalog.Identity, StringComparer.Ordinal);
    internal static readonly IReadOnlyList<WorkNodeDefinition> Catalog = Array.AsReadOnly(Templates.Values.Select(node => new WorkNodeDefinition
    {
        TypeId = CardNodeCatalog.Identity(node), Title = CardNodeCatalog.Title(node), Category = CardNodeCatalog.Category(node),
        Description = CardNodeCatalog.Description(node), Version = node.Version, RequiresStatus = CardNodeCatalog.RequiresState(node),
        NumberUnit = node.Kind switch
        {
            CardNodeKind.Effect or CardNodeKind.Repeat => WorkNumberUnit.Amount,
            CardNodeKind.Value when node.ValueKind == CardValueKind.AsRatio => WorkNumberUnit.Amount,
            CardNodeKind.Value when node.ValueKind is CardValueKind.AsNumber or CardValueKind.PercentPoints => WorkNumberUnit.Ratio,
            _ => WorkNumberUnit.Either
        },
        DefaultActors = Array.AsReadOnly(CardNodeCatalog.ObjectDefaults(node).Select(value => value.ToString()).ToArray()),
        Ports = Array.AsReadOnly(CardNodeCatalog.Ports(node).Select(p => new WorkPort
        { Id = p.Id, Label = p.Name, Kind = (WorkPortKind)p.Type, Output = p.Output, Required = p.Required }).ToArray())
    }).ToArray());

    private static readonly IReadOnlyDictionary<string, WorkNodeDefinition> Definitions =
        Catalog.ToDictionary(d => d.TypeId, StringComparer.Ordinal);

    internal static WorkNodeDefinition? Definition(WorkBlueprintNode node) =>
        node.TypeId != null && Definitions.TryGetValue(node.TypeId, out var type) && type.Version == node.Version ? type : null;

    internal static bool Supports(WorkBlueprintNode node)
    {
        var type = Definition(node);
        return type != null && node.Label.Length <= 500 && node.VariableName.Length <= 32 && node.StatusId.Length <= 200 &&
            !node.StatusId.Any(char.IsControl) && (type.DefaultActors.Count != 0 ? type.DefaultActors.Contains(node.Actor) :
                Templates[node.TypeId].Subject.ToString() == node.Actor ||
                Templates[node.TypeId].Kind==CardNodeKind.PickFromSet && node.Actor==nameof(CardObjectKind.Friends)) &&
            node.Numbers.Values.All(v => double.IsFinite(v.Value) && Math.Abs(v.Value) <= 1_000_000 && (!v.Percent || v.Ratio));
    }

    internal static WorkBlueprintNode Create(string typeId, string id)
    {
        if (typeId == null || !Templates.TryGetValue(typeId, out var node)) throw new InvalidDataException("未登记节点类型 " + typeId);
        if (!Identifier(id)) throw new InvalidDataException("节点 ID 需要 1–100 个英文字母、数字、连字符或下划线。");
        var result = new WorkBlueprintNode
        {
            Id = id, TypeId = typeId, Version = node.Version, Actor = node.Subject.ToString(),
            Numbers = node.Numbers.ToDictionary(p => p.Key,
                p => new WorkOperand { Value = p.Value.Value, Filled = p.Value.IsSet, Ratio = p.Value.Kind == CardNumberKind.Ratio,
                    Percent = p.Value.Format == CardNumberFormat.Percent }, StringComparer.Ordinal)
        };
        foreach (var port in CardNodeCatalog.Ports(node).Where(p => !p.Output && p.Type == CardPortType.Number))
        {
            string slot = port.Id == "value" ? "a" : port.Id;
            if (!result.Numbers.ContainsKey(slot)) result.Numbers.Add(slot, new WorkOperand());
        }
        if (node.Kind == CardNodeKind.Value && node.ValueKind == CardValueKind.Number && !result.Numbers.ContainsKey("a"))
            result.Numbers.Add("a", new WorkOperand { Value = node.Number, Filled = true });
        return result;
    }

    internal static bool Identifier(string? id) => id != null && id.Length is >= 1 and <= 100 &&
        id.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    internal static CustomCardCompilation Compile(WorkBlueprint input, Func<string, string?> readStatus,
        bool inferEmptyInputs = false, bool checkConnections = false)
    {
        var issues = new CustomCardCompilation();
        if (input.Nodes == null || input.Edges == null || input.Groups == null ||
            input.Nodes.Count > 1024 || input.Edges.Count > 4096 || input.Groups.Count > 128)
        { issues.Issues.Add(new CardCompileIssue { Message = "蓝图的节点、连线或分组清单损坏或超过容量。" }); return issues; }
        var graph = new CardBlueprint();
        foreach (var n in input.Nodes)
        {
            if (n == null || !Identifier(n.Id) || n.TypeId == null || !Templates.TryGetValue(n.TypeId, out var t) ||
                !Enum.TryParse(n.Actor, false, out CardObjectKind actor) || actor.ToString() != n.Actor ||
                !Enum.IsDefined(typeof(CardObjectKind), actor) || n.Numbers == null || n.Numbers.Values.Any(x => x == null))
            { issues.Issues.Add(new CardCompileIssue { NodeId = n?.Id ?? "", Message = "节点身份、类型、默认对象或数字输入不受支持。" }); continue; }
            if (t.Kind == CardNodeKind.Object && actor != t.Subject || t.Kind == CardNodeKind.Value && t.ValueKind == CardValueKind.Read && !Enum.IsDefined(typeof(CardDataField),t.Field))
            { issues.Issues.Add(new CardCompileIssue { NodeId = n.Id, Message = "固定对象与节点类型不一致。" }); continue; }
            var group = n.Group ?? "";
            if (!checkConnections && group.Length > 0 && !input.Groups.Any(g => g != null && g.Id == group))
                issues.Issues.Add(new CardCompileIssue { NodeId = n.Id, Message = "找不到节点指定的分组。" });
            graph.Nodes.Add(new CardGraphNode
            {
                Id = n.Id, Version = n.Version, Kind = t.Kind, Trigger = t.Trigger, Effect = t.Effect, ManyTargets = t.ManyTargets,
                ValueKind = t.ValueKind, Subject = actor, Field = t.Field, ResourceId = n.StatusId, VariableName = n.VariableName,
                Label = n.Label, GroupId = group, X = (float)n.X, Y = (float)n.Y, NoteWidth = (float)n.NoteWidth, NoteHeight = (float)n.NoteHeight,
                Numbers = n.Numbers.ToDictionary(p => p.Key, p => new CardNumber { Value = p.Value.Value, IsSet = p.Value.Filled,
                    Kind = p.Value.Ratio ? CardNumberKind.Ratio : CardNumberKind.Value,
                    Format = p.Value.Percent ? CardNumberFormat.Percent : CardNumberFormat.Number }, StringComparer.Ordinal)
            });
        }
        var groups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in input.Groups)
        {
            if (g == null || !Identifier(g.Id) || !groups.Add(g.Id) || g.Name == null || g.Name.Length > 500)
            { issues.Issues.Add(new CardCompileIssue { Message = "分组身份重复或名称无效。" }); continue; }
            graph.Groups.Add(new CardGraphGroup { Id = g.Id, Name = g.Name, Collapsed = g.Collapsed });
        }
        int index = 0;
        foreach (var e in input.Edges)
        {
            if (e == null || e.From == null || e.To == null || e.Output == null || e.Input == null)
            { issues.Issues.Add(new CardCompileIssue { Message = "连线缺少端口或节点。" }); continue; }
            graph.Edges.Add(new CardGraphEdge { Id = "edge" + index++, From = e.From, To = e.To, Output = e.Output, Input = e.Input });
        }
        if (!issues.Success) return issues;
        if (inferEmptyInputs)
        {
            CardBlueprintNumbers.AdoptEmptyInputs(graph);
            var saved = input.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
            foreach (var node in graph.Nodes)
                foreach (var number in node.Numbers.Where(pair => !pair.Value.IsSet))
                {
                    if (!saved[node.Id].Numbers.TryGetValue(number.Key, out var operand))
                        saved[node.Id].Numbers[number.Key] = operand = new WorkOperand();
                    operand.Ratio = number.Value.Kind == CardNumberKind.Ratio;
                    operand.Percent = number.Value.Format == CardNumberFormat.Percent;
                }
        }
        return CustomCardCompiler.Compile(new CustomCardDocument { Graph = graph, Targeted = input.Targeted }, readStatus, checkConnections);
    }
}
