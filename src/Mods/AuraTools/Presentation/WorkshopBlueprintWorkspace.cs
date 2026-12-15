using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private enum GraphPane { Parameters, Guide, Issues, Practice, Edit, States, Nodes }
    private GraphPane inspector;
    private bool paletteHidden, inspectorHidden;
    private string nodeCategory = "Effect", statusQuery = "";
    private int statePage;
    private ScopeRef graphScope;
    private string graphLocale = "";
    private IReadOnlyList<WorkDiagnostic> graphIssues = Array.Empty<WorkDiagnostic>();
    private IReadOnlyList<ContentSnapshot> statusCandidates = Array.Empty<ContentSnapshot>();
    private readonly Dictionary<string, ContentSnapshot> displayedStatuses = new(StringComparer.Ordinal);

    private void CaptureBlueprintView(IDictionary<string,string> fields)
    {
        fields["graph.category"] = nodeCategory;
        fields["graph.hidePalette"] = paletteHidden ? "1" : "0";
        fields["graph.hideInspector"] = inspectorHidden ? "1" : "0";
    }

    private void RestoreBlueprintView(IReadOnlyDictionary<string,string> fields)
    {
        if (fields.TryGetValue("graph.category", out var category)) nodeCategory = category;
        paletteHidden = fields.TryGetValue("graph.hidePalette", out var left) && left == "1";
        inspectorHidden = fields.TryGetValue("graph.hideInspector", out var right) && right == "1";
    }

    private void Inspect(GraphPane pane)
    {
        inspector = pane;
        inspectorHidden = false;
        if (pane != GraphPane.States)
        {
            statusCandidates = Array.Empty<ContentSnapshot>();
            displayedStatuses.Clear();
            statusQuery = "";
            statePage = 0;
        }
    }

    private void ShowBlueprintIssues(IReadOnlyList<WorkDiagnostic> issues)
    {
        graphIssues = issues;
        Inspect(GraphPane.Issues);
    }

    private static ViewComponent GraphAction(string key,string caption,bool enabled=true,bool selected=false)
        => GuiControls.Action(key,caption,enabled).WithAction(GuiActionRole.Choice,selected,size:GuiControlSize.Compact);

    private static ViewComponent GraphField(string key,string caption,string value)
        => GuiControls.TableRow("field."+key,Label("caption."+key,caption),new ViewComponent(key,ComponentKind.Input,value,accessibleName:caption));

    private static string NodeName(WorkBlueprintNode? node, IReadOnlyDictionary<string,WorkNodeDefinition> types)
        => node != null && types.TryGetValue(node.TypeId, out var type) ? type.Title : "节点不可用";

    private ViewComponent BlueprintWorkspace(ViewContext context)
    {
        graphScope = context.Scope;
        graphLocale = context.Language;
        if (draft?.Content.Blueprint is not {} graph || workshop is not IWorkshopBlueprintApi api)
            return Label("NoBlueprint","效果蓝图未能加载，请重新打开作品。");
        var result = api.GetNodeCatalog();
        if (!result.IsSuccess) return Label("BlueprintError","节点库暂不可用。");
        var types = result.Value.ToDictionary(d => d.TypeId, StringComparer.Ordinal);
        var current = graph.Nodes.FirstOrDefault(n => n.Id == selectedNode);
        if (current == null) selectedNode = "";
        var pending = graph.Nodes.FirstOrDefault(n => n.Id == fromNode);
        var outlet = pending != null && types.TryGetValue(pending.TypeId,out var source)
            ? source.Ports.FirstOrDefault(p => p.Id == chosenOutput && p.Output) : null;
        if (outlet == null) fromNode = chosenOutput = "";
        var canvas = DrawDiagram(graph, types);
        var header = GuiControls.Toolbar("GraphTools",
            GraphAction("B/Palette","节点库",selected:!paletteHidden),
            GraphAction("B/Arrange","整理",graph.Nodes.Count > 1),
            GraphAction("D/Fit","全图",graph.Nodes.Count > 0),
            Label("GraphZoom",diagramScale.ToString("0.#%",CultureInfo.InvariantCulture)),
            GraphAction("B/Edit","编辑",selected:!inspectorHidden && inspector == GraphPane.Edit),
            GraphAction("B/Inspector","参数",selected:!inspectorHidden && inspector == GraphPane.Parameters));
        var footer = outlet == null
            ? GuiControls.Toolbar("GraphInfo",
                GraphAction("B/Nodes","节点 " + graph.Nodes.Count,selected:!inspectorHidden && inspector == GraphPane.Nodes),
                Label("GraphWires","连线 " + graph.Edges.Count),
                GraphAction("B/Guide","指南",selected:!inspectorHidden && inspector == GraphPane.Guide))
            : GuiControls.Toolbar("GraphInfo",
                GraphAction("B/Nodes","节点",selected:!inspectorHidden && inspector==GraphPane.Nodes),
                Label("WireOrigin",NodeName(pending,types)+" · "+outlet.Label+"   选择目标端口"),
                GraphAction("B/CancelWire","取消连线"));
        var left = paletteHidden ? null : NodePalette(graph,result.Value,outlet);
        var right = inspectorHidden ? null : NodeInspector(graph,current,types,outlet);
        return GuiControls.Studio("GraphStudio",left,GuiControls.Workspace("GraphBody",header,canvas,footer),right);
    }

    private static string PaletteGroup(string typeId)
    {
        if(typeId.StartsWith("entry.",StringComparison.Ordinal))return "Entry";
        if(typeId.StartsWith("effect.",StringComparison.Ordinal))return "Effect";
        if(typeId.StartsWith("object.",StringComparison.Ordinal) || typeId.StartsWith("node.Pick",StringComparison.Ordinal))return "Actor";
        if(typeId.StartsWith("value.Read.",StringComparison.Ordinal))return "Data";
        if(typeId.StartsWith("value.",StringComparison.Ordinal))return "Value";
        if(typeId.StartsWith("node.Capture",StringComparison.Ordinal))return "Variable";
        return typeId=="node.Note"?"Note":"Flow";
    }

    private static string PaletteTone(string typeId) => PaletteGroup(typeId) switch
    {
        "Entry"=>"Warm","Effect"=>"Rose","Actor"=>"Green","Data"=>"Teal","Value"=>"Aqua","Flow"=>"Purple",_=>""
    };

    private ViewComponent NodePalette(WorkBlueprint graph, IReadOnlyList<WorkNodeDefinition> all, WorkPort? outlet)
    {
        bool accepts(WorkNodeDefinition type) => outlet == null || type.Ports.Any(p => !p.Output && p.Kind == outlet.Kind);
        var rows = new List<ViewComponent>
        {
            GuiControls.Section("PaletteTitle",outlet == null ? "节点库" : "可连接节点"),
            GuiControls.Search("B/Filter",filter,"搜索节点")
        };
        var seen = graph.Nodes.Select(n => n.TypeId).ToHashSet(StringComparer.Ordinal);
        var matches = all.Where(accepts).Where(n => filter.Length == 0 ||
            (n.Title+" "+n.Category+" "+n.Description).IndexOf(filter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        void AddNode(WorkNodeDefinition node)
        {
            bool duplicate = node.TypeId.StartsWith("entry.",StringComparison.Ordinal) && seen.Contains(node.TypeId);
            rows.Add(DiagramControls.Item("B/Add/"+node.TypeId,node.Title,PaletteTone(node.TypeId),!duplicate && graph.Nodes.Count < 1024)
                .WithHoverTable(new HoverTable(node.Title,new[]{node.Category},new[]{new[]{duplicate ? "该触发入口已在画布中。" : node.Description}})));
        }
        if (matches.Length == 0) rows.Add(Label("NoMatches","没有符合条件的节点。"));
        else if (filter.Length != 0)
        {
            palettePage = ClampPage(palettePage,matches.Length);
            foreach (var type in matches.Skip(palettePage*PageSize).Take(PageSize)) AddNode(type);
            if (matches.Length > PageSize) rows.Add(Pager("Palette",palettePage,matches.Length));
        }
        else
        {
            foreach (var category in matches.GroupBy(d => PaletteGroup(d.TypeId)))
            {
                bool expanded = nodeCategory == category.Key;
                rows.Add(DiagramControls.Group("B/Category/"+category.Key,category.First().Category+"  "+category.Count(),expanded));
                if (expanded) foreach (var type in category) AddNode(type);
            }
        }
        return GuiControls.List("NodePalette",rows);
    }

    private ViewComponent NodeInspector(WorkBlueprint graph, WorkBlueprintNode? current,
        IReadOnlyDictionary<string,WorkNodeDefinition> types, WorkPort? outlet)
    {
        var rows = new List<ViewComponent>();
        if (inspector != GraphPane.Parameters)
            rows.Add(GraphAction("B/Back","返回节点参数"));
        switch (inspector)
        {
            case GraphPane.Guide:
                rows.Add(GuiControls.Section("GuideTitle","蓝图操作"));
                rows.Add(Label("GuideLink","从节点库添加效果。拖动金色执行端口连接先后顺序，同色数据端口传递数值、条件或目标。"));
                rows.Add(Label("GuideButtons","也可在参数栏选择出口，再点目标节点的输入端口。选好出口后，节点库会列出可接的节点。"));
                rows.Add(GuiControls.Section("GuideKeys","画布快捷键"));
                rows.Add(Label("GuideMove","中键或空格拖动平移，滚轮缩放。按 F 显示全图。拖动画布空白处框选，按住 Shift 加选。"));
                rows.Add(Label("GuideHistory","Ctrl + C 复制，Ctrl + V 粘贴，Delete 删除选区。Ctrl + Z 撤销，Ctrl + Y 重做。"));
                break;
            case GraphPane.Issues:
                rows.Add(GuiControls.Section("CheckTitle","作品检查"));
                if (graphIssues.Count == 0) rows.Add(Label("Valid","当前作品检查通过。"));
                for (int i=0;i<graphIssues.Count;i++)
                {
                    var issue = graphIssues[i];
                    var parts = issue.Path.Split('.');
                    var node = parts.Length > 1 && parts[0]=="blueprint" ? graph.Nodes.FirstOrDefault(n=>n.Id==parts[1]) : null;
                    rows.Add(Label("Issue."+i,IssueCaption(issue)));
                    if (node != null) rows.Add(GraphAction("B/Locate/"+i,"定位 "+NodeName(node,types)));
                }
                break;
            case GraphPane.Practice:
                rows.Add(GuiControls.Section("PracticeTitle","效果试算"));
                DrawPreview(rows); break;
            case GraphPane.States: DrawStates(rows,current); break;
            case GraphPane.Edit:
                DrawEditSelection(rows,graph); break;
            case GraphPane.Nodes:
                rows.Add(GuiControls.Section("OutlineTitle","定位节点"));
                nodePage = ClampPage(nodePage,graph.Nodes.Count);
                foreach (var node in graph.Nodes.Skip(nodePage*PageSize).Take(PageSize))
                    rows.Add(DiagramControls.Item("B/Node/"+node.Id,NodeName(node,types),"",selected:node==current));
                if (graph.Nodes.Count > PageSize) rows.Add(Pager("Nodes",nodePage,graph.Nodes.Count));
                break;
            default:
                DrawNodeParameters(rows,graph,current,types,outlet); break;
        }
        // A fresh scroll origin for a new selection prevents parameters from opening below the fold.
        return GuiControls.List("Inspector/"+inspector+(inspector==GraphPane.Parameters?"/"+selectedNode:""),rows);
    }

    private static string IssueCaption(WorkDiagnostic issue)
    {
        if (issue.Path == "dependencies") return "有素材缺失或重复，请检查作品依赖。";
        if (issue.Path.StartsWith("blueprint.",StringComparison.Ordinal) && issue.Message.Contains("来源已更换"))
            return "状态来源已变化，请在「更多」的「作品引用」中确认新来源，或改选其他状态。";
        return issue.Message;
    }

    private void DrawEditSelection(List<ViewComponent> rows, WorkBlueprint graph)
    {
        bool selected = diagramSelection.Count > 0;
        bool grouped = graph.Nodes.Any(n => n.Group.Length > 0 && diagramSelection.Contains(n.Id));
        rows.Add(GuiControls.Section("SelectionTitle","选中 "+diagramSelection.Count+" 个节点"));
        rows.Add(GuiControls.TableRow("Clip",GraphAction("D/Copy","复制",selected),GraphAction("D/Paste","粘贴",copiedFragment.Length>0)));
        rows.Add(Label("GroupLabel","分组名称"));
        rows.Add(new ViewComponent("D/Name",ComponentKind.Input,groupName,accessibleName:"分组名称"));
        rows.Add(GraphAction("D/Group","建立分组",selected));
        rows.Add(GraphAction("D/Fold","折叠或展开",grouped));
        rows.Add(GraphAction("D/Ungroup","解除分组",grouped));
        rows.Add(GuiControls.Danger("D/Delete","删除选区",selected));
    }

    private void DrawNodeParameters(List<ViewComponent> rows,WorkBlueprint graph,WorkBlueprintNode? node,
        IReadOnlyDictionary<string,WorkNodeDefinition> types,WorkPort? outlet)
    {
        rows.Add(GuiControls.Section("InspectorTitle",node==null?"卡牌目标":NodeName(node,types)));
        if (node == null || node.TypeId=="entry.Use")
            rows.Add(GuiControls.Switch("B/Targeted","用牌时选目标",graph.Targeted));
        if (node == null || !types.TryGetValue(node.TypeId,out var type))
        {
            rows.Add(Label("NoSelection",graph.Nodes.Count==0?"从节点库添加触发入口。":"选中节点查看参数和连线。"));
            return;
        }
        var incoming = graph.Edges.Where(e => e.To == node.Id).ToLookup(e=>e.Input);
        rows.Add(Label("NodeDescription",type.Description));
        if (type.DefaultActors.Count > 0 && !incoming["object"].Any())
        {
            rows.Add(GuiControls.Section("TargetTitle","作用对象"));
            rows.Add(GuiControls.Segments("DefaultObject",type.DefaultActors.Select(a =>
                GuiControls.Choice("B/Actor/"+a,ShortActorName(a),node.Actor==a)).ToArray()));
        }
        if (type.RequiresStatus)
        {
            string stateName = "选择状态";
            if (node.StatusId.Length>0)
            {
                var found = content.ResolveNative(ContentKind.Buff,node.StatusId,graphScope,graphLocale);
                stateName = found.IsSuccess && IsNamedStatus(found.Value) ? found.Value.Name : "状态已失效，重新选择";
            }
            rows.Add(GraphAction("B/States",stateName));
        }
        if (node.TypeId=="node.Note") rows.Add(GraphField("B/Note","注释",node.Label));
        if (node.TypeId.StartsWith("node.Capture",StringComparison.Ordinal) || node.TypeId.StartsWith("node.Pick",StringComparison.Ordinal))
            rows.Add(GraphField("B/Variable","命名",node.VariableName));
        foreach (var pair in node.Numbers.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            var port = type.Ports.FirstOrDefault(p=>!p.Output && (p.Id==pair.Key || pair.Key=="a" && p.Id=="value"));
            if (port != null && incoming[port.Id].Any()) continue;
            rows.Add(GraphField("B/Number/"+pair.Key,port?.Label??"数值",FormatOperand(pair.Value)));
            if(type.NumberUnit!=WorkNumberUnit.Amount||pair.Value.Ratio)
            {
                var formats=new List<ViewComponent>();
                if(type.NumberUnit!=WorkNumberUnit.Ratio)
                    formats.Add(GuiControls.Choice("B/Amount/"+pair.Key,"数值",!pair.Value.Ratio));
                if(type.NumberUnit!=WorkNumberUnit.Amount)
                {
                    formats.Add(GuiControls.Choice("B/Ratio/"+pair.Key,"比例",pair.Value.Ratio&&!pair.Value.Percent));
                    formats.Add(GuiControls.Choice("B/Percent/"+pair.Key,"百分比",pair.Value.Percent));
                }
                rows.Add(GuiControls.Segments("Formats/"+pair.Key,formats.ToArray()));
            }
        }
        if (type.Ports.Count>0) rows.Add(GuiControls.Section("PortsTitle","连线"));
        foreach (var port in type.Ports)
        {
            if (port.Output)
            {
                bool active = fromNode==node.Id && chosenOutput==port.Id;
                var edges=graph.Edges.Where(e=>e.From==node.Id && e.Output==port.Id).ToArray();
                rows.Add(GraphAction("B/From/"+port.Id,port.Label+(active?" · 取消":" · 连出"),selected:active));
                if(edges.Length>0)rows.Add(Label("Destinations/"+port.Id,"到 "+string.Join("、",edges.Select(e=>NodeName(graph.Nodes.FirstOrDefault(n=>n.Id==e.To),types)))));
            }
            else
            {
                var edge=incoming[port.Id].FirstOrDefault();
                if (edge!=null)
                {
                    rows.Add(Label("Origin/"+port.Id,port.Label+" · 来自 "+NodeName(graph.Nodes.FirstOrDefault(n=>n.Id==edge.From),types)));
                    rows.Add(GraphAction("B/Detach/"+port.Id,"断开"+port.Label));
                }
                if (outlet!=null)
                    rows.Add(GraphAction("B/To/"+port.Id,"连入"+port.Label,fromNode!=node.Id && outlet.Kind==port.Kind));
                else if(edge==null && port.Required)rows.Add(Label("Need/"+port.Id,port.Label+" 需要连入"));
            }
        }
        if (node.Group.Length != 0) rows.Add(GraphAction("D/Fold","折叠或展开分组"));
        rows.Add(GuiControls.Danger("D/Delete",diagramSelection.Count>1?"删除选区":"删除节点"));
    }

    private static string ShortActorName(string actor) => actor switch
    {
        "Self"=>"自己","Target"=>"目标","Current"=>"当前","Enemies"=>"敌方","Friends"=>"友方","All"=>"全场",_=>"角色"
    };

    private static string FormatOperand(WorkOperand value) => value.Filled
        ? (value.Value*(value.Percent?100:1)).ToString("G15",CultureInfo.InvariantCulture)+(value.Percent?"%":"") : "";

    private ContentSnapshot? ResolveStatus(string id)
    {
        var match=content.ResolveNative(ContentKind.Buff,id,graphScope,graphLocale);
        return match.IsSuccess&&IsNamedStatus(match.Value)?match.Value:null;
    }

    private static bool IsNamedStatus(ContentSnapshot item) => item.IsAvailable && !string.IsNullOrWhiteSpace(item.NativeId)
        && !string.IsNullOrWhiteSpace(item.Name) && item.Name != item.NativeId;

    private Result<Unit> OpenStates()
    {
        var result = content.ListContributions(new ContentQuery(graphScope,ContentKind.Buff,locale:graphLocale));
        if (!result.IsSuccess) return Message("状态目录暂时不可用。");
        statusCandidates = result.Value.Rows.Where(IsNamedStatus).OrderBy(s=>s.Name,StringComparer.CurrentCulture).ToArray();
        Inspect(GraphPane.States);
        statusQuery = ""; statePage = 0;
        return Refresh();
    }

    private void DrawStates(List<ViewComponent> rows,WorkBlueprintNode? selected)
    {
        rows.Add(GuiControls.Section("StateTitle","选择状态"));
        rows.Add(GuiControls.Search("B/StateSearch",statusQuery,"搜索名称或来源"));
        displayedStatuses.Clear();
        var matches = statusCandidates.Where(s => (s.Name+" "+StatusOwner(s)).IndexOf(statusQuery.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray();
        int index = 0;
        statePage = ClampPage(statePage,matches.Length);
        foreach (var item in matches.Skip(statePage*PageSize).Take(PageSize))
        {
            string key = (index++).ToString(CultureInfo.InvariantCulture);
            displayedStatuses.Add(key,item);
            rows.Add(DiagramControls.Item("B/State/"+key,item.Name,"",selected:item.NativeId==selected?.StatusId)
                .WithHoverTable(new HoverTable(item.Name,new[]{StatusOwner(item)},new[]{new[]{item.Description}})));
        }
        if (matches.Length == 0) rows.Add(Label("StatusEmpty","没有找到可用的状态。"));
        if (matches.Length > PageSize) rows.Add(Pager("States",statePage,matches.Length));
    }

    private static string StatusOwner(ContentSnapshot item) => item.Source == ContentSource.Game ? "游戏" : item.Id.Provider.Value;

    private Result<Unit> PickState(string key,WorkBlueprintNode node)
    {
        if (!displayedStatuses.TryGetValue(key,out var choice)) return Message("请重新选择状态。");
        var current = content.ResolveNative(ContentKind.Buff,choice.NativeId!,graphScope,graphLocale);
        if (!current.IsSuccess || !IsNamedStatus(current.Value) || !current.Value.Id.Equals(choice.Id) ||
            !current.Value.Revision.Equals(choice.Revision) ||
            workshop is IWorkshopExchangeApi exchange && !exchange.CurrentStatusSource(choice.NativeId!).IsSuccess)
            return Message("状态来源发生变化，请重新打开状态目录。");
        node.StatusId = choice.NativeId!;
        Inspect(GraphPane.Parameters);
        return Edited();
    }
}
