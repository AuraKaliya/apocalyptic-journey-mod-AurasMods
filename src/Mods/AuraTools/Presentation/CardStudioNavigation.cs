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
    private string findNode="", focusKind="";
    private WorkDiagnostic? pendingRepair;
    private int issueFilter;
    private BlueprintInspection? inspection;
    private readonly HashSet<string> related=new(StringComparer.Ordinal);
    private readonly List<(double X,double Y,double Scale,string Selected)> viewsBack=new();
    private void SaveViewport()
    {
        var item=(diagramX,diagramY,diagramScale,selectedNode);
        if(viewsBack.Count>0&&viewsBack.Last()==item)return;
        if(viewsBack.Count==32)viewsBack.RemoveAt(0);
        viewsBack.Add(item);
    }
    private void ResetNavigation()
    {
        related.Clear();viewsBack.Clear();findNode=focusKind="";pendingRepair=null;inspection=null;issueFilter=0;
        statusChosen=null;statusConfirm=false;originFilter=0;
    }
    private static HashSet<string> Connected(WorkBlueprint graph,string id,bool down)
    {
        var lookup=graph.Edges.ToLookup(e=>down?e.From:e.To);
        var result=new HashSet<string>{id};
        var pending=new Queue<string>();pending.Enqueue(id);
        while(pending.Count>0)
        {
            foreach(var edge in lookup[pending.Dequeue()])
            {
                string next=down?edge.To:edge.From;
                if(result.Add(next))pending.Enqueue(next);
            }
        }
        return result;
    }
    private static HashSet<string> EntryChain(WorkBlueprint graph,string entry)
    {
        var chain=Connected(graph,entry,true);
        var inputs=graph.Edges.ToLookup(e=>e.To);
        var q=new Queue<string>(chain);
        while(q.Count>0)foreach(var e in inputs[q.Dequeue()])if(chain.Add(e.From))q.Enqueue(e.From);
        return chain;
    }
    private Result<Unit> JumpEntry(WorkBlueprint graph,string id)
    {
        if(!graph.Nodes.Any(n=>n.Id==id&&n.TypeId.StartsWith("entry.",StringComparison.Ordinal)))return Message("此入口已移除。");
        SaveViewport();SelectInDiagram(id);related.Clear();related.UnionWith(EntryChain(graph,id));focusKind="当前入口";
        if(diagram!=null)FitDiagram(diagram.Nodes.Where(n=>diagramMembers[n.Id].Any(related.Contains)).ToArray());
        return Refresh();
    }
    private Result<Unit> Navigate(string action,string value,WorkBlueprint graph)
    {
        var current=graph.Nodes.FirstOrDefault(n=>n.Id==selectedNode);
        if(action=="Search"){findNode=value;nodePage=0;return Refresh();}
        if(action=="Previous"&&viewsBack.Count>0)
        {
            var old=viewsBack.Last();viewsBack.RemoveAt(viewsBack.Count-1);
            diagramX=old.X;diagramY=old.Y;diagramScale=old.Scale;
            SelectInDiagram(graph.Nodes.Any(n=>n.Id==old.Selected)?old.Selected:"");related.Clear();return Refresh();
        }
        if(action=="Clear"){related.Clear();findNode=focusKind="";nodePage=0;return Refresh();}
        if(action=="Limits"){inspection=Trials.InspectBlueprint(draft!) is {IsSuccess:true} info?info.Value:null;Inspect(GraphPane.Limits);return Refresh();}
        if(action=="ArrangeSelection")return ArrangeDiagram(new HashSet<string>(diagramSelection));
        if(current==null)return Message("请先选择蓝图节点。");
        var group=graph.Nodes.Where(n=>current.Group.Length>0&&n.Group==current.Group).Select(n=>n.Id).ToHashSet();
        if(action=="ArrangeGroup")return ArrangeDiagram(group);
        var upstream=Connected(graph,selectedNode,false);
        var entry=graph.Nodes.FirstOrDefault(n=>upstream.Contains(n.Id)&&n.TypeId.StartsWith("entry.",StringComparison.Ordinal));
        if(action=="ArrangeEntry")return entry==null?Message("此节点尚未接入入口。"):ArrangeDiagram(EntryChain(graph,entry.Id));
        SaveViewport();related.Clear();findNode="";nodePage=0;
        switch(action)
        {
            case "Group":focusKind="当前分组";related.UnionWith(group);break;
            case "Chain":focusKind="执行链";if(entry!=null)related.UnionWith(EntryChain(graph,entry.Id));break;
            case "Up":focusKind="上游";related.UnionWith(upstream);break;
            case "Down":focusKind="下游";related.UnionWith(Connected(graph,selectedNode,true));break;
            case "Refs":
                focusKind="引用";related.Add(current.Id);
                if(current.StatusId.Length>0)related.UnionWith(graph.Nodes.Where(n=>n.StatusId==current.StatusId).Select(n=>n.Id));
                else
                {
                    var sources=graph.Nodes.Where(n=>n.TypeId.StartsWith("node.Capture",StringComparison.Ordinal)
                        ||n.TypeId.StartsWith("node.Pick",StringComparison.Ordinal)).Select(n=>n.Id).ToHashSet();
                    var ids=sources.Contains(current.Id)?new[]{current.Id}:graph.Edges.Where(e=>e.To==current.Id&&e.Output=="result"&&sources.Contains(e.From)).Select(e=>e.From).ToArray();
                    if(ids.Length==0)ids=new[]{current.Id};
                    related.UnionWith(ids);
                    related.UnionWith(graph.Edges.Where(e=>ids.Contains(e.To)&&e.Output=="result").Select(e=>e.From));
                    related.UnionWith(graph.Edges.Where(e=>ids.Contains(e.From)&&e.Output is not ("next" or "then" or "else" or "body")).Select(e=>e.To));
                }
                break;
        }
        Inspect(GraphPane.Nodes);
        if(related.Count>0&&diagram!=null)FitDiagram(diagram.Nodes.Where(n=>diagramMembers[n.Id].Any(related.Contains)).ToArray());
        return Message(related.Count==0?"没有找到相关节点。":focusKind+" · "+related.Count+" 个节点");
    }
    private void DrawNavigation(List<ViewComponent> rows,WorkBlueprint graph,WorkBlueprintNode? current,IReadOnlyDictionary<string,WorkNodeDefinition> types)
    {
        rows.Add(GuiControls.Section("OutlineTitle","查找与定位"));
        rows.Add(GuiControls.Search("N/Search",findNode,"名称、注释、变量、状态或数值"));
        rows.Add(Band("SearchActions","Actions",new[]{-1,-1},Command("N/Previous","返回视野",viewsBack.Count>0),Command("N/Clear","显示全部")));
        if(current!=null)
        {
            rows.Add(Band("SearchFlow","Actions",new[]{-1,-1,-1},Command("N/Up","上游"),Command("N/Down","下游"),Command("N/Refs","引用")));
            rows.Add(Band("FindScope","Actions",new[]{-1,-1},Command("N/Chain","聚焦执行链"),Command("N/Group","当前分组",current.Group.Length>0)));
        }
        var groups=graph.Groups.ToDictionary(g=>g.Id,g=>g.Name);
        string TextOf(WorkBlueprintNode n)=>string.Join("　",new[]{NodeName(n,types),n.Label,n.VariableName,groups.GetValueOrDefault(n.Group,""),
            n.StatusId.Length==0?"":ResolveStatus(n.StatusId)?.Name??"状态已失效",string.Join(" ",n.Numbers.Values.Select(FormatOperand))}.Where(t=>t.Length>0));
        var results=graph.Nodes.Where(n=>related.Count==0||related.Contains(n.Id)).Select(n=>(n,caption:TextOf(n)))
            .Where(x=>x.caption.IndexOf(findNode.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray();
        rows.Add(Hint("Found",(related.Count>0?focusKind:"全部入口")+" · "+results.Length+" 个节点"));
        nodePage=ClampPage(nodePage,results.Length);
        foreach(var hit in results.Skip(nodePage*PageSize).Take(PageSize))
            rows.Add(DiagramControls.Item("B/Node/"+hit.n.Id,hit.caption,"",selected:current==hit.n));
        if(results.Length>PageSize)rows.Add(Pager("Nodes",nodePage,results.Length));
        rows.Add(GuiControls.Section("ArrangeScope","整理范围"));
        rows.Add(Band("ArrangeActions","Actions",new[]{-1,-1,-1},Command("N/ArrangeSelection","选中",diagramSelection.Count>1),Command("N/ArrangeEntry","入口",current!=null),
            Command("N/ArrangeGroup","分组",current?.Group.Length>0)));
        rows.Add(Command("N/Limits","查看蓝图容量"));
    }

    private void DrawLimits(List<ViewComponent> rows,WorkBlueprint graph)
    {
        rows.Add(GuiControls.Section("Capacity","草稿容量"));
        void Meter(string key,string title,int n,int max)=>rows.Add(GuiControls.Progress("Limit/"+key,title+"    "+n+" / "+max,(double)n/max));
        Meter("Nodes","节点",graph.Nodes.Count,1024);Meter("Wires","连线",graph.Edges.Count,4096);Meter("Groups","分组",graph.Groups.Count,128);
        if(inspection is {} data)
        {
            rows.Add(GuiControls.Section("RuntimeLimits","可执行内容"));
            Meter("Count","积木与表达式",data.ExecutableCount,256);Meter("Depth","嵌套深度",data.Depth,12);
            Meter("Repeat","最大固定重复次数",data.LargestRepeat,64);
            rows.Add(Stack("LimitNote","Notice",new[]{-1},Hint("LimitSteps","每个入口最多执行 4096 步。\n折叠分组只改变显示。")));
            if(data.Errors.Count>0)rows.Add(Stack("LimitWarning","Notice",new[]{-1},Label("Warn/Complexity","当前有错误，显示已检查到的数量。")));
        }
        rows.Add(GraphAction("ValidateGraph","重新检查"));
        rows.Add(Command("I/Browse/0","返回查找"));
    }
    private enum FindingLevel { Error=1, Warning, Hint }
    private IEnumerable<(WorkDiagnostic Issue,FindingLevel Level)> Findings()
    {
        foreach(var error in graphIssues)yield return (error,FindingLevel.Error);
        if(inspection==null)yield break;
        foreach(var warn in inspection.Warnings)yield return (warn,FindingLevel.Warning);
        foreach(var hint in inspection.Hints)yield return (hint,FindingLevel.Hint);
    }
    private static WorkBlueprintNode? IssueNode(WorkBlueprint graph,WorkDiagnostic issue)
    {
        if(!issue.Path.StartsWith("blueprint.",StringComparison.Ordinal))return null;
        var key=issue.Path.Substring(10);
        if(issue.Kind==WorkDiagnosticKind.StatusSourceChanged)return graph.Nodes.FirstOrDefault(n=>n.StatusId==key);
        if(issue.Kind==WorkDiagnosticKind.UnusedNode)return graph.Nodes.FirstOrDefault(n=>n.Id==key);
        return graph.Nodes.FirstOrDefault(n=>n.Id==key||key.StartsWith(n.Id+".",StringComparison.Ordinal))
            ??graph.Nodes.FirstOrDefault(n=>n.StatusId.Length>0&&n.StatusId==key);
    }
    private void DrawIssues(List<ViewComponent> rows,WorkBlueprint graph,IReadOnlyDictionary<string,WorkNodeDefinition> types)
    {
        rows.Add(GuiControls.Section("CheckTitle","作品检查"));
        var all=Findings().ToArray();string[] names={"全部","错误","提醒","提示"};
        rows.Add(Band("FindingsFilter","Actions",new[]{-1,-1,-1,-1},names.Select((s,i)=>GraphAction("I/Filter/"+i,s+(i==0?"":all.Count(p=>(int)p.Level==i).ToString()),true,i==issueFilter)).ToArray()));
        if(graphIssues.Count==0)rows.Add(Label("Valid","当前作品检查通过。"));
        else rows.Add(Stack("SavingGuide","Notice",new[]{-1},Label("Warn/CanSave","可以保存草稿。修复错误后才能制作或发布。")));
        for(int i=0;i<all.Length;i++)
        {
            var (issue,kind)=all[i];if(issueFilter>0&&(int)kind!=issueFilter)continue;
            var node=IssueNode(graph,issue);
            string title=node==null?"整个作品":NodeName(node,types);
            var prefix=kind==FindingLevel.Error?"Error/":kind==FindingLevel.Warning?"Warn/":"Hint/";
            string detail=IssueCaption(issue);
            rows.Add(Stack("Finding/"+i,"Finding",new[]{28,-1},Label(prefix+"Level/"+i,names[(int)kind]+" · "+title),Label("Issue."+i,detail)));
            var actions=new List<ViewComponent>();
            if(node!=null)actions.Add(GraphAction("B/Locate/"+i,"定位节点"));
            if(issue.TargetConflictAt==WorkTrigger.Use)actions.Add(Command("I/Target/"+i,"恢复目标"));
            else if(node!=null&&issue.Kind==WorkDiagnosticKind.UnusedNode)actions.Add(Command("I/Remove/"+i,"移除节点"));
            else if(node!=null&&types.TryGetValue(node.TypeId,out var def)&&def.RequiresStatus)actions.Add(Command("I/Replace/"+i,"重选状态"));
            else if(node==null)actions.Add(Command("I/Browse/"+i,"定位入口"));
            if(actions.Count>0)rows.Add(Band("Remedy/"+i,"Actions",Enumerable.Repeat(-1,actions.Count).ToArray(),actions.ToArray()));
            if(node!=null&&ReferenceEquals(pendingRepair,issue))
            {
                bool remove=issue.Kind==WorkDiagnosticKind.UnusedNode;
                rows.Add(Label("Warn/Confirm/"+i,remove?"将移除此节点和相关连线。可撤销。":"将恢复选中目标属性，保留现有连线。可撤销。"));
                rows.Add(Band("ApplyRepair/"+i,"Actions",new[]{-1,-1},Command("I/Cancel/"+i,"取消"),GuiControls.Primary("I/Confirm/"+i,"确认修复")));
            }
        }
        rows.Add(Command("N/Limits","查看蓝图容量"));
    }
    private Result<Unit> IssueAction(string key,WorkBlueprint graph)
    {
        var bits=key.Split('/');if(bits.Length!=3||!int.TryParse(bits[2],out int i)||i<0)return Message("请重新检查作品。");
        if(bits[1]=="Browse"){Inspect(GraphPane.Nodes);return Refresh();}
        if(bits[1]=="Filter"&&i<=3){issueFilter=i;pendingRepair=null;return Refresh();}
        var all=Findings().ToArray();
        if(i>=all.Length||IssueNode(graph,all[i].Issue) is not {} node)return Message("请重新检查作品。");
        if(bits[1]=="Replace"){SelectInDiagram(node.Id);return OpenStates();}
        if(bits[1]=="Confirm"&&ReferenceEquals(pendingRepair,all[i].Issue))
        {
            pendingRepair=null;
            if(all[i].Issue.TargetConflictAt==WorkTrigger.Use){graph.Targeted=true;Inspect(GraphPane.Parameters);return Edited();}
            if(all[i].Issue.Kind==WorkDiagnosticKind.UnusedNode)
                return EditSelection("Delete",new[]{node.Id});
        }
        pendingRepair=bits[1] switch{
            "Remove" when all[i].Issue.Kind==WorkDiagnosticKind.UnusedNode=>all[i].Issue,
            "Target" when all[i].Issue.TargetConflictAt==WorkTrigger.Use=>all[i].Issue,
            _=>null};
        return Refresh();
    }
}
