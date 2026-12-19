using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private IReadOnlyList<WorkNodeDefinition> trialPalette=Array.Empty<WorkNodeDefinition>();
    private IReadOnlyDictionary<string,WorkNodeDefinition> trialTypes=new Dictionary<string,WorkNodeDefinition>();
    private readonly List<string> trialCandidates=new();
    private readonly Dictionary<string,string> stepBadges=new(StringComparer.Ordinal);
    private readonly HashSet<string> pathNodes=new(StringComparer.Ordinal);
    private readonly HashSet<WorkEdge> pathLinks=new();
    private string trialFocus="";
    private bool Paused=>Trial!=null&&!AtEnd;
    private TrialChoice? PendingChoice=>AtEnd?Trial?.Pending:null;
    private string TrialState=>Trial==null?"准备试算":Paused?"已暂停":Trial.Outcome switch
    {TrialOutcome.Complete=>"完成",TrialOutcome.Blocked=>"无法执行",TrialOutcome.Partial=>"部分完成",_=>"等待输入"};
    private string TrialTone=>TrialState switch{"完成"=>"New/","无法执行"=>"Error/","部分完成"=>"Warn/",_=>"Center/"};
    private static string DeltaText(TrialStep s)=>string.Join("  ",s.Changes.Where(c=>!c.IsText&&
        c.Field is "Shield" or "Power" or "Health" or "MaxHealth" or "DrawCount" or "DiscardCount").Select(ChangeText));

    private string TrialValue(string id,double value)
    {
        var node=CurrentPlay?.Card.Content.Blueprint?.Nodes.FirstOrDefault(n=>n.Id==id);
        if(node!=null&&trialTypes.TryGetValue(node.TypeId,out var type))
        {
            if(type.Ports.Any(p=>p.Output&&p.Kind==WorkPortKind.Boolean))return value==0?"不成立":"成立";
            if(node.TypeId is "value.Read.HealthPercent" or "value.AsRatio")return (value*100).ToString("0.##")+"%";
        }
        return value.ToString("0.###");
    }
    private void MarkTrial(WorkBlueprint graph)
    {
        trialFocus="";stepBadges.Clear();pathNodes.Clear();pathLinks.Clear();
        if(!InTrial||Trial==null)
        {
            if(related.Count>0)
            {
                pathNodes.UnionWith(related);
                foreach(var e in graph.Edges)if(related.Contains(e.From)&&related.Contains(e.To))pathLinks.Add(e);
                foreach(string id in related)stepBadges[id]=focusKind;
            }
            return;
        }
        trialFocus=ActiveNode;
        int i=Offset;
        var hits=new Dictionary<string,int>();
        var outputs=new HashSet<(string,string)>();
        foreach(var s in Trial.Steps.Take(visibleSteps))
        {
            i++;
            pathNodes.Add(s.Node);hits[s.Node]=hits.GetValueOrDefault(s.Node)+1;
            outputs.Add((s.Node,s.Output));outputs.Add((s.Node,"next"));
            foreach(var value in s.Values)
            {
                pathNodes.Add(value.Key);
                if(!hits.ContainsKey(value.Key))stepBadges[value.Key]=TrialValue(value.Key,value.Value);
            }
            var detail=DeltaText(s);
            if(detail.Length==0)detail=s.Detail;
            if(s==ActiveStep||s.Node!=ActiveStep?.Node)
                stepBadges[s.Node]=i+"  ·  "+(s.Iteration>0?"第 "+s.Iteration+" 次  ":"")+(detail.Length>22?s.Detail:detail);
        }
        if(ActiveStep is {} active)
            foreach(var value in active.Values)if(!hits.ContainsKey(value.Key))stepBadges[value.Key]=TrialValue(value.Key,value.Value);
        if(trialFocus.Length>0)pathNodes.Add(trialFocus);
        if(AtEnd&&Trial.Node.Length>0)stepBadges[Trial.Node]=TrialState;
        var nodes=graph.Nodes.ToDictionary(n=>n.Id);
        var incoming=graph.Edges.ToLookup(e=>e.To);
        var queue=new Queue<string>(pathNodes);
        while(queue.Count>0)
        {
            string id=queue.Dequeue();
            foreach(var e in incoming[id])
            {
                if(!nodes.TryGetValue(e.From,out var n)||!trialTypes.TryGetValue(n.TypeId,out var spec))continue;
                bool exec=spec.Ports.Any(p=>p.Id==e.Output&&p.Output&&p.Kind==WorkPortKind.Execution);
                if(exec&&!outputs.Contains((e.From,e.Output)))continue;
                if(!exec&&!pathNodes.Contains(e.From)&&!n.TypeId.StartsWith("object.",StringComparison.Ordinal))continue;
                pathLinks.Add(e);if(pathNodes.Add(e.From))queue.Enqueue(e.From);
            }
        }
        foreach(var group in graph.Groups.Where(g=>g.Collapsed))
        {
            var ids=graph.Nodes.Where(n=>n.Group==group.Id).Select(n=>n.Id).ToArray();
            int sum=ids.Sum(id=>hits.GetValueOrDefault(id));
            stepBadges["group:"+group.Id]=sum+" 次执行"+(ids.Contains(Trial.Node)&&AtEnd?" · "+TrialState:"");
        }
        foreach(string id in breakpoints)stepBadges[id]="●  "+stepBadges.GetValueOrDefault(id,"临时断点");
    }

    private static ViewComponent TrialButtons(string key,params ViewComponent[] cells)=>Line("TR/"+key,cells);
    private ViewComponent TrialWorkspace(ViewComponent canvas,WorkBlueprint graph)
    {
        var head=GuiControls.Toolbar("GraphTools",Head("TrialEntry",plays.Count>1?"第 "+plays.Count+" 张 · "+CurrentPlay!.Card.Content.Name:
            "本牌"+TriggerName(previewTrigger)),GraphAction("B/Back","返回编辑"),GraphAction("T/Break",breakpoints.Contains(selectedNode)?"移除断点":"临时断点",selectedNode.Length>0||ActiveStep!=null),
            GraphAction("D/Fit","全图"),GraphAction("B/Extra/ZoomOut","−"),Label("GraphZoom",diagramScale.ToString("0%")),GraphAction("B/Extra/ZoomIn","＋"));
        var record=TracePanel();
        int height=showTrace?(compact?238:267)+traceSize*45:52;
        var center=Stack("TrialMain","Line",new[]{42,-1,height},head,canvas,record);
        var sidebar=PendingChoice is {} prompt?ChoicePane(prompt):TrialInspector(graph);
        return Band("TrialStudio","Line",new[]{-1,compact?362:416},center,sidebar);
    }

    private BattleSnapshot DisplayedTrial=>AtEnd?Trial!.Position.Snapshot:Trial!.Steps.Take(visibleSteps).LastOrDefault()?.After??CurrentPlay!.Start.Snapshot;
    private ViewComponent TrialInspector(WorkBlueprint graph)
    {
        var list=new List<ViewComponent>();var sizes=new List<int>();
        void Add(int h,ViewComponent c){sizes.Add(h);list.Add(c);}
        Add(36,Head("Trial","效果试算"));
        Add(43,TrialButtons("Input",Tab("T/Practice","练习场景",!useSnapshot),Tab("LoadTargets",useSnapshot?"重新读取":"战斗快照",useSnapshot)));
        if(useSnapshot)
        {
            Add(46,Label(snapshotChanged?"Warn/Stale":"Hint/Frozen",snapshotChanged?"战局已变化 · 保留原快照":"已冻结本人的可见战斗数据"));
            Add(42,TrialButtons("Live",Command("T/Check","检查变化"),Command("T/Copy","另存练习场景")));
        }
        else Add(44,TrialButtons("Scene",Label("PracticeName",practice.Name),Command("T/Scene","调整初始状态")));
        var triggers=Enum.GetValues(typeof(WorkTrigger)).Cast<WorkTrigger>().Where(t=>graph.Nodes.Any(n=>n.TypeId=="entry."+t)).ToArray();
        if(triggers.Length>0&&plays.Count<=1)Add(41,TrialButtons("Triggers",triggers.Select(t=>Tab("Timing/"+t,TriggerName(t),previewTrigger==t)).ToArray()));
        if(graph.Targeted&&previewTrigger==WorkTrigger.Use)
        {
            var name=useSnapshot?NameOf(frozen!.Snapshot,activeTarget):practice.Actors.ElementAtOrDefault(practice.Target)?.Name;
            Add(42,TrialButtons("Target",Command("T/Targets","目标 · "+(string.IsNullOrWhiteSpace(name)?"未选":name)),
                !useSnapshot&&practice.Name=="基础练习"?GraphAction("SampleEnemy","练习敌人",practice.Actors.Count>1,practice.Target==1):Command("T/ClearTarget","取消选择")));
        }
        else if(!useSnapshot&&practice.Name=="基础练习")
            Add(42,TrialButtons("Defaults",Command("SampleEnemy","练习敌人"),Command("SampleFriend","指定练习伙伴")));
        Add(40,TrialButtons("Mode",Tab("T/Manual","手动指定",randomMode==0),Tab("T/Random","自动随机",randomMode==1),Tab("T/Repeat","复用上次",randomMode==2)));
        if(Trial==null)
        {
            Add(36,Head("Initial","初始状态"));
            var user=useSnapshot?frozen!.Snapshot.Units.First(u=>u.InstanceId==frozen.Snapshot.ActorUnitId):null;
            var a=practice.Actors[0];
            Add(46,Label("InitialHealth","使用者生命    "+(user?.Health??a.Health)+" / "+(user?.MaxHealth??a.MaxHealth)));
            Add(44,Label("InitialShield","护盾    "+(user?.Shield??a.Shield)+"      能量    "+(useSnapshot?frozen!.Snapshot.Power:practice.Power)));
            Add(62,Hint("Local","仅在本地试算，不会消耗真实战斗中的卡牌或能量。"));
            Add(-1,Label("TrialBlank",""));
        }
        else
        {
            Add(38,TrialButtons("Result",Head("TrialResult",Paused?"当前结果":"结算结果"),Label(TrialTone+"TrialState",TrialState)));
            var state=DisplayedTrial;
            var before=CurrentPlay!.Start.Snapshot;
            var rows=new List<ViewComponent>();
            void Delta(string key,string title,int a,int b)
            {
                if(a==b)return;
                rows.Add(Band("TrialDelta/"+key,"Trace",new[]{-1,128},Label("TrialLabel/"+key,title),Label((a>b?"Loss/":"New/")+"TrialChange/"+key,a+" → "+b)));
            }
            Delta("Power","使用者能量",before.Power,state.Power);
            foreach(var u in state.Units)
            {
                var prior=before.Units.FirstOrDefault(t=>t.InstanceId==u.InstanceId);if(prior==null)continue;
                string who=u.InstanceId==state.ActorUnitId?"使用者":u.Name;
                Delta(u.InstanceId+"S",who+"护盾",prior.Shield,u.Shield);
                Delta(u.InstanceId+"H",who+"生命",prior.Health,u.Health);
                Delta(u.InstanceId+"M",who+"生命上限",prior.MaxHealth,u.MaxHealth);
            }
            Delta("Draw","抽牌堆",before.DrawCount,state.DrawCount);Delta("Hand","手牌",before.Hand.Count,state.Hand.Count);
            Delta("Discard","弃牌堆",before.DiscardCount,state.DiscardCount);
            if(AtEnd&&Trial.Reason.Length>0)rows.Insert(0,Stack("StopReason","Notice",new[]{-1},Label("Warn/TrialReason",Trial.Reason)));
            if(rows.Count==0)rows.Add(Hint("NoChange","没有已确认的数值变化。"));
            Add(-1,GuiControls.List("TrialChanges",rows));
            if(plays.Count>1)Add(42,Command("T/PreviousCard","回到上一张"));
        }
        Add(44,TrialButtons("RunMode",Tab("T/Direct","直接看结果",!stepMode),Tab("T/StepMode","逐步执行",stepMode)));
        var run=useSnapshot?"PreviewBattle":"PreviewExample";
        Add(47,Trial==null?GuiControls.Primary(run,"开始试算"):TrialButtons("Run",Command(run,"重新试算"),
            Paused?GuiControls.Primary("T/Run","运行至结束"):Trial.Outcome!=TrialOutcome.Complete?
            Command("T/Problem","定位问题",Trial.Node.Length>0):GuiControls.Primary("T/Continue","继续试算",!useSnapshot&&plays.Count<16)));
        return Stack("TrialInspector","Trial",sizes.ToArray(),list.ToArray());
    }
    private ViewComponent TracePanel()
    {
        var options=new List<ViewComponent>{Head("Trace","执行轨迹"),Label(TrialTone+"TraceState",TrialState)};
        if(showTrace)
        {
            options.Add(Command("T/Prev","上一步",traceIndex>0));options.Add(Command("T/Next","下一步",Trial!=null&&traceIndex+1<Trial.Steps.Count+(HasStop?1:0)));
            if(!compact)options.Add(Command("T/RunTo","运行至结束",Paused));
            options.Add(Command("T/Resize",traceSize==0?"展开":"还原"));
        }
        options.Add(Command("T/Trace",showTrace?"收起":"展开轨迹",Trial!=null));
        var strip=Band("TrialBar","Line",options.Select((c,i)=>i==0?-1:i==1?124:c.Text.Length>4?143:113).ToArray(),options.ToArray());
        if(!showTrace)return strip;
        var rows=new List<ViewComponent>();
        var pending=HasStop;
        int count=visibleSteps+(pending?1:0);
        int first=Math.Clamp(traceIndex-2,0,Math.Max(0,count-(traceSize==0?4:5)));
        int stop=Math.Min(first+(traceSize==0?4:5),count);
        for(int i=first;i<stop;i++)
        {
            var step=Trial?.Steps.ElementAtOrDefault(i);
            string node=step?.Node??Trial!.Node;
            string sub=step==null?TrialState:DeltaText(step);
            string label=(step==null?"·":(i+1+Offset).ToString())+"    "+(step?.Iteration>0?"第 "+step.Iteration+" 次 · ":"")+TrialTitle(node);
            rows.Add(Band("TraceRow/"+i,i==traceIndex?"TraceOn":"Trace",new[]{-5,-6},
                GraphAction("T/Row/"+i,label,true,i==traceIndex),Label("TraceDetail/"+i,
                sub.Length==0?step?.Detail??"":sub)));
        }
        if(rows.Count==0)rows.Add(Label("EmptyTrace","等待第一次执行。"));
        int remaining=(traceSize==0?4:5)-rows.Count;
        if(remaining>0)rows.Add(Label("TraceSpace",""));
        var spans=Enumerable.Repeat(-1,rows.Count).ToArray();if(remaining>0)spans[spans.Length-1]=-remaining;
        var now=ActiveStep;string info=now==null?"请选择要查看的步骤。":now.Detail;
        if(now!=null)
        {
            var values=now.Values.Where(p=>p.Key!=now.Node).Select(p=>TrialTitle(p.Key)+" "+TrialValue(p.Key,p.Value));
            info=string.Join("　",new[]{NameOf(now.After,now.Target),now.Detail,DeltaText(now)}.Concat(values).Where(t=>t.Length>0));
        }
        bool gap=pending&&traceIndex==visibleSteps;
        var details=Stack("TrialStep","Line",new[]{32,-1,39},Head("TraceTitle",gap?"停止位置":now==null?"本步详情":"第 "+(Offset+traceIndex+1)+" 步 · "+TrialTitle(now.Node)),
            Label("TraceBody",gap?Trial!.Reason:info),TrialButtons("Position",Command("T/Locate","定位节点",ActiveNode.Length>0),Command("T/Pin",breakpoints.Contains(ActiveNode)?"移除断点":"临时断点",ActiveNode.Length>0)));
        return Stack("TrialRecord","Trial",new[]{39,-1},strip,Band("TraceContent","Line",new[]{-6,-4},Stack("TraceRows","Tight",spans,rows.ToArray()),details));
    }
}
