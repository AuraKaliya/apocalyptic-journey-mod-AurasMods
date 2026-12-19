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
    private enum GraphPane { Parameters, Guide, Issues, Practice, Edit, States, Nodes, Limits }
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
        fields["graph.favorites"] = string.Join(",",favorites.OrderBy(n=>n,StringComparer.Ordinal));
        fields["graph.recent"] = string.Join(",",recent);
        fields["graph.hidePalette"] = (temporarySides?.Left??paletteHidden) ? "1" : "0";
        fields["graph.hideInspector"] = (temporarySides?.Right??inspectorHidden) ? "1" : "0";
    }

    private void RestoreBlueprintView(IReadOnlyDictionary<string,string> fields)
    {
        if (fields.TryGetValue("graph.category", out var category)) nodeCategory = category;
        temporarySides=null;
        if(fields.TryGetValue("graph.favorites",out var fav))
        {
            favorites.Clear();
            favorites.UnionWith(fav.Split(',',StringSplitOptions.RemoveEmptyEntries));
        }
        if(fields.TryGetValue("graph.recent",out var use))
        {
            recent.Clear();
            recent.AddRange(use.Split(',',StringSplitOptions.RemoveEmptyEntries).Distinct().Take(8));
        }
        paletteHidden = fields.TryGetValue("graph.hidePalette", out var left) && left == "1";
        inspectorHidden = fields.TryGetValue("graph.hideInspector", out var right) && right == "1";
    }

    private void Inspect(GraphPane pane)
    {
        if(pane!=GraphPane.Practice&&InTrial)EndChain();
        if(pane!=GraphPane.Nodes&&pane!=GraphPane.Limits)related.Clear();
        inspector = pane;
        inspectorHidden = false;
        if (pane != GraphPane.States)
        {
            statusCandidates = Array.Empty<ContentSnapshot>();
            displayedStatuses.Clear();
            statusQuery = "";
            statePage = 0;statusMeta.Clear();statusChosen=null;statusConfirm=false;originFilter=0;
        }
    }

    private void ShowBlueprintIssues(IReadOnlyList<WorkDiagnostic> issues)
    {
        graphIssues=issues;issueFilter=0;repairNode="";
        inspection=Trials.InspectBlueprint(draft!) is {IsSuccess:true} detail?detail.Value:null;
        Inspect(GraphPane.Issues);
    }

    private static ViewComponent GraphAction(string key,string caption,bool enabled=true,bool selected=false)
        => StudioButton(key,caption,enabled).WithAction(GuiActionRole.Choice,selected,size:GuiControlSize.Compact);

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
        if(!panOnly||diagram==null||trialTypes.Count==0)
        {
            var result=api.GetNodeCatalog();
            if(!result.IsSuccess)return Label("BlueprintError","节点库暂不可用。");
            trialPalette=result.Value;
            trialTypes=trialPalette.ToDictionary(d=>d.TypeId,StringComparer.Ordinal);
        }
        var types=trialTypes;compact=context.CompactCards;
        if(InTrial&&trialPage.Length>0)return PracticeWindow();
        if(InTrial&&plays.Count>1&&CurrentPlay?.Card.Content.Blueprint is {} chained)graph=chained;
        if(inspector==GraphPane.States&&graph.Nodes.FirstOrDefault(n=>n.Id==selectedNode) is {} statusNode)return StatusPicker(statusNode);
        var current = graph.Nodes.FirstOrDefault(n => n.Id == selectedNode);
        if (current == null) selectedNode = "";
        var pending = graph.Nodes.FirstOrDefault(n => n.Id == fromNode);
        var outlet = pending != null && types.TryGetValue(pending.TypeId,out var source)
            ? source.Ports.FirstOrDefault(p => p.Id == chosenOutput && p.Output) : null;
        if (outlet == null) fromNode = chosenOutput = "";
        var canvas=DrawDiagram(graph,types);
        if(InTrial)return TrialWorkspace(canvas,graph);
        var tools = new List<ViewComponent>();
        if(paletteHidden) tools.Add(GraphAction("B/Palette","节点库"));
        if(inspectorHidden || inspector!=GraphPane.Parameters) tools.Add(GraphAction("B/Inspector","参数"));
        tools.Add(GraphAction("B/Nodes","查找节点"));
        foreach(var entryNode in graph.Nodes.Where(n=>n.TypeId.StartsWith("entry.",StringComparison.Ordinal)).Take(3))
            tools.Add(GraphAction("B/Extra/Go/"+entryNode.Id,NodeName(entryNode,types).Replace("本牌",""),true,entryNode==current));
        tools.Add(Label("GraphSpace",""));
        if(outlet!=null)tools.Add(GraphAction("B/CancelWire","取消连线"));
        tools.Add(GraphAction("B/Edit","编辑",selected:!inspectorHidden && inspector==GraphPane.Edit));
        tools.Add(GraphAction("B/Arrange","整理",graph.Nodes.Count>1));
        tools.Add(GraphAction("D/Fit","全图",graph.Nodes.Count>0));
        tools.Add(GraphAction("B/Extra/ZoomOut","−",diagramScale>.0001));
        tools.Add(Label("GraphZoom",diagramScale.ToString("0.#%",CultureInfo.InvariantCulture)));
        tools.Add(GraphAction("B/Extra/ZoomIn","＋",diagramScale<3));
        var header=GuiControls.Toolbar("GraphTools",tools.ToArray());
        var left = paletteHidden ? null : NodePalette(graph,trialPalette,outlet);
        var right = inspectorHidden ? null : NodeInspector(graph,current,types,outlet);
        return GuiControls.Studio("GraphStudio",left,GuiControls.Workspace("GraphBody",header,canvas,new ViewComponent("GraphBody.Bottom",ComponentKind.Hidden)),right);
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

    private static string PaletteSection(WorkNodeDefinition type) =>
        PaletteGroup(type.TypeId)=="Value"&&type.Ports.Any(p=>p.Output&&p.Kind==WorkPortKind.Boolean)
            ?"Condition":PaletteGroup(type.TypeId);

    private static string PaletteTitle(WorkNodeDefinition type)=>PaletteSection(type) switch
    {
        "Condition"=>"条件判断","Value"=>"数值计算","Data"=>"战斗数据",_=>type.Category
    };

    private ViewComponent NodePalette(WorkBlueprint graph, IReadOnlyList<WorkNodeDefinition> all, WorkPort? outlet)
    {
        bool accepts(WorkNodeDefinition type) => outlet == null || type.Ports.Any(p => !p.Output && p.Kind == outlet.Kind);
        var rows = new List<ViewComponent>
        {
            GuiControls.Toolbar("PaletteBar",GuiControls.Section("PaletteTitle",outlet == null ? "节点库" : "可连接节点"), GraphAction("B/Palette","‹")),
            GuiControls.Search("B/Filter",filter,"搜索节点")
        };
        var seen = graph.Nodes.Select(n => n.TypeId).ToHashSet(StringComparer.Ordinal);
        var matches = all.Where(accepts).Where(n => filter.Length == 0 ||
            (n.Title+" "+PaletteTitle(n)+" "+n.Description).IndexOf(filter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        void AddNode(WorkNodeDefinition node)
        {
            bool duplicate = node.TypeId.StartsWith("entry.",StringComparison.Ordinal) && seen.Contains(node.TypeId);
            rows.Add(DiagramControls.Template("B/Add/"+node.TypeId,node.Title,DiagramStyle(node)+"."+DiagramIcon(node.TypeId),node.TypeId,!duplicate && graph.Nodes.Count < 1024)
                .WithHoverTable(new HoverTable(node.Title,new[]{PaletteTitle(node)},new[]{new[]{duplicate ? "该触发入口已在画布中。" : node.Description}})));
        }
        var builtIns=outlet==null?Combinations.Where(i=>Templates[i].IndexOf(filter.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray():Array.Empty<int>();
        void AddCombinations()
        {
            foreach(var i in builtIns)rows.Add(DiagramControls.Item("B/Extra/Combination/"+i,Templates[i],"group.Layers",graph.Nodes.Count<1024));
        }
        if (matches.Length == 0 && builtIns.Length==0) rows.Add(Label("NoMatches","没有符合条件的节点。"));
        else if (filter.Length != 0)
        {
            if(builtIns.Length>0){rows.Add(GuiControls.Section("CombinationSearch","常用组合"));AddCombinations();}
            palettePage = ClampPage(palettePage,Math.Max(matches.Length,1));
            foreach (var type in matches.Skip(palettePage*PageSize).Take(PageSize)) AddNode(type);
            if (matches.Length > PageSize) rows.Add(Pager("Palette",palettePage,matches.Length));
        }
        else
        {
            var open=nodeCategory.Split(',').ToHashSet(StringComparer.Ordinal);
            void Quick(string id,string title,IEnumerable<string> shortcuts)
            {
                rows.Add(DiagramControls.Group("B/Category/"+id,title,open.Contains(id)));
                if(!open.Contains(id))return;
                bool found=false;
                foreach(var key in shortcuts)
                {
                    if(matches.FirstOrDefault(n=>n.TypeId==key) is not {} node)continue;
                    found=true;
                    rows.Add(DiagramControls.Template("B/Extra/Add/"+id+"/"+key,node.Title,DiagramStyle(node)+"."+DiagramIcon(key),key,
                        graph.Nodes.Count<1024 && (!key.StartsWith("entry.",StringComparison.Ordinal)||!seen.Contains(key))));
                }
                if(!found)rows.Add(Label("Empty/"+id,id=="Recent"?"还没有使用记录。":"右键节点即可收藏。"));
            }
            Quick("Favorite","收藏",favorites);
            Quick("Recent","最近使用",recent);
            if(outlet==null)
            {
                rows.Add(DiagramControls.Group("B/Category/Combinations","常用组合",open.Contains("Combinations")));
                if(open.Contains("Combinations"))AddCombinations();
                rows.Add(DiagramControls.Group("B/Category/Fragments","个人片段",open.Contains("Fragments")));
                if(open.Contains("Fragments"))DrawPersonalFragments(rows);
            }
            foreach (var category in matches.GroupBy(PaletteSection))
            {
                bool expanded = open.Contains(category.Key);
                rows.Add(DiagramControls.Group("B/Category/"+category.Key,PaletteTitle(category.First()),expanded));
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
        else
        {
            bool folded = graph.Groups.Any(g => g.Collapsed && g.Id == current?.Group);
            rows.Add(GuiControls.Toolbar("InspectorBar",GuiControls.Section("InspectorHeading",folded ? "组合参数" : "节点参数"),
                GraphAction("B/Inspector","›")));
        }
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
            case GraphPane.Edit:DrawEditSelection(rows,graph);break;
            case GraphPane.Issues:DrawIssues(rows,graph,types);break;
            case GraphPane.Limits:DrawLimits(rows,graph);break;
            case GraphPane.Nodes:DrawNavigation(rows,graph,current,types);break;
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
        rows.Add(Label("GroupLabel","分组或片段名称"));
        rows.Add(new ViewComponent("D/Name",ComponentKind.Input,groupName,accessibleName:"分组名称"));
        rows.Add(GraphAction("D/Group","建立分组",selected));
        rows.Add(GraphAction("B/Extra/SaveFragment","存为个人片段",selected));
        rows.Add(GraphAction("D/ArrangeSelection","整理选区",diagramSelection.Count>1));
        rows.Add(GraphAction("D/Fold","折叠或展开",grouped));
        rows.Add(GraphAction("D/Ungroup","解除分组",grouped));
        rows.Add(GuiControls.Danger("D/Delete","删除选区",selected));
    }

    private void DrawNodeParameters(List<ViewComponent> rows,WorkBlueprint graph,WorkBlueprintNode? node,
        IReadOnlyDictionary<string,WorkNodeDefinition> types,WorkPort? outlet)
    {
        var folded = graph.Groups.FirstOrDefault(g => g.Collapsed && g.Id == node?.Group);
        rows.Add(GuiControls.Section("InspectorTitle",folded?.Name ?? (node == null ? "卡牌目标" : NodeName(node,types))));
        if (node != null && folded != null)
        {
            rows.Add(Label("GroupSize","内部节点　"+graph.Nodes.Count(n => n.Group == folded.Id)+" 个"));
            rows.Add(GraphAction("D/Fold","展开组合"));
            AppendGroupFields(rows,graph,node,types);
            rows.Add(GraphAction("B/Extra/SaveFragment","存为个人片段"));
            rows.Add(GraphAction("D/Ungroup","解除分组"));
            return;
        }
        if (node == null || node.TypeId == "entry.Use")
            rows.Add(GuiControls.Switch("B/Targeted","用牌时选目标",graph.Targeted));
        if (node == null)
        {
            rows.Add(Label("NoSelection",graph.Nodes.Count == 0 ? "从节点库添加触发入口。" : "选中节点查看参数和连线。"));
            return;
        }
        if (!types.TryGetValue(node.TypeId,out var type) || type.Version != node.Version)
        {
            rows.Add(Label("MissingType","此节点暂不可用，请检查来源或替换节点。"));
            rows.Add(GuiControls.Danger("D/Delete",diagramSelection.Count > 1 ? "删除选区" : "删除节点"));
            return;
        }
        rows.Add(Label("NodeDescription",type.Description));
        var nodes = graph.Nodes.ToDictionary(n => n.Id,StringComparer.Ordinal);
        var incoming = graph.Edges.ToLookup(e => (e.To,e.Input));
        var outgoing = graph.Edges.Where(e => e.From == node.Id).ToLookup(e => e.Output);
        void OfferConnection(WorkPort port)
        {
            if (outlet != null && outlet.Kind == port.Kind && fromNode != node.Id)
                rows.Add(GraphAction("B/To/"+port.Id,(incoming[(node.Id,port.Id)].Any() ? "替换" : "连入")+port.Label));
        }

        // Only the catalog's real ports and editable fields are visible. A connected
        // input reads its source but retains the author's literal for disconnection.
        foreach (var (id,label,port) in ParameterRows(type))
        {
            var edge = port == null ? null : incoming[(node.Id,id)].FirstOrDefault();
            var slot = NumberSlot(id,port);
            if (edge != null)
            {
                string heading = id switch { "object" => "作用对象", "condition" => "判断条件", _ => label };
                rows.Add(GuiControls.Section("Parameter/"+id,heading));
                nodes.TryGetValue(edge.From,out var source);
                rows.Add(Label("Origin/"+id,DescribeSource(source,types,nodes,incoming)));
                if (slot != null)
                {
                    string fallback = node.Numbers.TryGetValue(slot,out var saved) && saved.Filled
                        ? "断开后恢复固定值 "+FormatOperand(saved)+"。" : "断开后需填写固定值。";
                    if (source != null && source.TypeId.StartsWith("value.Read.",StringComparison.Ordinal))
                        rows.Add(new ViewComponent("Reading/"+id,ComponentKind.Text,"执行到这里时读取"+NodeName(source,types)+"。",resource:"settings.hint"));
                    rows.Add(new ViewComponent("Fallback/"+id,ComponentKind.Text,fallback,resource:"settings.hint"));
                }
                else if (id == "object" && type.DefaultActors.Contains(node.Actor))
                    rows.Add(Label("Fallback/"+id,"断开后恢复为"+ActorLabel(node.Actor)+"。"));
                rows.Add(GuiControls.TableRow("WireTools/"+id,
                    GraphAction("B/Extra/Source/"+id,"定位来源",source != null),GraphAction("B/Detach/"+id,"断开连线")));
            }
            else if (id == "object" && type.DefaultActors.Count > 0)
            {
                rows.Add(GuiControls.Section("TargetTitle","作用对象"));
                rows.Add(GuiControls.Segments("DefaultObject",type.DefaultActors.Select(a =>
                    GuiControls.Choice("B/Actor/"+a,ShortActorName(a),node.Actor == a)).ToArray()));
            }
            else if (id == "status")
            {
                string name = node.StatusId.Length == 0 ? "选择状态" : ResolveStatus(node.StatusId)?.Name ?? "状态已失效，重新选择";
                rows.Add(GraphAction("B/States",name));
            }
            else if (id == "note") rows.Add(GraphField("B/Note","注释",node.Label));
            else if (id == "variable") rows.Add(GraphField("B/Variable","名称",node.VariableName));
            else if (slot != null) DrawFixedValue(rows,node,type,slot,label);
            else if (port?.Required == true) rows.Add(Label("Need/"+id,"请连接"+label+"。"));
            if (port != null) OfferConnection(port);
        }

        var execution = type.Ports.Where(p => p.Kind == WorkPortKind.Execution).ToArray();
        if (execution.Length > 0)
        {
            rows.Add(GuiControls.Section("ExecutionTitle",execution.Count(p => p.Output) > 1 ? "执行出口" : "执行顺序"));
            foreach (var input in execution.Where(p => !p.Output))
            {
                var edge = incoming[(node.Id,input.Id)].FirstOrDefault();
                if (edge == null) rows.Add(Label("Origin/"+input.Id,"上一步　无"));
                else
                {
                    nodes.TryGetValue(edge.From,out var previous);
                    string source = NodeName(previous,types);
                    if (previous != null && types.TryGetValue(previous.TypeId,out var before) &&
                        before.Ports.Count(p => p.Output && p.Kind == WorkPortKind.Execution) > 1)
                        source += " · "+before.Ports.FirstOrDefault(p => p.Output && p.Id == edge.Output)?.Label;
                    rows.Add(GuiControls.Toolbar("Origin/"+input.Id,
                        GraphAction("B/Extra/Source/"+input.Id,"上一步　"+source,previous != null),
                        GraphAction("B/Detach/"+input.Id,"断开")));
                }
                OfferConnection(input);
            }
            foreach (var port in execution.Where(p => p.Output).OrderBy(p => p.Id == "next"))
            {
                bool active = fromNode == node.Id && chosenOutput == port.Id;
                string label = execution.Count(p => p.Output) == 1 ? "下一步" : port.Label;
                var edge = outgoing[port.Id].FirstOrDefault();
                string next = edge == null ? "无" : DescribeStep(nodes.TryGetValue(edge.To,out var step) ? step : null,types,incoming);
                string action = active ? "取消连线" : edge == null ? "从这里连接下一步" : "从这里重新连接下一步";
                rows.Add(GraphAction("B/From/"+port.Id,label+"　"+(active ? "取消连线" : next),selected:active)
                    .WithHoverTable(new HoverTable(label,new[] { next },new[] { new[] { action } })));
            }
        }
        foreach (var port in type.Ports.Where(p => p.Output && p.Kind != WorkPortKind.Execution))
        {
            bool active = fromNode == node.Id && chosenOutput == port.Id;
            rows.Add(GraphAction("B/From/"+port.Id,port.Label+(active ? " · 取消" : " · 连出"),selected:active));
            var targets = outgoing[port.Id].Select(e => NodeName(nodes.TryGetValue(e.To,out var to) ? to : null,types)).ToArray();
            if (targets.Length > 0) rows.Add(Label("Destinations/"+port.Id,"用于"+string.Join("、",targets)));
        }
        if (node.Group.Length > 0)
        {
            AppendGroupFields(rows,graph,node,types);
            rows.Add(GraphAction("D/Fold","折叠组合"));
        }
        rows.Add(GuiControls.Danger("D/Delete",diagramSelection.Count > 1 ? "删除选区" : "删除节点"));
    }

    private static void DrawFixedValue(List<ViewComponent> rows, WorkBlueprintNode node, WorkNodeDefinition type,
        string slot, string label)
    {
        if (!node.Numbers.TryGetValue(slot,out var number)) number = new WorkOperand { Ratio = type.NumberUnit == WorkNumberUnit.Ratio };
        rows.Add(GraphField("B/Number/"+slot,label,FormatOperand(number)));
        if (type.NumberUnit == WorkNumberUnit.Amount)
        {
            if (number.Ratio) rows.Add(GraphAction("B/Amount/"+slot,"改用实际数量"));
            return;
        }
        var choices = new List<ViewComponent>();
        if (type.NumberUnit != WorkNumberUnit.Ratio) choices.Add(GuiControls.Choice("B/Amount/"+slot,"数值",!number.Ratio));
        choices.Add(GuiControls.Choice("B/Ratio/"+slot,"比例",number.Ratio && !number.Percent));
        choices.Add(GuiControls.Choice("B/Percent/"+slot,"百分比",number.Percent));
        rows.Add(GuiControls.Segments("Formats/"+slot,choices.ToArray()));
    }

    private static string DescribeStep(WorkBlueprintNode? node, IReadOnlyDictionary<string,WorkNodeDefinition> types,
        ILookup<(string,string),WorkEdge> incoming)
    {
        string name = NodeName(node,types);
        if (node == null || incoming[(node.Id,"value")].Any() ||
            !node.Numbers.TryGetValue("a",out var operand) || !operand.Filled) return name;
        string amount = FormatOperand(operand);
        return node.TypeId switch
        {
            "effect.Damage" => "造成 "+amount+" 点普通伤害",
            "effect.TrueDamage" => "造成 "+amount+" 点真实伤害",
            "effect.Shield" => "给予 "+amount+" 点护盾",
            "effect.Heal" => "恢复 "+amount+" 点生命",
            "node.Repeat" => "重复 "+amount+" 次",
            _ => name
        };
    }

    // Read at most one comparison and its immediate inputs. A partially repaired
    // draft may still contain a missing source or a cycle.
    private static string DescribeSource(WorkBlueprintNode? node, IReadOnlyDictionary<string,WorkNodeDefinition> types,
        IReadOnlyDictionary<string,WorkBlueprintNode> nodes, ILookup<(string,string),WorkEdge> incoming)
    {
        string Source(WorkBlueprintNode? source)
        {
            if (source == null || !types.TryGetValue(source.TypeId,out var type) || source.Version != type.Version)
                return "来源已失效";
            if (source.TypeId == "value.Number" && source.Numbers.TryGetValue("a",out var literal) && literal.Filled)
                return FormatOperand(literal);
            if (source.TypeId.StartsWith("value.Read.",StringComparison.Ordinal) && type.DefaultActors.Count > 0)
            {
                string actor = ActorLabel(source.Actor);
                var target = incoming[(source.Id,"object")].FirstOrDefault();
                if (target != null) actor = NodeName(nodes.TryGetValue(target.From,out var bound) ? bound : null,types);
                string field = source.TypeId == "value.Read.Shield" ? "当前护盾" : type.Title;
                return actor+"的"+field;
            }
            if (source.VariableName.Length > 0 && (source.TypeId.StartsWith("node.Capture",StringComparison.Ordinal) ||
                source.TypeId.StartsWith("node.Pick",StringComparison.Ordinal))) return source.VariableName;
            return type.Title;
        }
        string comparison = node?.TypeId switch
        {
            "value.Less" => "低于", "value.Greater" => "高于", "value.AtLeast" => "不低于",
            "value.AtMost" => "不高于", "value.Equal" => "等于", "value.NotEqual" => "不等于", _ => ""
        };
        if (node == null || comparison.Length == 0) return Source(node);
        string InputText(string id)
        {
            var edge = incoming[(node.Id,id)].FirstOrDefault();
            if (edge != null) return Source(nodes.TryGetValue(edge.From,out var linked) ? linked : null);
            return node.Numbers.TryGetValue(id,out var value) && value.Filled ? FormatOperand(value) : "待填写";
        }
        return InputText("a")+comparison+" "+InputText("b");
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

    private static string StatusOwner(ContentSnapshot item) => item.Source==ContentSource.Game?"游戏本体":item.Id.Provider.Value;
}
