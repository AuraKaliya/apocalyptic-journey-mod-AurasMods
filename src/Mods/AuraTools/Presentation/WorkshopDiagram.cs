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
    private readonly Dictionary<(string Item, string Field), (string Node, string Key)> diagramFields = new();
    private ViewDiagram? diagram;
    private double diagramX = -20, diagramY = -20, diagramScale = 1;
    private string groupName = "", copiedFragment = "";

    private void ResetDiagram()
    {
        diagramSelection.Clear(); diagramMembers.Clear(); diagramPorts.Clear(); diagramFields.Clear();
        panOnly=false;diagram = null; restoredDiagramPosition = false; groupName = "";
        diagramX = diagramY = -20; diagramScale = 1;
    }

    private void SelectInDiagram(string id)
    {
        diagramSelection.Clear();
        if (id.Length > 0) diagramSelection.Add(id);
        selectedNode = id;
    }

    private void SelectMembers(IEnumerable<string> members, bool additive = false)
    {
        if (!additive) diagramSelection.Clear();
        diagramSelection.UnionWith(members);
        if (!diagramSelection.Contains(selectedNode)) selectedNode = diagramSelection.FirstOrDefault() ?? "";
    }

    private Result<Unit> OnDiagram(DiagramGesture g)
    {
        if (page != Page.Graph || draft?.Content.Blueprint is not {} graph || diagram == null) return Message("这张蓝图已关闭。");
        if (!double.IsFinite(g.X) || !double.IsFinite(g.Y) || !double.IsFinite(g.EndX) || !double.IsFinite(g.EndY)
            || !double.IsFinite(g.Factor)) return Message("请重新选择画布位置。");
        if(InTrial&&g.Kind is not (DiagramGestureKind.Select or DiagramGestureKind.Pan or DiagramGestureKind.Zoom or DiagramGestureKind.Fit or DiagramGestureKind.Cancel))
            return Message("试算中可以定位节点和调整视野。请先返回编辑再修改蓝图。");
        diagramMembers.TryGetValue(g.Item,out var members);
        switch (g.Kind)
        {
            case DiagramGestureKind.Select:
            case DiagramGestureKind.AddSelection:
                if (members == null)
                {
                    if (g.Item.Length > 0) return Message("此节点已移除。");
                    if (!g.Additive && g.Kind == DiagramGestureKind.Select) SelectInDiagram("");
                }
                else if (g.Kind == DiagramGestureKind.Select && g.Additive && members.All(diagramSelection.Contains))
                {
                    diagramSelection.ExceptWith(members);
                    selectedNode = diagramSelection.FirstOrDefault() ?? "";
                }
                else
                {
                    SelectMembers(members,g.Additive || g.Kind == DiagramGestureKind.AddSelection);
                    selectedNode = members[0];
                }
                if(InTrial)return SelectTrialNode(selectedNode);
                if (inspector != GraphPane.Edit && !inspectorHidden) Inspect(GraphPane.Parameters);
                return Refresh();
            case DiagramGestureKind.Box:
                var hits = diagram.Nodes.Where(n => n.X <= Math.Max(g.X,g.EndX) && n.X + n.Width >= Math.Min(g.X,g.EndX)
                    && n.Y <= Math.Max(g.Y,g.EndY) && n.Y + n.Height >= Math.Min(g.Y,g.EndY)).SelectMany(n => diagramMembers[n.Id]);
                SelectMembers(hits,g.Additive);
                if(InTrial)return SelectTrialNode(selectedNode);
                if (inspector != GraphPane.Edit && !inspectorHidden) Inspect(GraphPane.Parameters);
                return Refresh();
            case DiagramGestureKind.Move:
                if (members == null) return Message("所选节点已退出。");
                var moved = members.All(diagramSelection.Contains) || g.Additive ? diagramSelection.Union(members).ToArray() : members;
                return EditSelection("Move",moved,g.EndX-g.X,g.EndY-g.Y);
            case DiagramGestureKind.ChooseInput:
            case DiagramGestureKind.ChooseOutput:
                bool output = g.Kind == DiagramGestureKind.ChooseOutput;
                if (!diagramPorts.TryGetValue((g.Item,g.Port,output),out var port)) return Message("此端口已移除。");
                if (!output && fromNode.Length != 0) return ConnectDiagram(new WorkEdge
                    { From = fromNode, Output = chosenOutput, To = port.Node, Input = port.Port });
                SelectInDiagram(port.Node);
                Inspect(GraphPane.Parameters);
                return output ? EditBlueprint("B/From/"+port.Port,"") : Refresh();
            case DiagramGestureKind.Connect:
                return ReadEndpoints(g) is {} edge ? ConnectDiagram(edge) : Message("请将出口连接到另一个节点的入口。");
            case DiagramGestureKind.CreateNode:
            case DiagramGestureKind.CreateFromInput:
            case DiagramGestureKind.CreateFromOutput:
            case DiagramGestureKind.InsertNode:
                return AddDiagramNode(g.Text ?? "",g);
            case DiagramGestureKind.Disconnect:
            case DiagramGestureKind.AddWaypoint:
            case DiagramGestureKind.MoveWaypoint:
            case DiagramGestureKind.RemoveWaypoint:
                return EditDiagramLink(graph,g);
            case DiagramGestureKind.EditField:
                if (!diagramFields.TryGetValue((g.Item,g.Port),out var field)) return Message("此参数已连接或已失效。");
                var key = field.Key switch
                {
                    "status" => "B/States", "variable" => "B/Variable", "note" => "B/Note",
                    "object" => "B/Actor/"+g.Text, "value" => "B/Number/a", _ => "B/Number/"+field.Key
                };
                return EditBlueprint(key,g.Text ?? "",field.Node);
            case DiagramGestureKind.OpenNode:
                if (members == null) return Message("此节点已移除。");
                if (diagram.Nodes.Any(n => n.Id == g.Item && n.Folded)) return EditSelection("Fold",members);
                if (diagramScale < 1) return FocusNode(graph,members[0]);
                SelectMembers(members);
                Inspect(GraphPane.Parameters);
                return Refresh();
            case DiagramGestureKind.ToggleFavorite:
                var node = graph.Nodes.FirstOrDefault(n => n.Id == g.Item);
                return node == null ? Message("请选择节点类型。") : ToggleFavorite(node.TypeId);
            case DiagramGestureKind.Pan:
                return PanTo(diagramX-(g.EndX-g.X),diagramY-(g.EndY-g.Y),diagramScale);
            case DiagramGestureKind.Zoom:
                if (g.Factor <= 0) return Refresh();
                double next = Math.Clamp(diagramScale*g.Factor,.0001,3);
                return PanTo(g.X-(g.X-diagramX)*diagramScale/next,g.Y-(g.Y-diagramY)*diagramScale/next,next);
            case DiagramGestureKind.Undo: return EditBlueprint("B/Undo","");
            case DiagramGestureKind.Redo: return EditBlueprint("B/Redo","");
            case DiagramGestureKind.Save: return dirty ? SaveStudioDocument() : Refresh();
            case DiagramGestureKind.ToggleSides: return ToggleStudioSides();
            case DiagramGestureKind.Cancel: fromNode = chosenOutput = ""; return Message("");
            case DiagramGestureKind.Paste: return PasteDiagram(g.Text ?? "");
            case DiagramGestureKind.Fit: return DiagramButton("Fit","");
        }

        // A context action on a different item targets that item. Do not discard the
        // old selection until Core has accepted the operation.
        if (g.Item.Length != 0 && members == null) return Message("此节点已移除。");
        IReadOnlyCollection<string> targets = members != null && (!members.All(diagramSelection.Contains)
            || g.Kind == DiagramGestureKind.Fold) ? members : diagramSelection;
        if (g.Kind == DiagramGestureKind.Copy) return CopyDiagram(targets,g);
        return EditSelection(g.Kind.ToString(),targets);
    }

    private WorkEdge? ReadEndpoints(DiagramGesture gesture)
    {
        if (!diagramPorts.TryGetValue((gesture.Item,gesture.Port,true),out var from) ||
            !diagramPorts.TryGetValue((gesture.EndItem,gesture.EndPort,false),out var to)) return null;
        return new WorkEdge { From = from.Node, Output = from.Port, To = to.Node, Input = to.Port };
    }

    private Result<Unit> ConnectDiagram(WorkEdge proposed)
    {
        if (workshop is not IWorkshopBlueprintEditingApi editor) return Message("缺少蓝图连线服务。");
        var result = editor.ConnectNodes(draft!,proposed);
        if (!result.IsSuccess) return Fault(result.Error);
        fromNode = chosenOutput = "";
        SelectInDiagram(proposed.To);
        if (!inspectorHidden) Inspect(GraphPane.Parameters);
        return result.Value.Changed ? ApplyDiagram(result.Value.Graph) : Refresh();
    }

    private Result<Unit> EditDiagramLink(WorkBlueprint graph, DiagramGesture gesture)
    {
        if (workshop is not IWorkshopBlueprintEditingApi editor || workshop is not IWorkshopBlueprintApi api ||
            ReadEndpoints(gesture) is not {} edge) return Message("连线已失效，请重新选择。");
        if (gesture.Kind == DiagramGestureKind.Disconnect) return DisconnectDiagram(editor,edge);
        int index = graph.Edges.FindIndex(e => e.From == edge.From && e.Output == edge.Output && e.To == edge.To && e.Input == edge.Input);
        if (index < 0 || gesture.Factor < 0 || gesture.Factor > IWorkshopBlueprintEditingApi.MaxWaypoints || gesture.Factor % 1 != 0)
            return Message("所选连线或转接点已变化。");
        int at = (int)gesture.Factor;
        bool add = gesture.Kind == DiagramGestureKind.AddWaypoint;
        int count = graph.Edges[index].Waypoints.Count;
        if (at > count || !add && at == count) return Message("请重新选择转接点。");
        if (add && count >= IWorkshopBlueprintEditingApi.MaxWaypoints) return Message("这条线的转接点已满。");
        if (!ValidPosition(gesture.X,gesture.Y)) return Message("转接点超出蓝图坐标范围。");
        var snapshot = api.ConvertGraph(draft!);
        if (!snapshot.IsSuccess) return Fault(snapshot.Error);
        var points = snapshot.Value.Edges[index].Waypoints;
        var point = new WorkWaypoint { X = gesture.X, Y = gesture.Y };
        if (add) points.Insert(at,point);
        else if (gesture.Kind == DiagramGestureKind.RemoveWaypoint) points.RemoveAt(at);
        else points[at] = point;
        return ApplyDiagram(snapshot.Value);
    }

    private Result<Unit> DisconnectDiagram(IWorkshopBlueprintEditingApi editor, WorkEdge edge)
    {
        var result = editor.DisconnectNodes(draft!,edge);
        if (!result.IsSuccess) return Fault(result.Error);
        fromNode = chosenOutput = "";
        return ApplyDiagram(result.Value);
    }

    private Result<Unit> DiagramButton(string action, string value)
    {
        if (page != Page.Graph || draft?.Content.Blueprint == null) return Message("这张蓝图已关闭。");
        if (action.StartsWith("Expose/",StringComparison.Ordinal))
        {
            var parts = action.Split('/');
            return parts.Length == 3 ? ToggleGroupField(parts[1],parts[2]) : Message("请重新选择组合参数。");
        }
        if (inspector == GraphPane.Parameters && action is "Fold" or "Ungroup")
        {
            string? group = draft.Content.Blueprint.Nodes.FirstOrDefault(n => n.Id == selectedNode)?.Group;
            return diagramMembers.TryGetValue("group:"+group,out var members)
                ? EditSelection(action,members,keepSelection:true) : Message("当前组合已移除。");
        }
        switch (action)
        {
            case "Fit":
                if (diagram != null) FitDiagram(diagram.Nodes,diagram.Frames,diagram.Links);
                return Refresh();
            case "Name":
                if (value.Trim().Length > 128) return Message("分组名称最多 128 个字符。");
                groupName = value.Trim(); return Refresh();
            case "Copy": return CopyDiagram(diagramSelection);
            case "Paste": return PasteDiagram(copiedFragment);
            default: return EditSelection(action,diagramSelection);
        }
    }

    private Result<Unit> ApplyDiagram(WorkBlueprint changed)
    {
        RememberGraph(draft!.Content.Blueprint!);
        var prior=draft.Content.Blueprint!;
        var removed=prior.Nodes.Where(n=>n.StatusId.Length>0).Select(n=>n.StatusId).Except(changed.Nodes.Select(n=>n.StatusId)).ToHashSet();
        if(removed.Count>0)draft.Content.OriginalReferences.RemoveAll(r=>r.Kind=="PublishedStatus"&&removed.Contains(r.Id));
        draft.Content.Blueprint = changed;
        ResetTransientInspector();
        return Edited();
    }

    private void ResetTransientInspector()
    {
        if (inspector is not (GraphPane.Issues or GraphPane.States)) return;
        bool hidden = inspectorHidden;
        Inspect(GraphPane.Parameters);
        inspectorHidden = hidden;
    }

    private void RememberGraph(WorkBlueprint original)
    {
        if (editing != null) return;
        graphUndo.Add(original);
        if (graphUndo.Count > HistoryLimit) graphUndo.RemoveAt(0);
        graphRedo.Clear();
    }
}
