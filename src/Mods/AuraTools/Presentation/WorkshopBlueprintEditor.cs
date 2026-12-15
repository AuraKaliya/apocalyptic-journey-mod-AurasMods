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
        ResetDiagram(); graphUndo.Clear(); graphRedo.Clear();
        Inspect(GraphPane.Parameters);
        nodeCategory = "Effect"; paletteHidden = false;
        graphIssues = Array.Empty<WorkDiagnostic>();
        previewUnits.Clear(); previewTarget = knownTargets = "";
        filter = fromNode = chosenOutput = selectedNode = ""; palettePage = nodePage = 0;
    }

    private Result<Unit> EnsureBlueprint()
    {
        if (draft?.Kind != WorkKind.Card || draft.Content.Blueprint != null) return Result<Unit>.Success(Unit.Value);
        if (workshop is not IWorkshopBlueprintApi api) return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"节点库暂不可用。");
        var result = api.ConvertGraph(draft);
        if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
        var graph = result.Value;
        if (draft.Revision.Value==0 && graph.Nodes.Count==1 && graph.Nodes[0].TypeId=="entry.Use")graph.Targeted=true;
        draft.Content.Blueprint = graph;
        draft.Content.Nodes.Clear(); draft.Content.Edges.Clear();
        ArrangeNodes(graph);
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
        SelectInDiagram(id);
        Inspect(GraphPane.Parameters);
        var projected = diagram?.Nodes.FirstOrDefault(n=>diagramMembers.TryGetValue(n.Id,out var ids) && ids.Contains(id));
        diagramScale = Math.Clamp(diagramScale,1,1.6);
        diagramX = (projected?.X??node.X)+(projected?.Width??216)*.5 - ViewDiagram.ViewWidth*.5/diagramScale;
        diagramY = (projected?.Y??node.Y)+(projected?.Height??150)*.5 - ViewDiagram.ViewHeight*.5/diagramScale;
        return Refresh();
    }

    private Result<Unit> EditBlueprint(string key,string value)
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
            case "Palette": paletteHidden=!paletteHidden; return Refresh();
            case "Inspector":
                if (inspector == GraphPane.Parameters && !inspectorHidden) inspectorHidden=true;
                else Inspect(GraphPane.Parameters);
                return Refresh();
            case "PalettePrev": palettePage--; return Refresh();
            case "PaletteNext": palettePage++; return Refresh();
            case "NodesPrev": nodePage--; return Refresh();
            case "NodesNext": nodePage++; return Refresh();
            case "StatesPrev": statePage--; return Refresh();
            case "StatesNext": statePage++; return Refresh();
            case "Category": nodeCategory = nodeCategory==arg ? "" : arg; return Refresh();
            case "StateSearch": statusQuery=value; statePage=0; return Refresh();
            case "States": return OpenStates();
            case "CancelWire": fromNode=chosenOutput=""; return Refresh();
            case "Node": return FocusNode(graph,arg);
            case "Locate":
                if (!int.TryParse(arg,out int index) || index<0 || index>=graphIssues.Count) return Message("请重新检查作品。");
                var path=graphIssues[index].Path.Split('.');
                return path.Length>1 ? FocusNode(graph,path[1]) : Message("请重新检查作品。");
            case "Edit": case "Nodes": case "Guide": case "Practice": case "Back":
                var pane = action switch
                {
                    "Edit"=>GraphPane.Edit,"Nodes"=>GraphPane.Nodes,"Guide"=>GraphPane.Guide,"Practice"=>GraphPane.Practice,
                    _=>GraphPane.Parameters
                };
                Inspect(inspector==pane && !inspectorHidden ? GraphPane.Parameters : pane);
                return Refresh();
        }
        var lookup = api.GetNodeCatalog(); if (!lookup.IsSuccess) return Fault(lookup.Error);
        var definitions = lookup.Value.ToDictionary(d => d.TypeId, StringComparer.Ordinal);
        var current = graph.Nodes.FirstOrDefault(n => n.Id == selectedNode);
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
        if(action=="State" && current!=null && spec?.RequiresStatus==true) return PickState(arg,current);
        WorkBlueprint? before = null;
        if (editing == null)
        {
            var prior = api.ConvertGraph(draft); if (!prior.IsSuccess) return Fault(prior.Error);
            before = prior.Value;
        }
        switch (action)
        {
            case "Targeted": graph.Targeted = !graph.Targeted; break;
            case "Arrange":
                ArrangeNodes(graph); diagram=null; restoredDiagramPosition=false; break;
            case "Add":
                if (graph.Nodes.Count >= 1024 || arg.StartsWith("entry.", StringComparison.Ordinal) && graph.Nodes.Any(n => n.TypeId == arg))
                    return Message("节点已满或该入口已存在。");
                int number = 1; while (graph.Nodes.Any(n => n.Id == "n" + number)) number++;
                var added = api.CreateNode(arg, "n" + number); if (!added.IsSuccess) return Fault(added.Error);
                PositionNewNode(graph,added.Value,current);
                graph.Nodes.Add(added.Value);
                if (fromNode.Length>0 && workshop is IWorkshopBlueprintEditingApi editor &&
                    graph.Nodes.FirstOrDefault(n=>n.Id==fromNode) is {} source && definitions.TryGetValue(source.TypeId,out var sourceType) &&
                    definitions.TryGetValue(arg,out var nodeType))
                {
                    var output = sourceType.Ports.FirstOrDefault(p=>p.Output && p.Id==chosenOutput);
                    var inputs = nodeType.Ports.Where(p=>!p.Output && p.Kind==output?.Kind).ToArray();
                    // Only one legal destination is unambiguous. Multiple ports remain an explicit player choice.
                    if(inputs.Length==1)
                    {
                        var link=editor.ConnectNodes(draft,new WorkEdge {From=fromNode,Output=chosenOutput,To=added.Value.Id,Input=inputs[0].Id});
                        if(!link.IsSuccess){graph.Nodes.Remove(added.Value);return Fault(link.Error);}
                        draft.Content.Blueprint=link.Value.Graph;fromNode=chosenOutput="";
                    }
                }
                SelectInDiagram(added.Value.Id);
                Inspect(GraphPane.Parameters);
                nodePage=(graph.Nodes.Count-1)/PageSize;
                if(arg.StartsWith("entry.",StringComparison.Ordinal) && Enum.TryParse<WorkTrigger>(arg.Substring(6),out var trigger))previewTrigger=trigger;
                break;
            default:
                if (current == null || spec == null) return Message("所选节点已失效。");
                if (action == "To")
                {
                    if (workshop is not IWorkshopBlueprintEditingApi connector) return Message("缺少蓝图连线服务。");
                    var proposed = new WorkEdge { From = fromNode, Output = chosenOutput, To = current.Id, Input = arg };
                    var connected = connector.ConnectNodes(draft, proposed);
                    if (!connected.IsSuccess) return Fault(connected.Error);
                    fromNode = chosenOutput = "";
                    if (!connected.Value.Changed) return Refresh();
                    draft.Content.Blueprint = connected.Value.Graph;
                }
                else if (action == "Detach") graph.Edges.RemoveAll(e => e.To == current.Id && e.Input == arg);
                else if (action == "Actor" && spec.DefaultActors.Contains(arg)) current.Actor = arg;
                else if (action == "Note" && current.TypeId == "node.Note") current.Label = value;
                else if (action == "Variable") current.VariableName = value.Trim();
                else if ((action is "Number" or "Ratio" or "Percent" or "Amount") && current.Numbers.TryGetValue(arg, out var operand))
                {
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
                }
                else return Message("该节点属性已失效。");
                break;
        }
        if (inspector is GraphPane.Issues or GraphPane.States) Inspect(GraphPane.Parameters);
        if (before != null) RememberGraph(before);
        return Edited();
    }
}
