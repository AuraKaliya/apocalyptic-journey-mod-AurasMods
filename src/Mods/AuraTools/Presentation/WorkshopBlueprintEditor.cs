using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private const int PageSize = 8;
    private const int HistoryLimit = 32;
    private readonly List<WorkBlueprint> graphUndo = new(), graphRedo = new();
    private string filter = "", chosenOutput = "", fromNode = "";
    private int palettePage, nodePage;

    private void ResetGraphEditor()
    {
        ResetDiagram(); graphUndo.Clear(); graphRedo.Clear();
        filter = fromNode = chosenOutput = selectedNode = ""; palettePage = nodePage = 0;
    }

    private static string ActorLabel(string actor) => actor switch
    {
        "Self" => "使用者", "Target" => "使用时选中目标", "Current" => "当前遍历对象",
        "Enemies" => "所有敌人", "Friends" => "所有友方", "All" => "所有角色", _ => actor
    };

    private void DrawBlueprint(List<ViewComponent> rows)
    {
        var graph = draft!.Content.Blueprint!;
        if (workshop is not IWorkshopBlueprintApi api) { rows.Add(Label("NoBlueprint", "缺少节点目录。")); return; }
        var read = api.GetNodeCatalog();
        if (!read.IsSuccess) { rows.Add(Label("BlueprintError", read.Error.Message)); return; }
        var catalog = read.Value.ToDictionary(d => d.TypeId, StringComparer.Ordinal);
        DrawDiagram(rows, graph, catalog);
        string DisplayNode(string id,string? port=null)
        {
            var node=graph.Nodes.FirstOrDefault(n=>n.Id==id);
            if(node==null||!catalog.TryGetValue(node.TypeId,out var model))return "节点不可用";
            string title=(graph.Nodes.IndexOf(node)+1)+"　"+model.Title;
            return port==null?title:title+" · "+(model.Ports.FirstOrDefault(p=>p.Id==port)?.Label??"失效端口");
        }
        var palette = read.Value.Where(d => (d.Title + " " + d.TypeId + " " + d.Category).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        rows.Add(Row("GraphTools", Button("B/Undo", "撤销", editing?.CanUndo ?? graphUndo.Count > 0), Button("B/Redo", "重做", editing?.CanRedo ?? graphRedo.Count > 0),
            Button("B/Targeted", graph.Targeted ? "使用时选择目标" : "使用时无需目标")));
        rows.Add(Input("B/Filter", filter, "按节点名称、类别或 ID 查找"));
        palettePage = ClampPage(palettePage, palette.Length);
        for (int i = palettePage * PageSize; i < Math.Min(palette.Length, (palettePage + 1) * PageSize); i++)
        {
            var def = palette[i];
            rows.Add(Button("B/Add/" + def.TypeId, "＋ " + def.Title + "　" + def.Category, graph.Nodes.Count < 1024 &&
                (!def.TypeId.StartsWith("entry.", StringComparison.Ordinal) || !graph.Nodes.Any(n => n.TypeId == def.TypeId))));
        }
        rows.Add(Pager("Palette", palettePage, palette.Length));
        nodePage = ClampPage(nodePage, graph.Nodes.Count);
        for (int i = nodePage * PageSize; i < Math.Min(graph.Nodes.Count, (nodePage + 1) * PageSize); i++)
        {
            var node = graph.Nodes[i];
            rows.Add(Button("B/Node/" + node.Id, DisplayNode(node.Id), node.Id != selectedNode));
        }
        rows.Add(Pager("Nodes", nodePage, graph.Nodes.Count));
        var current = graph.Nodes.FirstOrDefault(n => n.Id == selectedNode);
        if (current == null || !catalog.TryGetValue(current.TypeId, out var spec)) return;
        rows.Add(Label("NodeDescription", DisplayNode(current.Id) + "　" + spec.Description));
        if (spec.DefaultActors.Count > 0)
            rows.Add(Row("DefaultObject", spec.DefaultActors.Select(a => Button("B/Actor/" + a, ActorLabel(a), current.Actor != a)).ToArray()));
        if (spec.RequiresStatus) rows.Add(Input("B/Status", current.StatusId, "已发布的原生状态 ID"));
        if (current.TypeId == "node.Note") rows.Add(Input("B/Note", current.Label, "注释正文"));
        if (current.TypeId.StartsWith("node.Capture", StringComparison.Ordinal) || current.TypeId.StartsWith("node.Pick", StringComparison.Ordinal))
            rows.Add(Input("B/Variable", current.VariableName, "结果名称"));
        foreach (var pair in current.Numbers.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var operand = pair.Value;
            string text = operand.Filled ? (operand.Value * (operand.Percent ? 100 : 1)).ToString("G15", CultureInfo.InvariantCulture) + (operand.Percent ? "%" : "") : "";
            rows.Add(Input("B/Number/" + pair.Key, text, NumericLabel(spec, pair.Key)));
            rows.Add(Button("B/Ratio/" + pair.Key, operand.Ratio ? "比例值（切换为普通数值）" : "普通数值（切换为比例）"));
        }
        foreach (var port in spec.Ports)
        {
            if (port.Output)
            {
                string ends = string.Join("、", graph.Edges.Where(e => e.From == current.Id && e.Output == port.Id).Select(e => DisplayNode(e.To,e.Input)));
                rows.Add(Button("B/From/" + port.Id, port.Label + (ends.Length > 0 ? " → " + ends : "　选择出口"), fromNode != current.Id || chosenOutput != port.Id));
            }
            else
            {
                var edge = graph.Edges.FirstOrDefault(e => e.To == current.Id && e.Input == port.Id);
                string previous = edge == null ? (port.Required ? "（必接）" : "") : " ← " + DisplayNode(edge.From,edge.Output);
                var from = graph.Nodes.FirstOrDefault(n => n.Id == fromNode);
                bool matches = from != null && from.Id != current.Id && catalog.TryGetValue(from.TypeId, out var source) &&
                    source.Ports.Any(p => p.Output && p.Id == chosenOutput && p.Kind == port.Kind);
                rows.Add(Row("Port." + port.Id, Button("B/To/" + port.Id, port.Label + previous, matches),
                    Button("B/Detach/" + port.Id, "断开", edge != null)));
            }
        }
        if (fromNode.Length > 0) rows.Add(Label("WireOrigin", "待连接出口　" + DisplayNode(fromNode,chosenOutput)));
        rows.Add(Button("B/Delete", "删除此节点与相连边"));
    }

    private static int ClampPage(int pageNumber, int count) => Math.Max(0, Math.Min(pageNumber, Math.Max(0, count - 1) / PageSize));
    private static ViewComponent Pager(string name, int number, int count) =>
        Row(name + ".Pages", Button("B/" + name + "Prev", "上一页", number > 0),
            Label(name + ".Page", (number + 1) + " / " + (Math.Max(0, count - 1) / PageSize + 1)),
            Button("B/" + name + "Next", "下一页", (number + 1) * PageSize < count));
    private static string NumericLabel(WorkNodeDefinition def, string key)
    {
        var name = def.Ports.FirstOrDefault(p => !p.Output && (p.Id == key || key == "a" && p.Id == "value"))?.Label;
        return (name ?? key) + "　输入数字或百分数，可留空";
    }

    private Result<Unit> EditBlueprint(string key, string value)
    {
        if (workshop is not IWorkshopBlueprintApi api || draft == null) return Message("节点目录不可用。");
        if (key == "Blueprint")
        {
            if (draft.Content.Blueprint != null) return Refresh();
            var result = api.ConvertGraph(draft);
            if (!result.IsSuccess) return Fault(result.Error);
            ResetGraphEditor();
            draft.Content.Blueprint = result.Value; draft.Content.Nodes.Clear(); draft.Content.Edges.Clear();
            // A three-chain draft had no stored layout. Arrange those newly converted nodes once.
            if (result.Value.Nodes.All(n => n.X == 0 && n.Y == 0))
            {
                int column = 0, row = -1;
                foreach (var node in result.Value.Nodes)
                {
                    if (row < 0 || node.TypeId.StartsWith("entry.", StringComparison.Ordinal)) { row++; column = 0; }
                    node.X = column++ * 260; node.Y = row * 265;
                }
            }
            SelectInDiagram(result.Value.Nodes.FirstOrDefault()?.Id ?? "");
            return Edited();
        }
        var graph = draft.Content.Blueprint;
        if (graph == null) return Message("该蓝图已关闭。");
        var parts = key.Split('/');
        if (parts.Length < 2) return Message("该控件已失效。");
        string action = parts[1], arg = parts.Length == 3 ? parts[2] : "";
        if (action == "Undo" || action == "Redo")
        {
            if (editing != null) return MoveWorkHistory(action == "Redo");
            var take = action == "Undo" ? graphUndo : graphRedo;
            var leave = action == "Undo" ? graphRedo : graphUndo;
            if (take.Count == 0) return Refresh();
            leave.Add(graph); draft.Content.Blueprint = take[take.Count - 1]; take.RemoveAt(take.Count - 1);
            fromNode = chosenOutput = ""; return Edited();
        }
        switch (action)
        {
            case "Filter": filter = value.Trim(); palettePage = 0; return Refresh();
            case "PalettePrev": palettePage--; return Refresh();
            case "PaletteNext": palettePage++; return Refresh();
            case "NodesPrev": nodePage--; return Refresh();
            case "NodesNext": nodePage++; return Refresh();
            case "Node": SelectInDiagram(arg); return Refresh();
        }
        var lookup = api.GetNodeCatalog(); if (!lookup.IsSuccess) return Fault(lookup.Error);
        var definitions = lookup.Value.ToDictionary(d => d.TypeId, StringComparer.Ordinal);
        var current = graph.Nodes.FirstOrDefault(n => n.Id == selectedNode);
        definitions.TryGetValue(current?.TypeId ?? "", out var spec);
        if (action == "From")
        {
            if (current != null && spec != null && spec.Ports.Any(p => p.Output && p.Id == arg))
            { fromNode = current.Id; chosenOutput = arg; }
            return Refresh();
        }
        WorkBlueprint? before = null;
        if (editing == null)
        {
            var prior = api.ConvertGraph(draft); if (!prior.IsSuccess) return Fault(prior.Error);
            before = prior.Value;
        }
        switch (action)
        {
            case "Targeted": graph.Targeted = !graph.Targeted; break;
            case "Add":
                if (graph.Nodes.Count >= 1024 || arg.StartsWith("entry.", StringComparison.Ordinal) && graph.Nodes.Any(n => n.TypeId == arg))
                    return Message("节点已满或该入口已存在。");
                int number = 1; while (graph.Nodes.Any(n => n.Id == "n" + number)) number++;
                var added = api.CreateNode(arg, "n" + number); if (!added.IsSuccess) return Fault(added.Error);
                added.Value.X = current == null ? Math.Clamp(diagramX + 30, -1000000, 1000000) : Math.Clamp(current.X + 254, -1000000, 1000000);
                added.Value.Y = current == null ? Math.Clamp(diagramY + 30, -1000000, 1000000) : current.Y;
                graph.Nodes.Add(added.Value); SelectInDiagram(added.Value.Id); nodePage = (graph.Nodes.Count - 1) / PageSize; break;
            default:
                if (current == null || spec == null) return Message("所选节点已失效。");
                if (action == "To")
                {
                    if (workshop is not IWorkshopBlueprintEditingApi editor) return Message("缺少蓝图连线服务。");
                    var proposed = new WorkEdge { From = fromNode, Output = chosenOutput, To = current.Id, Input = arg };
                    var connected = editor.ConnectNodes(draft, proposed);
                    if (!connected.IsSuccess) return Fault(connected.Error);
                    fromNode = chosenOutput = "";
                    if (!connected.Value.Changed) return Refresh();
                    draft.Content.Blueprint = connected.Value.Graph;
                }
                else if (action == "Detach") graph.Edges.RemoveAll(e => e.To == current.Id && e.Input == arg);
                else if (action == "Delete")
                {
                    graph.Nodes.Remove(current); graph.Edges.RemoveAll(e => e.From == current.Id || e.To == current.Id);
                    if (fromNode == current.Id) fromNode = chosenOutput = "";
                    SelectInDiagram(graph.Nodes.FirstOrDefault()?.Id ?? "");
                }
                else if (action == "Status" && spec.RequiresStatus) current.StatusId = value.Trim();
                else if (action == "Actor" && spec.DefaultActors.Contains(arg)) current.Actor = arg;
                else if (action == "Note" && current.TypeId == "node.Note") current.Label = value;
                else if (action == "Variable") current.VariableName = value.Trim();
                else if ((action == "Number" || action == "Ratio") && current.Numbers.TryGetValue(arg, out var operand))
                {
                    if (action == "Ratio") { operand.Ratio = !operand.Ratio; operand.Percent = false; }
                    else
                    {
                        string literal = value.Trim(); bool percent = literal.EndsWith("%", StringComparison.Ordinal);
                        if (percent) literal = literal.Substring(0, literal.Length - 1);
                        double n = 0;
                        if (literal.Length > 0 && (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out n) ||
                            double.IsNaN(n) || double.IsInfinity(n) || Math.Abs(percent ? n / 100 : n) > 1000000)) return Message("数值须为范围内的有限数字。");
                        operand.Filled = literal.Length > 0; operand.Value = percent ? n / 100 : n;
                        operand.Percent = percent; if (percent) operand.Ratio = true;
                    }
                }
                else return Message("该节点属性已失效。");
                break;
        }
        if (before != null) RememberGraph(before);
        return Edited();
    }
}
