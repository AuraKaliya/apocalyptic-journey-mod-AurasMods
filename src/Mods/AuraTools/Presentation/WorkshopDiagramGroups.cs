using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private static IEnumerable<(string Node, string Port, string Caption, string Source)> GroupFields(
        WorkBlueprint graph, WorkBlueprintGroup group, IReadOnlyDictionary<string,WorkNodeDefinition> types)
    {
        var linked = graph.Edges.Select(e => (e.To,e.Input)).ToHashSet();
        foreach (var node in graph.Nodes.Where(n => n.Group == group.Id))
        {
            if (!types.TryGetValue(node.TypeId,out var type) || type.Version != node.Version) continue;
            foreach (var (id,label,port) in ParameterRows(type))
            {
                // External wires always remain visible. Internal wires are never editable
                // as a literal on the combination. Disconnecting restores the user's choice.
                if (id == "note" || port != null && linked.Contains((node.Id,id))) continue;
                yield return (node.Id,id,label,type.Title);
            }
        }
    }

    private void AppendGroupFields(List<ViewComponent> rows, WorkBlueprint graph, WorkBlueprintNode current,
        IReadOnlyDictionary<string,WorkNodeDefinition> types)
    {
        var group = graph.Groups.FirstOrDefault(g => g.Id == current.Group);
        if (group == null) return;
        rows.Add(GuiControls.Section("ExposureTitle","在组合上显示"));
        var available = GroupFields(graph,group,types).OrderBy(f => f.Port == "object" ? 0 : 1).ToArray();
        if (available.Length == 0) rows.Add(Label("NoGroupFields","当前没有可单独显示的参数。"));
        foreach (var (node,port,caption,source) in available)
        {
            bool visible = group.Exposed.Any(p => p.NodeId == node && p.PortId == port);
            string suffix = node+"/"+port;
            rows.Add(GuiControls.TableRow("GroupParameter/"+suffix,
                GuiControls.CheckBox("D/Expose/"+suffix,caption,visible,visible || group.Exposed.Count < IWorkshopBlueprintEditingApi.MaxExposedParameters),
                Label("GroupSource/"+suffix,source)));
        }
    }

    private Result<Unit> ToggleGroupField(string nodeId, string portId)
    {
        if (workshop is not IWorkshopBlueprintApi api || draft?.Content.Blueprint == null) return Message("请重新打开蓝图。");
        var snapshot = api.ConvertGraph(draft);
        if (!snapshot.IsSuccess) return Fault(snapshot.Error);
        var graph = snapshot.Value;
        var node = graph.Nodes.FirstOrDefault(n => n.Id == nodeId);
        var current = graph.Nodes.FirstOrDefault(n => n.Id == selectedNode);
        var group = graph.Groups.FirstOrDefault(g => g.Id == node?.Group && g.Id == current?.Group);
        var catalog = api.GetNodeCatalog();
        if (!catalog.IsSuccess) return Fault(catalog.Error);
        if (group == null || !GroupFields(graph,group,catalog.Value.ToDictionary(d => d.TypeId,StringComparer.Ordinal))
            .Any(f => f.Node == nodeId && f.Port == portId)) return Message("请重新选择可公开的组合参数。");
        if (group.Exposed.RemoveAll(p => p.NodeId == nodeId && p.PortId == portId) == 0)
        {
            if (group.Exposed.Count >= IWorkshopBlueprintEditingApi.MaxExposedParameters) return Message("请先取消勾选其他参数。");
            group.Exposed.Add(new WorkGroupParameter { NodeId = nodeId, PortId = portId });
        }
        return ApplyDiagram(graph);
    }

    private static void PruneGroups(WorkBlueprint graph)
    {
        var groups = graph.Nodes.Where(n => n.Group.Length != 0).ToLookup(n => n.Group,n => n.Id,StringComparer.Ordinal);
        graph.Groups.RemoveAll(g => !groups.Contains(g.Id));
        foreach (var group in graph.Groups)
        {
            var remaining = groups[group.Id].ToHashSet(StringComparer.Ordinal);
            group.Exposed.RemoveAll(p => !remaining.Contains(p.NodeId));
        }
    }

    private static bool FormGroup(WorkBlueprint graph, WorkBlueprintNode[] targets, string name, bool folded,
        IReadOnlyDictionary<string,WorkNodeDefinition> types)
    {
        foreach (var node in targets) node.Group = "";
        PruneGroups(graph);
        if (graph.Groups.Count >= 128) return false;
        var group = new WorkBlueprintGroup
        {
            Id = "g"+Guid.NewGuid().ToString("N"), Collapsed = folded,
            Name = name.Length != 0 ? name : "分组 "+(graph.Groups.Count+1)
        };
        graph.Groups.Add(group);
        foreach (var node in targets) node.Group = group.Id;
        foreach (var field in GroupFields(graph,group,types).Take(IWorkshopBlueprintEditingApi.MaxExposedParameters))
            group.Exposed.Add(new WorkGroupParameter { NodeId = field.Node, PortId = field.Port });
        return true;
    }

    private Result<Unit> CopyDiagram(IReadOnlyCollection<string> targets, DiagramGesture? gesture = null)
    {
        if (workshop is not IWorkshopBlueprintEditingApi api || draft == null || targets.Count == 0)
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请先选择可复制的节点。");
        var result = api.CopyNodes(draft,targets);
        if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
        gesture?.ProvideCopyText(result.Value);
        copiedFragment = result.Value;
        if (!ReferenceEquals(targets,diagramSelection)) SelectMembers(targets);
        return Message("已复制 "+targets.Count+" 个节点及其内部连线。");
    }

    private Result<Unit> PasteDiagram(string text, string? fragmentName = null, bool keepClipboard = false)
    {
        if (workshop is not IWorkshopBlueprintEditingApi api || workshop is not IWorkshopBlueprintApi nodes ||
            draft == null || text.Length == 0) return Message("请选择此工坊的蓝图片段。");
        double offset = fragmentName == null ? 40 : 0;
        var result = api.PasteNodes(draft,text,offset,offset);
        if (!result.IsSuccess) return Fault(result.Error);
        var graph = result.Value.Graph;
        var ids = result.Value.Inserted.ToHashSet(StringComparer.Ordinal);
        var inserted = graph.Nodes.Where(n => ids.Contains(n.Id)).ToArray();
        if (inserted.Length == 0) return Message("片段没有可插入的节点。");
        if (fragmentName != null)
        {
            // Reuse the copied group's field choices. A loose selection becomes one
            // independently editable combination without retaining a link to the library.
            var existing = graph.Groups.FirstOrDefault(g => inserted.All(n => n.Group == g.Id));
            if (existing != null)
            {
                existing.Name = fragmentName;
                existing.Collapsed = true;
            }
            else
            {
                var catalog = nodes.GetNodeCatalog();
                if (!catalog.IsSuccess) return Fault(catalog.Error);
                if (!FormGroup(graph,inserted,fragmentName,true,catalog.Value.ToDictionary(d => d.TypeId,StringComparer.Ordinal)))
                    return Message("分组已达到 128 个。");
            }
            var origin = FreePosition(320,240);
            if (!MoveMembers(graph,ids,origin.X-inserted.Min(n => n.X),origin.Y-inserted.Min(n => n.Y)))
                return Message("片段位置超出画布范围，请先移动视野。");
        }
        if (!keepClipboard && fragmentName == null) copiedFragment = text;
        SelectMembers(ids);
        selectedNode = inserted[0].Id;
        if (!inspectorHidden) Inspect(GraphPane.Parameters);
        Reveal(inserted.Min(n => n.X),inserted.Min(n => n.Y),320,240);
        return ApplyDiagram(graph);
    }

    private Result<Unit> EditSelection(string action, IReadOnlyCollection<string> requested, double dx = 0, double dy = 0,
        bool keepSelection = false)
    {
        if (workshop is not IWorkshopBlueprintApi api || workshop is not IWorkshopBlueprintEditingApi editor ||
            draft?.Content.Blueprint is not {} original) return Message("这张蓝图已关闭。");
        var ids = requested.ToHashSet(StringComparer.Ordinal);
        if (action == "Arrange" || action == "ArrangeSelection")
            return ArrangeDiagram(action == "ArrangeSelection" || ids.Count > 1 ? ids : null);
        if (ids.Count == 0) return Message("请先选择需要编辑的节点。");
        if (action == "Focus")
        {
            var selected = diagram?.Nodes.Where(n => diagramMembers[n.Id].Any(ids.Contains)).ToArray();
            if (selected == null || selected.Length == 0) return Message("所选节点已退出。");
            SelectMembers(ids);
            FitDiagram(selected);
            return Refresh();
        }
        if (action == "Duplicate")
        {
            var copied = editor.CopyNodes(draft,ids);
            return copied.IsSuccess ? PasteDiagram(copied.Value,keepClipboard:true) : Fault(copied.Error);
        }
        if (action is "Delete" or "DeleteAndJoin")
        {
            var result = editor.DeleteNodes(draft,ids,action == "DeleteAndJoin");
            if (!result.IsSuccess) return Fault(result.Error);
            if (ids.Contains(fromNode)) fromNode = chosenOutput = "";
            SelectInDiagram("");
            return ApplyDiagram(result.Value);
        }
        var snapshot = api.ConvertGraph(draft);
        if (!snapshot.IsSuccess) return Fault(snapshot.Error);
        var graph = snapshot.Value;
        var targets = graph.Nodes.Where(n => ids.Contains(n.Id)).ToArray();
        if (targets.Length != ids.Count) return Message("所选节点已退出。");
        switch (action)
        {
            case "Move":
                if (dx == 0 && dy == 0) return Refresh();
                if (!MoveMembers(graph,ids,dx,dy)) return Message("移动超出蓝图坐标范围。");
                break;
            case "Group":
                var catalog = api.GetNodeCatalog();
                if (!catalog.IsSuccess) return Fault(catalog.Error);
                if (!FormGroup(graph,targets,groupName,false,catalog.Value.ToDictionary(t => t.TypeId,StringComparer.Ordinal)))
                    return Message("分组已达到 128 个。");
                groupName = "";
                break;
            case "Ungroup":
                if (targets.All(n => n.Group.Length == 0)) return Message("所选节点还没有分组。");
                foreach (var target in targets) target.Group = "";
                PruneGroups(graph);
                break;
            case "Fold":
                var groupIds = targets.Select(n => n.Group).ToHashSet(StringComparer.Ordinal);
                var groups = graph.Groups.Where(g => groupIds.Contains(g.Id)).ToArray();
                if (groups.Length == 0) return Message("所选节点还没有分组。");
                bool collapse = !groups.All(g => g.Collapsed);
                foreach (var group in groups) group.Collapsed = collapse;
                if (collapse) ids.UnionWith(graph.Nodes.Where(n => n.Group.Length > 0 && groupIds.Contains(n.Group)).Select(n => n.Id));
                break;
            default: return Message("未知的画布操作。");
        }
        SelectMembers(ids,keepSelection);
        return ApplyDiagram(graph);
    }
}
