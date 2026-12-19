using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.GUI;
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
        EndChain();ResetDiagram(); graphUndo.Clear(); graphRedo.Clear();
        Inspect(GraphPane.Parameters);
        nodeCategory = "Effect"; paletteHidden = false;
        graphIssues = Array.Empty<WorkDiagnostic>();
        ResetTrial(true);ResetNavigation();
        filter = fromNode = chosenOutput = selectedNode = ""; palettePage = nodePage = 0;
    }

    private Result<Unit> EnsureBlueprint()
    {
        if (draft?.Kind != WorkKind.Card || draft.Content.Blueprint != null) return Result<Unit>.Success(Unit.Value);
        if (editing == null || workshop is not IWorkshopBlueprintApi api || workshop is not IWorkshopEditHistoryApi history)
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"编辑工作区或节点库暂不可用。");
        var result = api.ConvertGraph(draft);
        if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
        var graph = result.Value;
        var catalog = api.GetNodeCatalog();
        if (!catalog.IsSuccess) return Result<Unit>.Failure(catalog.Error);
        if (!ArrangeNodes(graph,catalog.Value.ToDictionary(t => t.TypeId,StringComparer.Ordinal)))
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"整理后的坐标超出画布范围。");
        var converted=history.ConvertEditorChains(editing,graph.Nodes.ToDictionary(node=>node.Id,node=>(node.X,node.Y),StringComparer.Ordinal));
        if (!converted.IsSuccess) return Result<Unit>.Failure(converted.Error);
        editing=converted.Value;
        draft=editing.Draft;
        recoveredView=editing.View;
        dirty=editing.Dirty||editing.SavedChanged;
        SelectInDiagram(graph.Nodes.FirstOrDefault()?.Id ?? "");
        return Result<Unit>.Success(Unit.Value);
    }

    private static int ClampPage(int pageNumber, int count) => Math.Max(0, Math.Min(pageNumber, Math.Max(0, count - 1) / PageSize));
    private static ViewComponent Pager(string name, int number, int count) =>
        GuiControls.TableRow(name+".Pages", GraphAction("B/"+name+"Prev","上页",number>0),
            Label(name+".Page",(number+1)+"/"+(Math.Max(0,count-1)/PageSize+1)),
            GraphAction("B/"+name+"Next","下页",(number+1)*PageSize<count));

    private Result<Unit> FocusNode(WorkBlueprint graph,string id)
    {
        var node = graph.Nodes.FirstOrDefault(n=>n.Id==id);
        if(node == null)return Message("此节点已移除。");
        SaveViewport(); SelectInDiagram(id);
        Inspect(GraphPane.Parameters);
        var projected = diagram?.Nodes.FirstOrDefault(n=>diagramMembers.TryGetValue(n.Id,out var ids) && ids.Contains(id));
        diagramScale = Math.Clamp(diagramScale,1,1.6);
        diagramX = (projected?.X??node.X)+(projected?.Width??216)*.5 - ViewDiagram.ViewWidth*.5/diagramScale;
        diagramY = (projected?.Y??node.Y)+(projected?.Height??150)*.5 - ViewDiagram.ViewHeight*.5/diagramScale;
        return Refresh();
    }

    private Result<Unit> AddDiagramNode(string typeId, DiagramGesture? gesture = null)
    {
        if (workshop is not IWorkshopBlueprintApi api || workshop is not IWorkshopBlueprintEditingApi editor ||
            draft?.Content.Blueprint is not {} graph) return Message("节点库暂不可用。");
        if (graph.Nodes.Count >= 1024 || typeId.StartsWith("entry.",StringComparison.Ordinal) && graph.Nodes.Any(n => n.TypeId == typeId))
            return Message("节点已满或该入口已存在。");
        var catalog = api.GetNodeCatalog();
        if (!catalog.IsSuccess) return Fault(catalog.Error);
        var type = catalog.Value.FirstOrDefault(t => t.TypeId == typeId);
        if (type == null) return Message("节点类型已失效。");
        // A missing source in a damaged draft still owns its identity.
        var reserved = graph.Nodes.Select(n => n.Id).Concat(graph.Edges.SelectMany(e => new[] { e.From,e.To })).ToHashSet(StringComparer.Ordinal);
        int number = 1;
        while (reserved.Contains("n"+number)) number++;
        var created = api.CreateNode(typeId,"n"+number);
        if (!created.IsSuccess) return Fault(created.Error);
        var node = created.Value;
        var size = NodeSize(node,type);
        if (gesture == null) (node.X,node.Y) = FreePosition(size.Width,size.Height);
        else
        {
            node.X = gesture.X;
            node.Y = gesture.Kind == DiagramGestureKind.InsertNode
                ? gesture.Y : FreeRow(gesture.X,gesture.Y,size.Width,size.Height);
        }
        if (!ValidPosition(node.X,node.Y)) return Message("新节点位置超出画布范围。");

        WorkEdge? wire = null;
        if (gesture?.Kind is DiagramGestureKind.CreateFromInput or DiagramGestureKind.CreateFromOutput)
        {
            bool output = gesture.Kind == DiagramGestureKind.CreateFromOutput;
            if (!diagramPorts.TryGetValue((gesture.Item,gesture.Port,output),out var pin)) return Message("起始端口已失效。");
            wire = output
                ? new WorkEdge { From = pin.Node, Output = pin.Port, To = node.Id, Input = gesture.EndPort }
                : new WorkEdge { From = node.Id, Output = gesture.EndPort, To = pin.Node, Input = pin.Port };
        }
        else if (gesture == null && fromNode.Length != 0)
        {
            var source = graph.Nodes.FirstOrDefault(n => n.Id == fromNode);
            var output = catalog.Value.FirstOrDefault(t => t.TypeId == source?.TypeId)?.Ports.FirstOrDefault(p => p.Output && p.Id == chosenOutput);
            var inputs = type.Ports.Where(p => !p.Output && p.Kind == output?.Kind).ToArray();
            if (inputs.Length == 0) return Message("请选择与当前出口匹配的节点。");
            // A palette click with several matching inputs still needs a port choice.
            if (inputs.Length == 1) wire = new WorkEdge { From = fromNode, Output = chosenOutput, To = node.Id, Input = inputs[0].Id };
        }

        Result<WorkBlueprint> result;
        if (gesture?.Kind == DiagramGestureKind.InsertNode)
        {
            var edge = ReadEndpoints(gesture);
            if (edge == null) return Message("请选择要插入的执行线。");
            var before = graph.Nodes.First(n => n.Id == edge.From);
            if (before.Group.Length > 0 && graph.Nodes.Any(n => n.Id == edge.To && n.Group == before.Group))
                node.Group = before.Group;
            var gap = PlanInsertion(graph,gesture,node,size.Width,size.Height);
            if (!ValidPosition(node.X,node.Y)) return Message("插入位置超出画布范围。");
            result = editor.InsertNode(draft,edge,node);
            if (result.IsSuccess && gap.Members != null && !MoveMembers(result.Value,gap.Members,gap.Offset,0))
                return Message("无法为新步骤留出位置，请先将右侧节点移回画布内。");
        }
        else if (wire != null) result = editor.AddConnectedNode(draft,node,wire);
        else
        {
            result = api.ConvertGraph(draft);
            if (result.IsSuccess) result.Value.Nodes.Add(node);
        }
        if (!result.IsSuccess) return Fault(result.Error);
        if (gesture != null || wire != null) fromNode = chosenOutput = "";
        SelectInDiagram(node.Id);
        if (gesture == null || !inspectorHidden) Inspect(GraphPane.Parameters);
        nodePage = graph.Nodes.Count/PageSize;
        if (typeId.StartsWith("entry.",StringComparison.Ordinal) && Enum.TryParse<WorkTrigger>(typeId.Substring(6),out var trigger))
            previewTrigger = trigger;
        RecentNode(typeId);
        Reveal(node.X,node.Y,size.Width,size.Height);
        return ApplyDiagram(result.Value);
    }

    private Result<Unit> EditBlueprint(string key,string value,string? memberId = null)
    {
        if (workshop is not IWorkshopBlueprintApi api || draft?.Content.Blueprint is not {} graph)
            return Message("这张蓝图已关闭。");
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
            case "Filter": filter=value; palettePage=0; return Refresh();
            case "Palette": temporarySides=null; paletteHidden=!paletteHidden; return Refresh();
            case "Inspector":
                temporarySides=null;
                if (inspector == GraphPane.Parameters && !inspectorHidden) inspectorHidden=true;
                else Inspect(GraphPane.Parameters);
                return Refresh();
            case "PalettePrev": palettePage--; return Refresh();
            case "PaletteNext": palettePage++; return Refresh();
            case "NodesPrev": nodePage--; return Refresh();
            case "NodesNext": nodePage++; return Refresh();
            case "StatesPrev": statePage--; return Refresh();
            case "StatesNext": statePage++; return Refresh();
            case "Category": return ToggleNodeCategory(arg);
            case "StateSearch": statusQuery=value; statePage=0;statusChosen=null; return Refresh();
            case "States":
                if (memberId != null) SelectInDiagram(memberId);
                return OpenStates();
            case "Add": return AddDiagramNode(arg);
            case "Arrange": return ArrangeDiagram(null);
            case "CancelWire": fromNode=chosenOutput=""; return Refresh();
            case "Node": return FocusNode(graph,arg);
            case "Locate":
                if (!int.TryParse(arg,out int index)||index<0||index>=Findings().Count())return Message("请重新检查作品。");
                var target=IssueNode(graph,Findings().ElementAt(index).Issue);
                return target!=null?FocusNode(graph,target.Id):Message("请重新检查作品。");
            case "Edit": case "Nodes": case "Guide": case "Practice": case "Back":
                var pane = action switch
                {
                    "Edit"=>GraphPane.Edit,"Nodes"=>GraphPane.Nodes,"Guide"=>GraphPane.Guide,"Practice"=>GraphPane.Practice,
                    _=>GraphPane.Parameters
                };
                if(pane==GraphPane.Practice&&!InTrial)StartPractice();
                else Inspect(inspector==pane && !inspectorHidden ? GraphPane.Parameters : pane);
                return Refresh();
        }
        var lookup = api.GetNodeCatalog(); if (!lookup.IsSuccess) return Fault(lookup.Error);
        var definitions = lookup.Value.ToDictionary(d => d.TypeId, StringComparer.Ordinal);
        var current = graph.Nodes.FirstOrDefault(n => n.Id == (memberId ?? selectedNode));
        definitions.TryGetValue(current?.TypeId ?? "", out var spec);
        if (action == "From")
        {
            if (current != null && spec != null && spec.Ports.Any(p => p.Output && p.Id == arg))
            {
                if (fromNode == current.Id && chosenOutput == arg) fromNode = chosenOutput = "";
                else { fromNode = current.Id; chosenOutput = arg; paletteHidden = false; }
            }
            return Refresh();
        }
        if(action=="State" && current!=null && spec?.RequiresStatus==true)return PreviewStatus(arg);
        if (current != null && action == "To")
            return ConnectDiagram(new WorkEdge { From = fromNode, Output = chosenOutput, To = current.Id, Input = arg });
        if (current != null && action == "Detach" && workshop is IWorkshopBlueprintEditingApi editor)
        {
            var edge = graph.Edges.FirstOrDefault(e => e.To == current.Id && e.Input == arg);
            return edge == null ? Message("所选连线已变化。") : DisconnectDiagram(editor,edge);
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
            default:
                if (current == null || spec == null || current.Version != spec.Version) return Message("所选节点已失效。");
                bool Linked(string port) => graph.Edges.Any(e => e.To == current.Id && e.Input == port);
                if (action == "Actor" && spec.DefaultActors.Contains(arg) && !Linked("object")) current.Actor = arg;
                else if (action == "Note" && current.TypeId == "node.Note")
                {
                    if (value.Length > 500) return Message("注释最多 500 个字符。");
                    current.Label = value;
                }
                else if (action == "Variable" && ParameterRows(spec).Any(f => f.Id == "variable"))
                {
                    if (value.Trim().Length > 32) return Message("名称最多 32 个字符。");
                    current.VariableName = value.Trim();
                }
                else if ((action is "Number" or "Ratio" or "Percent" or "Amount") && arg is "a" or "b" or "c")
                {
                    var field = ParameterRows(spec).FirstOrDefault(f => NumberSlot(f.Id,f.Port) == arg);
                    if (field.Id == null || field.Port != null && Linked(field.Id)) return Message("此处没有可编辑的固定值。");
                    if (action == "Amount" && spec.NumberUnit == WorkNumberUnit.Ratio) return Message("此处需要比例。");
                    if ((action is "Ratio" or "Percent") && spec.NumberUnit == WorkNumberUnit.Amount)
                        return Message("此处需要实际数量。");
                    if (!current.Numbers.TryGetValue(arg,out var operand)) operand = new WorkOperand();
                    if (action != "Number")
                    {
                        operand.Ratio = action!="Amount";
                        operand.Percent = action=="Percent";
                    }
                    else
                    {
                        string literal=value.Trim().Replace('％','%');
                        if(literal==FormatOperand(operand))return Refresh();
                        bool suffix=literal.EndsWith("%",StringComparison.Ordinal);
                        bool percent=suffix||operand.Percent;
                        if(percent&&spec.NumberUnit==WorkNumberUnit.Amount)return Message("此处需要实际数量。");
                        if (suffix)
                        {
                            literal = literal.Substring(0,literal.Length-1);
                            if(string.IsNullOrWhiteSpace(literal))return Message("请先输入数字。");
                        }
                        double n = 0;
                        if (literal.Length > 0 && (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out n) ||
                            double.IsNaN(n) || double.IsInfinity(n) || Math.Abs(percent ? n / 100 : n) > 1000000)) return Message("数值须为范围内的有限数字。");
                        operand.Filled = literal.Length > 0; operand.Value = percent ? n / 100 : n;
                        operand.Percent=percent;
                        operand.Ratio=percent||spec.NumberUnit==WorkNumberUnit.Ratio||
                            operand.Ratio&&spec.NumberUnit!=WorkNumberUnit.Amount;
                    }
                    current.Numbers[arg] = operand;
                }
                else return Message("该节点属性已失效。");
                break;
        }
        if (memberId != null)
        {
            SelectInDiagram(memberId);
            if (!inspectorHidden) Inspect(GraphPane.Parameters);
        }
        ResetTransientInspector();
        if (before != null) RememberGraph(before);
        return Edited();
    }
}
