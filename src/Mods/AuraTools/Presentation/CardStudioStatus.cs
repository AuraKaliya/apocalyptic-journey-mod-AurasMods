using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private ContentSnapshot? statusChosen;
    private readonly Dictionary<string,WorkshopStatus> statusMeta=new(StringComparer.Ordinal);
    private int originFilter;
    private bool statusConfirm;
    private string sourceAtPreview="",previousStatus="";
    // Each picker freezes the active declarations. Resolve the implementation only
    // for visible rows, once each, and compare again at the actual selection.
    private readonly Dictionary<string,string> visibleSources=new(StringComparer.Ordinal);
    private bool LoadStatusCatalog()
    {
        var result=Trials.StatusCatalog(graphLocale);
        if(!result.IsSuccess)return false;
        statusMeta.Clear();
        visibleSources.Clear();
        foreach(var row in result.Value)statusMeta[row.Item.NativeId!]=row;
        statusCandidates=statusMeta.Values.Select(s=>s.Item).OrderBy(s=>s.Name,StringComparer.CurrentCulture)
            .ThenBy(s=>s.NativeId,StringComparer.Ordinal).ToArray();
        statusQuery="";statePage=originFilter=0;statusConfirm=false;statusChosen=null;
        return true;
    }
    private Result<Unit> OpenStates()
    {
        if(!LoadStatusCatalog())return Message("状态目录暂不可用，原引用已保留。");
        Inspect(GraphPane.States);
        return Refresh();
    }
    private int PrepareStatusPage()
    {
        var matches=statusCandidates.Where(MatchStatus).ToArray();
        displayedStatuses.Clear();statePage=ClampPage(statePage,matches.Length);
        int start=statePage*PageSize;
        for(int i=start;i<Math.Min(start+PageSize,matches.Length);i++)
        {
            var row=matches[i];string id=row.NativeId!;
            if(!visibleSources.ContainsKey(id)&&workshop is IWorkshopExchangeApi api)
            {
                var source=api.CurrentStatusSource(id);
                visibleSources[id]=source.IsSuccess?source.Value:"";
            }
            displayedStatuses.Add(i.ToString(),row);
        }
        return matches.Length;
    }
    private bool StatusStillCurrent(ContentSnapshot shown)
    {
        string id=shown.NativeId!;
        if(!visibleSources.TryGetValue(id,out var stamp)||stamp.Length==0||workshop is not IWorkshopExchangeApi api)return false;
        var current=ResolveStatus(id);
        return current!=null&&current.Id.Equals(shown.Id)&&current.Revision.Equals(shown.Revision)&&
            api.CurrentStatusSource(id) is {IsSuccess:true} source&&source.Value==stamp;
    }
    private ViewComponent StatusPager(string prefix,int count)=>Line("StatePages",
        Command(prefix+"StatesPrev","上一页",statePage>0),
        Label("Center/Page",(statePage+1)+" / "+Math.Max(1,(count+PageSize-1)/PageSize)),
        Command(prefix+"StatesNext","下一页",(statePage+1)*PageSize<count));
    private int Origin(ContentSnapshot item)=>statusMeta.TryGetValue(item.NativeId!,out var row)?
        row.Origin==ArtworkOrigin.Mod?3:row.Origin==ArtworkOrigin.Dlc?2:1:0;
    private string SourceLabel(ContentSnapshot item)=>Origin(item) switch{1=>"游戏本体",2=>"DLC",_=>StatusOwner(item)+(item.PackageVersion==null?"":"   "+item.PackageVersion)};
    private bool MatchStatus(ContentSnapshot item)
    {
        if(originFilter>0&&Origin(item)!=originFilter)return false;
        var query=statusQuery.Trim();if(query.Length==0)return true;
        bool Contains(string s)=>s.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        return Contains(item.Name)||Contains(item.Description)||Contains(SourceLabel(item))||
            item.Effective.Any(p=>(p.Key.StartsWith("Name",StringComparison.Ordinal)||p.Key.StartsWith("Alias",StringComparison.Ordinal))&&Contains(p.Value));
    }
    private ViewComponent StatusIcon(ContentSnapshot item,string key)=>
        statusMeta.TryGetValue(item.NativeId!,out var v)&&v.Icon.Length>0?
            new ViewComponent(key,ComponentKind.Image,"状态",resource:v.Icon,accessibleName:item.Name):
            Label("Center/"+key,System.Globalization.StringInfo.GetNextTextElement(item.Name));
    private ViewComponent StatusPicker(WorkBlueprintNode selected)
    {
        var saved=draft!.Content.OriginalReferences.FirstOrDefault(r=>r.Kind=="PublishedStatus"&&r.Id==selected.StatusId);
        var live=selected.StatusId.Length>0?ResolveStatus(selected.StatusId):null;
        string original=!string.IsNullOrWhiteSpace(saved?.Name)?saved!.Name:live?.Name??(selected.StatusId.Length==0?"尚未选择":"原状态已不可用");
        string origin=!string.IsNullOrWhiteSpace(saved?.OwnerName)?saved!.OwnerName:live==null?"原引用仍会保留":SourceLabel(live);
        if(saved!=null&&workshop is IWorkshopExchangeApi exchange)
        {
            var active=exchange.CurrentStatusSource(saved.Id);
            if(!active.IsSuccess||active.Value!=saved.ObservedVersion)
            {
                if(string.IsNullOrWhiteSpace(saved.Name))original="原版状态（未附旧名称）";
                if(string.IsNullOrWhiteSpace(saved.OwnerName))origin="文件未提供旧来源名称";
            }
        }
        if(statusConfirm&&statusChosen is {} candidate)
        {
            bool same=selected.StatusId==candidate.NativeId;
            int uses=draft.Content.Blueprint!.Nodes.Count(n=>n.StatusId==candidate.NativeId)+(same?0:1);
            return Band("RepairScope","Line",new[]{-6,-4},Stack("BeforeAfter","Sheet",new[]{48,86,72,42,-1,52},
                Head("CompareStates","替换前对照"),Line("StateTitles",Label("Old/Former",original),Label("Center/Arrow","→"),Label("New/Proposed",candidate.Name)),
                Line("Providers",Label("Hint/Former",origin),Label("Hint/Now","新来源    "+SourceLabel(candidate))),
                Head("StatusEffect","所选状态的效果"),GuiControls.List("EffectText",new[]{Label("FullEffect",StatusText(candidate))}),
                Hint("StateScope","保持目标、层数和执行顺序。确认后可在蓝图编辑器中撤销。")),
                Stack("RepairBounds","Sheet",new[]{45,65,74,110,-1,55,49},Head("Scope","影响范围"),
                    Label("AffectedWork",WorkName(draft.Content)),Label("AffectedNode",NodeName(selected,trialTypes)),
                    Label("Warn/RepairCount",same?"采用当前版本。作品内使用这一状态的 "+uses+" 个节点将共同使用新来源。":"只修改选中的节点。其他节点的状态引用保留。"),
                    Hint("Preserve","本次仅修改当前编辑。已保存的作品、已制作的实牌与已发布版本保持原样。"),
                    Command("S/Reselect","重新选择"),Line("Decide",Command("B/Back","取消替换"),GuiControls.Primary("S/Apply","确认替换"))));
        }
        int count=PrepareStatusPage();
        var left=Stack("SourceFilter","Sheet",new[]{46,48,48,48,48,80,-1,44,44},Head("Origins","状态来源"),
            Tab("S/Any","全部来源",originFilter==0),Tab("S/Game","游戏本体",originFilter==1),Tab("S/Dlc","DLC",originFilter==2),
            Tab("S/Mod","MOD",originFilter==3),Hint("CandidateCount","找到 "+count+" 个状态"),
            Hint("CompareNames","同名状态的来源和效果可能不同。请核对后选择。"),
            Command("S/References","查找原引用",selected.StatusId.Length>0),Command("B/Back","返回蓝图"));
        var rows=new List<ViewComponent>();
        foreach(var (id,c) in displayedStatuses)
        {
            rows.Add(Band("StatusOption/"+id,"QueueRow",new[]{56,-3,-4},StatusIcon(c,"StatusIcon/"+id),
                GraphAction("B/State/"+id,c.Name,true,c==statusChosen),Hint("Owner/"+id,SourceLabel(c))));
        }
        if(rows.Count==0)rows.Add(Hint("NoMatching","暂无匹配的状态，原引用保持不变。"));
        var results=Stack("StatusResults","Sheet",new[]{47,-1,46},GuiControls.Search("B/StateSearch",statusQuery,"搜索名称、别名、说明或来源"),
            GuiControls.List("StatusList/"+statePage,rows),StatusPager("B/",count));
        var detail=Stack("StatusSummary","Sheet",new[]{44,53,62,46,102,51,-1,58,48},Head("Original","原状态"),
            Label("Old/Original",original),Hint("StatusSource",origin),Head("Candidate","当前候选"),
            statusChosen!=null?Line("SelectedStatus",StatusIcon(statusChosen,"CurrentStatusIcon"),Label("Center/Candidate",statusChosen.Name)):Hint("NoChoice","请选择一个状态。"),
            Label("New/Origin",statusChosen==null?"":SourceLabel(statusChosen)),
            GuiControls.List("Description",new[]{Label("SelectedDescription",statusChosen==null?"":StatusText(statusChosen))}),
            Hint("StatusZero","目标当前持有 0 层与状态来源缺失是两种情况。"),GuiControls.Primary("S/Compare","查看替换对照",statusChosen!=null));
        return Band("StatusPicker","Line",new[]{-20,-46,-34},left,results,detail);
    }
    private static string StatusText(ContentSnapshot c)=>string.IsNullOrWhiteSpace(c.Description)?"原来源未提供效果说明。":c.Description;
    private Result<Unit> PreviewStatus(string key)
    {
        if(!displayedStatuses.TryGetValue(key,out var candidate))return Message("请重新选择状态。");
        statusChosen=candidate;return Refresh();
    }
    private Result<Unit> StatusAction(string op,WorkBlueprint graph)
    {
        if(op is "Any" or "Game" or "Dlc" or "Mod")
        {
            originFilter=op=="Game"?1:op=="Dlc"?2:op=="Mod"?3:0;statePage=0;statusChosen=null;return Refresh();
        }
        if(op=="Reselect"){statusConfirm=false;return Refresh();}
        if(op=="References")return Navigate("Refs","",graph);
        var node=graph.Nodes.FirstOrDefault(n=>n.Id==selectedNode);
        if(node==null||statusChosen is not {} choice)return Message("请选择有效的状态。");
        if(!StatusStillCurrent(choice))return Message("状态来源发生变化，请重新打开目录。");
        if(op=="Compare"){statusConfirm=true;previousStatus=node.StatusId;sourceAtPreview=visibleSources[choice.NativeId!];return Refresh();}
        if(op!="Apply"||!statusConfirm||previousStatus!=node.StatusId||sourceAtPreview!=visibleSources[choice.NativeId!])return Message("原引用或来源已变化，请重新核对。");
        var refs=draft!.Content.OriginalReferences;
        var saved=refs.FirstOrDefault(r=>r.Kind=="PublishedStatus"&&r.Id==choice.NativeId);
        if(saved!=null&&node.StatusId!=choice.NativeId&&saved.ObservedVersion!=sourceAtPreview&&graph.Nodes.Any(n=>n.StatusId==choice.NativeId))
            return Message("其他节点仍引用旧版本，请先在该状态的原节点核对并更新来源。");
        node.StatusId=choice.NativeId!;
        if(saved==null){saved=new OriginalWorkReference{Kind="PublishedStatus",Id=node.StatusId};refs.Add(saved);}
        saved.Name=choice.Name;saved.OwnerName=SourceLabel(choice);saved.ObservedVersion=sourceAtPreview;
        if(previousStatus.Length>0&&!graph.Nodes.Any(n=>n.StatusId==previousStatus))
            refs.RemoveAll(r=>r.Kind=="PublishedStatus"&&r.Id==previousStatus);
        Inspect(GraphPane.Parameters);
        var changed=Edited();if(!changed.IsSuccess)return changed;
        return Review();
    }
}
