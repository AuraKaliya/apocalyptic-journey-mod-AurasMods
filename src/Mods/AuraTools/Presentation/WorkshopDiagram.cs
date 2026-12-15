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

    private ViewComponent DrawDiagram(WorkBlueprint graph, IReadOnlyDictionary<string, WorkNodeDefinition> catalog)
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
        var inputs = graph.Edges.Select(e => (e.To, e.Input)).ToHashSet();
        var ordinals = originals.Keys.Select((id,i)=>(id,i)).ToDictionary(p=>p.id,p=>p.i+1,StringComparer.Ordinal);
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
                    string caption = collapsed ? ordinals[member.Id]+" · "+port.Label : port.Label;
                    if (!port.Output && !inputs.Contains((member.Id,port.Id)) && port.Required) caption += " *";
                    pins.Add(new DiagramPort(visible,caption,port.Output,PortColor(port.Kind),port.Kind.ToString()));
                    diagramPorts[(item.Key,visible,port.Output)] = (member.Id,port.Id);
                    endpoints[address] = visible;
                }
            }
            string title = collapsed ? group!.Name : catalog.TryGetValue(first.TypeId, out var type) ? type.Title : "节点不可用";
            string detail = collapsed ? members.Length + " 个节点" :
                first.TypeId=="node.Note" ? first.Label : NodeSummary(first,catalog,inputs);
            int lines = Math.Max(pins.Count(p => p.Output), pins.Count(p => !p.Output));
            double width = first.TypeId == "node.Note" && !collapsed ? Math.Clamp(first.NoteWidth, 180, 1400) : 216;
            double height = Math.Max(78 + lines * 28, first.TypeId == "node.Note" && !collapsed ? Math.Clamp(first.NoteHeight, 96, 1400) : 80);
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
        return new ViewComponent("Diagram",diagram,accessibleName:"蓝图节点与连线");
    }

    private string NodeSummary(WorkBlueprintNode node,IReadOnlyDictionary<string,WorkNodeDefinition> types,
        HashSet<(string To,string Input)> inputs)
    {
        if (!types.TryGetValue(node.TypeId,out var type))return "请替换此节点";
        var parts = new List<string>();
        if (type.DefaultActors.Count>0) parts.Add(inputs.Contains((node.Id,"object"))?"已连接目标":ActorLabel(node.Actor));
        if (node.VariableName.Length>0) parts.Add(node.VariableName);
        foreach (var operand in node.Numbers.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            string input = operand.Key=="a" && type.Ports.Any(p=>p.Id=="value") ? "value" : operand.Key;
            if (inputs.Contains((node.Id,input))) parts.Add("连线值");
            else if (operand.Value.Filled) parts.Add(FormatOperand(operand.Value));
        }
        if(type.RequiresStatus)parts.Add(node.StatusId.Length==0?"待选状态":ResolveStatus(node.StatusId)?.Name??"状态已失效");
        return parts.Count>0 ? string.Join("  ·  ",parts) : type.Category;
    }

    private static string ActorLabel(string id) => id switch
    {
        "Target"=>"选中目标", "Current"=>"遍历对象", "Self"=>"使用者", "All"=>"全场角色",
        "Friends"=>"所有友方", "Enemies"=>"所有敌方", _=>"角色"
    };

    private static void ArrangeNodes(WorkBlueprint graph)
    {
        // The longest upstream path gives each step its column. A partial draft can contain
        // disconnected islands, so every island participates, including isolated annotations.
        var nodes = graph.Nodes.ToDictionary(n=>n.Id,StringComparer.Ordinal);
        var sources = graph.Edges.Where(e=>nodes.ContainsKey(e.From) && nodes.ContainsKey(e.To)).ToArray();
        var pending = sources.ToLookup(e=>e.To,StringComparer.Ordinal);
        var forward = sources.ToLookup(e=>e.From,StringComparer.Ordinal);
        var count = nodes.Keys.ToDictionary(id=>id,id=>pending[id].Count(),StringComparer.Ordinal);
        var depth = nodes.Keys.ToDictionary(id=>id,_=>0,StringComparer.Ordinal);
        var ready = new Queue<string>(nodes.Keys.Where(id=>count[id]==0));
        while (ready.Count>0)
        {
            var id = ready.Dequeue();
            foreach(var edge in forward[id])
            {
                depth[edge.To]=Math.Max(depth[edge.To],depth[id]+1);
                if(--count[edge.To]==0)ready.Enqueue(edge.To);
            }
        }
        double x=0;
        foreach (var layer in graph.Nodes.GroupBy(n=>depth[n.Id]).OrderBy(g=>g.Key))
        {
            double y=0,w=216;
            foreach(var n in layer.OrderByDescending(n=>n.TypeId.StartsWith("entry.",StringComparison.Ordinal)))
            {
                n.X=x; n.Y=y;
                if(n.TypeId=="node.Note")w=Math.Max(w,Math.Clamp(n.NoteWidth,180,1400));
                y+=n.TypeId=="node.Note"?Math.Clamp(n.NoteHeight,106,1400)+48:246;
            }
            x+=w+72;
        }
    }

    private void PositionNewNode(WorkBlueprint graph,WorkBlueprintNode added,WorkBlueprintNode? current)
    {
        var origin = graph.Nodes.FirstOrDefault(n=>n.Id==fromNode) ?? current;
        double x = origin == null ? diagramX + ViewDiagram.ViewWidth*.5/diagramScale-108 :
            origin.X + (origin.TypeId=="node.Note"?Math.Clamp(origin.NoteWidth,180,1400):216)+72;
        double y = origin?.Y ?? diagramY + ViewDiagram.ViewHeight*.5/diagramScale-70;
        x = Math.Clamp(x,-998000,998000);
        double nodeWidth = added.TypeId=="node.Note"?added.NoteWidth:216;
        for(int pass=0;pass<=graph.Nodes.Count;pass++)
        {
            var collision = graph.Nodes.FirstOrDefault(n=>
                x<n.X+(n.TypeId=="node.Note"?n.NoteWidth:216)+20 && n.X<x+nodeWidth+20 &&
                y<n.Y+(n.TypeId=="node.Note"?n.NoteHeight:196)+20 && n.Y<y+216);
            if(collision==null)break;
            y=collision.Y+(collision.TypeId=="node.Note"?collision.NoteHeight:196)+48;
            if(y>998000){x-=nodeWidth+72;y=origin?.Y??0;}
        }
        added.X = Math.Clamp(x,-1000000,1000000);
        added.Y = Math.Clamp(y,-1000000,1000000);
        // Pan only when the new node would fall outside the visible safe area.
        diagramScale = Math.Min(diagramScale,2);
        diagramX = Math.Clamp(diagramX,added.X+nodeWidth+28-ViewDiagram.ViewWidth/diagramScale,added.X-28);
        diagramY = Math.Clamp(diagramY,added.Y+202-ViewDiagram.ViewHeight/diagramScale,added.Y-8);
    }

    private void FitDiagram(IReadOnlyList<DiagramNode> nodes)
    {
        if (nodes.Count == 0) { diagramX = diagramY = -20; diagramScale = 1; return; }
        double x = nodes.Min(n => n.X) - 18, y = nodes.Min(n => n.Y) - 18;
        double w = nodes.Max(n => n.X + n.Width) + 18 - x, h = nodes.Max(n => n.Y + n.Height) + 18 - y;
        diagramScale = Math.Clamp(Math.Min(ViewDiagram.ViewWidth / w, ViewDiagram.ViewHeight / h), .0001, 1.65);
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
                if (inspector!=GraphPane.Edit && !inspectorHidden) Inspect(GraphPane.Parameters);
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
            case DiagramGestureKind.ChooseInput:
            case DiagramGestureKind.ChooseOutput:
                bool output=g.Kind==DiagramGestureKind.ChooseOutput;
                if (!diagramPorts.TryGetValue((g.Item,g.Port,output),out var port)) return Message("此端口已移除。");
                SelectInDiagram(port.Node);
                Inspect(GraphPane.Parameters);
                if (!output && fromNode.Length==0) return Refresh();
                return EditBlueprint((output?"B/From/":"B/To/")+port.Port,"");
            case DiagramGestureKind.Connect:
                if (!diagramPorts.TryGetValue((g.Item,g.Port,true),out var from) || !diagramPorts.TryGetValue((g.EndItem,g.EndPort,false),out var to))
                    return Message("请将出口连接到另一个节点的入口。");
                fromNode = from.Node; chosenOutput = from.Port; SelectInDiagram(to.Node);
                if(!inspectorHidden)Inspect(GraphPane.Parameters);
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
        copiedFragment = text; if (!inspectorHidden) Inspect(GraphPane.Parameters); return Edited();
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
        if (inspector==GraphPane.Issues || inspector==GraphPane.States && action=="Delete") Inspect(GraphPane.Parameters);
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
