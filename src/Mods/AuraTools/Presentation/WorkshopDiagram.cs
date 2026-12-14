using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private readonly HashSet<string> diagramSelection = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Item, string Port, bool Output), (string Node, string Port)> diagramPorts = new();
    private readonly Dictionary<string, string[]> diagramMembers = new(StringComparer.Ordinal);
    private ViewDiagram? diagram;
    private double diagramX = -20, diagramY = -20, diagramScale = 1;
    private string groupName = "", copiedFragment = "";
    private void ResetDiagram()
    {
        diagramSelection.Clear(); diagramMembers.Clear(); diagramPorts.Clear();
        diagram = null; restoredDiagramPosition = false; groupName = "";
        diagramX = diagramY = -20; diagramScale = 1;
    }

    private void SelectInDiagram(string id)
    {
        diagramSelection.Clear();
        if (id.Length > 0) diagramSelection.Add(id);
        selectedNode = id;
    }

    private Result<Unit> CopyDiagram(DiagramGesture? gesture = null)
    {
        if (workshop is not IWorkshopBlueprintEditingApi fragments || draft == null || diagramSelection.Count == 0)
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "请先选择可复制的节点。");
        var result = fragments.CopyNodes(draft, diagramSelection);
        if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
        if (gesture != null) gesture.ProvideCopyText(result.Value);
        copiedFragment = result.Value;
        return Message("已复制 " + diagramSelection.Count + " 个节点及其内部连线。");
    }

    private static string PortColor(WorkPortKind kind) => kind switch
    {
        WorkPortKind.Execution => "#F5D6A1", WorkPortKind.Boolean => "#E397A7", WorkPortKind.Number => "#80C7D6",
        WorkPortKind.Actor => "#A0D49C", _ => "#B9A9E7"
    };

    private void DrawDiagram(List<ViewComponent> rows, WorkBlueprint graph, IReadOnlyDictionary<string, WorkNodeDefinition> catalog)
    {
        var originals = graph.Nodes.GroupBy(n => n.Id, StringComparer.Ordinal).Select(g => g.First()).ToDictionary(n => n.Id, StringComparer.Ordinal);
        diagramSelection.IntersectWith(originals.Keys);
        if (diagramSelection.Count == 0 && originals.ContainsKey(selectedNode)) diagramSelection.Add(selectedNode);
        diagramMembers.Clear(); diagramPorts.Clear();
        var groups = graph.Groups.Where(g => g.Collapsed).GroupBy(g => g.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        string Item(WorkBlueprintNode n) => groups.ContainsKey(n.Group) ? "group:" + n.Group : n.Id;
        var nodes = new List<DiagramNode>();
        var links = new List<DiagramLink>();
        var displayed = originals.Values.GroupBy(Item, StringComparer.Ordinal).ToArray();
        var endpoints = new Dictionary<(string Node, string Port, bool Output), string>();
        var external = new HashSet<(string Node, string Port, bool Output)>();
        foreach (var edge in graph.Edges)
        {
            if (!originals.TryGetValue(edge.From, out var from) || !originals.TryGetValue(edge.To, out var to) || Item(from) == Item(to)) continue;
            external.Add((from.Id, edge.Output, true)); external.Add((to.Id, edge.Input, false));
        }
        foreach (var item in displayed)
        {
            var members = item.ToArray();
            var first = members[0];
            bool collapsed = groups.TryGetValue(first.Group, out var group);
            var pins = new List<DiagramPort>();
            foreach (var member in members)
            {
                if (!catalog.TryGetValue(member.TypeId, out var definition)) continue;
                foreach (var port in definition.Ports)
                {
                    var address = (member.Id, port.Id, port.Output);
                    if (collapsed && !external.Contains(address)) continue;
                    string visible = collapsed ? member.Id + "/" + port.Id : port.Id;
                    pins.Add(new DiagramPort(visible, collapsed ? (graph.Nodes.IndexOf(member)+1) + " · " + port.Label : port.Label, port.Output, PortColor(port.Kind)));
                    diagramPorts[(item.Key,visible,port.Output)] = (member.Id,port.Id);
                    endpoints[address] = visible;
                }
            }
            string title = collapsed ? group!.Name : catalog.TryGetValue(first.TypeId, out var type) ? type.Title : "节点不可用";
            string detail = collapsed ? members.Length + " 个节点" : first.TypeId == "node.Note" ? first.Label : "节点 "+(graph.Nodes.IndexOf(first)+1);
            int lines = Math.Max(pins.Count(p => p.Output), pins.Count(p => !p.Output));
            double width = first.TypeId == "node.Note" && !collapsed ? Math.Clamp(first.NoteWidth, 180, 1400) : 216;
            double height = Math.Max(68 + lines * 24, first.TypeId == "node.Note" && !collapsed ? Math.Clamp(first.NoteHeight, 96, 1400) : 80);
            diagramMembers[item.Key] = members.Select(m => m.Id).ToArray();
            nodes.Add(new DiagramNode(item.Key, title, detail, members.Min(m => m.X), members.Min(m => m.Y),
                width, height, members.Any(m => diagramSelection.Contains(m.Id)), pins));
        }
        foreach (var edge in graph.Edges)
        {
            if (endpoints.TryGetValue((edge.From,edge.Output,true), out var from) && endpoints.TryGetValue((edge.To,edge.Input,false), out var to))
            {
                string source = Item(originals[edge.From]), target = Item(originals[edge.To]);
                if (source != target) links.Add(new DiagramLink(source, from, target, to));
            }
        }
        if (diagram == null && !restoredDiagramPosition) FitDiagram(nodes);
        diagram = new ViewDiagram(nodes, links, diagramX, diagramY, diagramScale, IWorkshopBlueprintEditingApi.Prefix);
        rows.Add(new ViewComponent("Diagram", diagram, accessibleName: "蓝图节点与连线"));
        rows.Add(Row("Diagram.Selection", Button("D/Fit", "全图"), Button("D/Copy", "复制选区", diagramSelection.Count > 0),
            Button("D/Paste", "粘贴选区", copiedFragment.Length > 0), Button("D/Delete", "删除选区", diagramSelection.Count > 0)));
        rows.Add(Row("Diagram.Groups", Input("D/Name", groupName, "分组名称"), Button("D/Group", "建立分组", diagramSelection.Count > 0),
            Button("D/Fold", "折叠或展开", graph.Nodes.Any(n => n.Group.Length > 0 && diagramSelection.Contains(n.Id))),
            Button("D/Ungroup", "解除分组", graph.Nodes.Any(n => n.Group.Length > 0 && diagramSelection.Contains(n.Id)))));
    }

    private void FitDiagram(IReadOnlyList<DiagramNode> nodes)
    {
        if (nodes.Count == 0) { diagramX = diagramY = -20; diagramScale = 1; return; }
        double x = nodes.Min(n => n.X) - 18, y = nodes.Min(n => n.Y) - 18;
        double w = nodes.Max(n => n.X + n.Width) + 18 - x, h = nodes.Max(n => n.Y + n.Height) + 18 - y;
        diagramScale = Math.Clamp(Math.Min(ViewDiagram.ViewWidth / w, ViewDiagram.ViewHeight / h), .0001, 2);
        diagramX = x - (ViewDiagram.ViewWidth / diagramScale - w) / 2;
        diagramY = y - (ViewDiagram.ViewHeight / diagramScale - h) / 2;
    }

    private Result<Unit> OnDiagram(DiagramGesture g)
    {
        if (page != Page.Graph || draft?.Content.Blueprint == null || diagram == null) return Message("这张蓝图已关闭。");
        switch (g.Kind)
        {
            case DiagramGestureKind.Select:
                if (diagramMembers.TryGetValue(g.Item, out var members)) ChangeSelection(members, g.Additive);
                else if (!g.Additive) SelectInDiagram("");
                return Refresh();
            case DiagramGestureKind.Box:
                var hits = diagram.Nodes.Where(n => n.X <= Math.Max(g.X,g.EndX) && n.X + n.Width >= Math.Min(g.X,g.EndX)
                    && n.Y <= Math.Max(g.Y,g.EndY) && n.Y + n.Height >= Math.Min(g.Y,g.EndY)).SelectMany(n => diagramMembers[n.Id]);
                if (!g.Additive) diagramSelection.Clear();
                diagramSelection.UnionWith(hits); selectedNode = diagramSelection.FirstOrDefault() ?? "";
                return Refresh();
            case DiagramGestureKind.Move:
                if (!diagramMembers.TryGetValue(g.Item, out var moved)) return Message("所选节点已退出。");
                if (!moved.All(diagramSelection.Contains)) ChangeSelection(moved, g.Additive);
                return EditSelection("Move", g.EndX - g.X, g.EndY - g.Y);
            case DiagramGestureKind.Connect:
                if (!diagramPorts.TryGetValue((g.Item,g.Port,true),out var from) || !diagramPorts.TryGetValue((g.EndItem,g.EndPort,false),out var to))
                    return Message("请将出口连接到另一个节点的入口。");
                fromNode = from.Node; chosenOutput = from.Port; SelectInDiagram(to.Node);
                return EditBlueprint("B/To/" + to.Port, "");
            case DiagramGestureKind.Pan:
                diagramX -= g.EndX - g.X; diagramY -= g.EndY - g.Y; return Refresh();
            case DiagramGestureKind.Zoom:
                double next = Math.Clamp(diagramScale * g.Factor, .0001, 3);
                diagramX = g.X - (g.X - diagramX) * diagramScale / next;
                diagramY = g.Y - (g.Y - diagramY) * diagramScale / next; diagramScale = next; return Refresh();
            case DiagramGestureKind.Undo: return EditBlueprint("B/Undo", "");
            case DiagramGestureKind.Redo: return EditBlueprint("B/Redo", "");
            case DiagramGestureKind.Cancel: fromNode = chosenOutput = ""; return Refresh();
            case DiagramGestureKind.Copy: return CopyDiagram(g);
            case DiagramGestureKind.Paste: return PasteDiagram(g.Text ?? "");
            default: return DiagramButton(g.Kind.ToString(), "");
        }
    }

    private void ChangeSelection(string[] ids, bool additive)
    {
        bool remove = additive && ids.All(diagramSelection.Contains);
        if (!additive) diagramSelection.Clear();
        if (remove) diagramSelection.ExceptWith(ids); else diagramSelection.UnionWith(ids);
        selectedNode = remove ? diagramSelection.FirstOrDefault() ?? "" : ids[0];
    }

    private Result<Unit> DiagramButton(string action, string value)
    {
        if (page != Page.Graph || draft?.Content.Blueprint == null) return Message("这张蓝图已关闭。");
        switch (action)
        {
            case "Fit": FitDiagram(diagram?.Nodes ?? Array.Empty<DiagramNode>()); return Refresh();
            case "Name":
                if (value.Trim().Length > 128) return Message("分组名称最多 128 个字符。");
                groupName = value.Trim(); return Refresh();
            case "Copy": return CopyDiagram();
            case "Paste": return PasteDiagram(copiedFragment);
            default: return EditSelection(action);
        }
    }

    private Result<Unit> PasteDiagram(string text)
    {
        if (workshop is not IWorkshopBlueprintEditingApi fragments || text.Length == 0) return Message("请选择此工坊的蓝图片段。");
        var result = fragments.PasteNodes(draft!, text, 40, 40);
        if (!result.IsSuccess) return Fault(result.Error);
        RememberGraph(draft!.Content.Blueprint!); draft.Content.Blueprint = result.Value.Graph;
        diagramSelection.Clear(); diagramSelection.UnionWith(result.Value.Inserted); selectedNode = result.Value.Inserted[0];
        copiedFragment = text; return Edited();
    }

    private Result<Unit> EditSelection(string action, double dx = 0, double dy = 0)
    {
        if (workshop is not IWorkshopBlueprintApi api || draft?.Content.Blueprint == null || diagramSelection.Count == 0)
            return Message("请先选择需要编辑的节点。");
        var snapshot = api.ConvertGraph(draft);
        if (!snapshot.IsSuccess) return Fault(snapshot.Error);
        var graph = snapshot.Value; var targets = graph.Nodes.Where(n => diagramSelection.Contains(n.Id)).ToArray();
        if (targets.Length == 0) return Message("所选节点已退出。");
        switch (action)
        {
            case "Move":
                if (dx == 0 && dy == 0) return Refresh();
                if (targets.Any(n => Math.Abs(n.X + dx) > 1000000 || Math.Abs(n.Y + dy) > 1000000)) return Message("移动超出蓝图坐标范围。");
                foreach (var n in targets) { n.X += dx; n.Y += dy; } break;
            case "Group":
                var used = graph.Nodes.Where(n => !diagramSelection.Contains(n.Id)).Select(n => n.Group).ToHashSet(StringComparer.Ordinal);
                graph.Groups.RemoveAll(g => !used.Contains(g.Id));
                if (graph.Groups.Count >= 128) return Message("分组已达到 128 个。");
                var id = "g" + Guid.NewGuid().ToString("N");
                graph.Groups.Add(new WorkBlueprintGroup { Id = id, Name = groupName.Length == 0 ? "分组 " + (graph.Groups.Count + 1) : groupName });
                foreach (var n in targets) n.Group = id; groupName = ""; break;
            case "Ungroup": foreach (var n in targets) n.Group = ""; break;
            case "Fold":
                var ids = targets.Select(n => n.Group).ToHashSet(StringComparer.Ordinal);
                var groups = graph.Groups.Where(g => ids.Contains(g.Id)).ToArray();
                if (groups.Length == 0) return Message("所选节点还没有分组。");
                bool collapse = !groups.All(g => g.Collapsed);
                foreach (var g in groups) g.Collapsed = collapse;
                break;
            case "Delete":
                graph.Nodes.RemoveAll(n => diagramSelection.Contains(n.Id));
                graph.Edges.RemoveAll(e => diagramSelection.Contains(e.From) || diagramSelection.Contains(e.To));
                if (diagramSelection.Contains(fromNode)) fromNode = chosenOutput = "";
                SelectInDiagram(""); break;
            default: return Message("未知的画布操作。");
        }
        var activeGroups = graph.Nodes.Select(n => n.Group).ToHashSet(StringComparer.Ordinal);
        graph.Groups.RemoveAll(g => !activeGroups.Contains(g.Id));
        RememberGraph(draft.Content.Blueprint); draft.Content.Blueprint = graph;
        return Edited();
    }

    private void RememberGraph(WorkBlueprint original)
    {
        if (editing != null) return;
        graphUndo.Add(original);
        if (graphUndo.Count > HistoryLimit) graphUndo.RemoveAt(0);
        graphRedo.Clear();
    }
}
