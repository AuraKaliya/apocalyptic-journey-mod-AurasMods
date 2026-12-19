using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private string selectedNode="", previewTarget="", knownTargets="";
    private WorkTrigger previewTrigger=WorkTrigger.Use;
    private static string TriggerName(WorkTrigger trigger)=>trigger switch
    {WorkTrigger.Use=>"使用时",WorkTrigger.Draw=>"抽到时",_=>"丢弃时"};
    private IWorkshopTrialApi Trials=>(IWorkshopTrialApi)workshop;
    private PracticeScene practice=DefaultScene(0);
    private TrialPosition? frozen;
    private bool useSnapshot, snapshotChanged, showTrace, stepMode;
    private int randomMode,traceIndex,visibleSteps,traceSize;
    private readonly Dictionary<(string,WorkTrigger),IReadOnlyList<TrialChoice>> answersByCard=new();
    private readonly Dictionary<string,HashSet<string>> pinsByCard=new(StringComparer.Ordinal);
    private HashSet<string> breakpoints
    {
        get
        {
            string id=(CurrentPlay?.Card??draft)?.LocalId??"";
            if(!pinsByCard.TryGetValue(id,out var group))pinsByCard.Add(id,group=new(StringComparer.Ordinal));
            return group;
        }
    }
    private readonly List<string> trialSelection=new();
    private sealed class Play
    {
        internal TrialPosition Start=null!;
        internal TrialReport Report=null!;
        internal WorkDraft Card=null!;
        internal WorkTrigger Trigger;
        internal string? Target,Hand;
        internal (double X,double Y,double Scale,string Node,string[] Selection)? PreviousView;
    }
    private readonly List<Play> plays=new();
    private Play? CurrentPlay=>plays.LastOrDefault();
    private TrialReport? Trial=>CurrentPlay?.Report;
    private bool InTrial=>inspector==GraphPane.Practice&&!inspectorHidden;
    private string trialPage="";
    private string activeTarget="";
    private void PopPlay()
    {
        if(CurrentPlay is not {} leaving)return;
        plays.RemoveAt(plays.Count-1);
        if(leaving.PreviousView is {} view)
        {
            diagramX=view.X;diagramY=view.Y;diagramScale=view.Scale;selectedNode=view.Node;
            diagramSelection.Clear();diagramSelection.UnionWith(view.Selection);diagram=null;restoredDiagramPosition=true;
        }
        trialSelection.Clear();choicePage=0;visibleSteps=Trial?.Steps.Count??0;traceIndex=visibleSteps-1;
        if(CurrentPlay is {} prior)answersByCard[(prior.Card.LocalId,prior.Trigger)]=prior.Report.Choices;
    }
    private void EndChain()
    {
        while(plays.Count>1)PopPlay();
    }
    private void ResetTrial(bool release)
    {
        EndChain();
        plays.Clear();trialSelection.Clear();traceIndex=-1;visibleSteps=0;trialPage="";stagedScene=null;trialCandidates.Clear();
        if(!release)return;
        pinsByCard.Clear();answersByCard.Clear();practice=DefaultScene(0);frozen=null;
        previewTarget=knownTargets=activeTarget="";useSnapshot=snapshotChanged=stepMode=showTrace=false;randomMode=traceSize=0;
        personalScenes=Array.Empty<PracticeScene>();
    }
    private void StartPractice()
    {
        if(useSnapshot&&frozen!=null)CheckBattle();
        var graph=draft!.Content.Blueprint!;
        var active=graph.Nodes.Where(n=>n.TypeId.StartsWith("entry.",StringComparison.Ordinal)).ToArray();
        if(active.Length>0&&!active.Any(n=>n.TypeId=="entry."+previewTrigger))
            Enum.TryParse(active[0].TypeId.Substring(6),out previewTrigger);
        Inspect(GraphPane.Practice);status="";
    }
    private Result<Unit> ReadBattle()
    {
        var runtime=scopes.Find(ScopeKind.Runtime,null,OwnerRef.System);
        if(!runtime.IsSuccess||runtime.Value.Count!=1)return Message("当前无法读取游戏状态，原试算已保留。");
        var journey=scopes.Find(ScopeKind.Adventure,runtime.Value[0],OwnerRef.System);
        if(!journey.IsSuccess||journey.Value.Count!=1)return Message("当前没有唯一可读取的冒险，原试算已保留。");
        var scopesNow=scopes.Find(ScopeKind.Battle,journey.Value[0],OwnerRef.System);
        if(!scopesNow.IsSuccess||scopesNow.Value.Count!=1)return Message("当前没有唯一可读取的战斗。原试算已保留。");
        var snap=simulation.CaptureBattle(scopesNow.Value[0],scopes.LocalPlayer);
        if(!snap.IsSuccess)return Message("当前无法读取战斗。原试算已保留。");
        var freeze=Trials.Freeze(snap.Value);if(!freeze.IsSuccess)return Fault(freeze.Error);
        frozen=freeze.Value;activeTarget=snap.Value.Units.FirstOrDefault(u=>u.Side==VisibleSide.Enemy&&u.Active&&u.SelectableByCard==true)?.InstanceId??"";
        useSnapshot=true;snapshotChanged=false;answersByCard.Clear();ResetTrial(false);
        return Message("已固定本人的可见战斗数据，试算不会改变实际战斗。");
    }
    private void CheckBattle()
    {
        if(frozen==null||!useSnapshot)return;
        var current=simulation.CaptureBattle(frozen.Snapshot.Battle,scopes.LocalPlayer);
        snapshotChanged=!current.IsSuccess||!current.Value.Revision.Equals(frozen.Snapshot.Revision);
    }
    private Result<Unit> RunTrial(bool append=false,WorkDraft? next=null,string? hand=null)
    {
        if(!append)
        {
            CheckBattle();
            var scene=useSnapshot&&frozen!=null?Result<TrialPosition>.Success(frozen):Trials.CreatePractice(practice);
            if(!scene.IsSuccess)return Fault(scene.Error);
            ResetTrial(false);
            plays.Add(new Play{Start=scene.Value,Card=draft!,Trigger=previewTrigger});
        }
        else
        {
            if(next==null||!AtEnd||Trial?.Outcome!=TrialOutcome.Complete||!Trial.Position.Practice||plays.Count>=16)
                return Message("请先完成当前练习。一次可连续试算 16 张牌。");
            plays.Add(new Play{Start=Trial.Position,Card=next,Trigger=WorkTrigger.Use,Hand=hand,
                PreviousView=(diagramX,diagramY,diagramScale,selectedNode,diagramSelection.ToArray())});
            diagram=null;restoredDiagramPosition=false;SelectInDiagram("");
            trialPage="";
        }
        var play=CurrentPlay!;
        var units=play.Start.Snapshot.Units;
        if(play.Card.Content.Blueprint?.Targeted==true&&play.Trigger==WorkTrigger.Use)
        {
            play.Target=useSnapshot?activeTarget:units.ElementAtOrDefault(practice.Target)?.InstanceId;
            if(string.IsNullOrEmpty(play.Target))play.Target="none";
        }
        return ExecuteTrial(randomMode==2&&answersByCard.TryGetValue((play.Card.LocalId,play.Trigger),out var previous)?
            previous:Array.Empty<TrialChoice>(),0);
    }
    private Result<Unit> ExecuteTrial(IReadOnlyList<TrialChoice> answers,int previous)
    {
        var play=CurrentPlay!;
        var report=Trials.TryCard(play.Start,play.Card,play.Trigger,play.Target,answers,randomMode==1,play.Hand);
        if(!report.IsSuccess)
        {
            if(play.Report==null)PopPlay();
            return Fault(report.Error);
        }
        play.Report=report.Value;
        if(knownTargets.Length>0&&report.Value.Pending is {Kind:TrialChoiceKind.Random} ask&&ask.Candidates.Contains(knownTargets))
        {
            var selected=knownTargets;knownTargets="";
            return ExecuteTrial(report.Value.Choices.Concat(new[]{ask.Choose(selected)}).ToArray(),previous);
        }
        knownTargets="";trialSelection.Clear();
        if(report.Value.Outcome==TrialOutcome.Complete)answersByCard[(play.Card.LocalId,play.Trigger)]=report.Value.Choices;
        visibleSteps=previous;traceIndex=previous-1;
        if(stepMode)showTrace=true;
        Advance(!stepMode,false);
        if(AtEnd&&report.Value.Outcome!=TrialOutcome.Complete)showTrace=true;
        if(HasStop)traceIndex=visibleSteps;
        return TrialRefresh();
    }
    private bool AtEnd=>Trial!=null&&visibleSteps==Trial.Steps.Count;
    private int Offset=>plays.Take(Math.Max(0,plays.Count-1)).Sum(p=>p.Report.Steps.Count);
    private TrialStep? ActiveStep=>traceIndex>=0?Trial?.Steps.ElementAtOrDefault(traceIndex):null;
    private bool HasStop=>AtEnd&&Trial!.Node.Length>0;
    private string ActiveNode=>HasStop&&traceIndex==visibleSteps?Trial!.Node:ActiveStep?.Node??"";
    private bool BreakBefore(TrialStep step)=>breakpoints.Contains(step.Node)||step.Values.Keys.Any(breakpoints.Contains);
    private void Advance(bool run,bool resume)
    {
        if(Trial==null)return;
        int pos=traceIndex+1;
        if(run)
        {
            pos=visibleSteps;
            if(resume&&pos<Trial.Steps.Count)pos++;
            while(pos<Trial.Steps.Count&&!BreakBefore(Trial.Steps[pos]))pos++;
            if(pos<Trial.Steps.Count)showTrace=true;
            traceIndex=pos-1;visibleSteps=pos;
        }
        else if(pos<Trial.Steps.Count){traceIndex=pos;visibleSteps=Math.Max(visibleSteps,pos+1);}
        if(HasStop&&(run||pos==visibleSteps))traceIndex=visibleSteps;
    }
    private Result<Unit> TrialRefresh()
    {
        if(Trial==null)return Message("");
        if(!AtEnd)return Message(visibleSteps<Trial.Steps.Count&&BreakBefore(Trial.Steps[visibleSteps])?
            "临时断点 · 下一步执行 "+TrialTitle(Trial.Steps[visibleSteps].Node):"逐步执行 · 已完成 "+visibleSteps+" 步");
        if(Trial.Reason.Length>0)return Message(Trial.Reason);
        var values=Trial.Changes.Where(d=>!d.IsText&&d.Field is "Health" or "Shield" or "Power")
            .Select(d=>NameOf(Trial.Position.Snapshot,d.ObjectId)+" "+ChangeText(d));
        return Message(TriggerName(CurrentPlay!.Trigger)+"试算完成　"+string.Join("，",values.Take(5)));
    }
    private static string NameOf(BattleSnapshot snap,string id)=>snap.Units.FirstOrDefault(u=>u.InstanceId==id)?.Name??"";
    private static string ChangeText(SimulationDelta d)=>(d.Field switch{"Health"=>"生命","Shield"=>"护盾","MaxHealth"=>"生命上限",
        "Power"=>"能量","DrawCount"=>"抽牌堆","DiscardCount"=>"弃牌堆","Active"=>"在场",_=>"数值"})+" "+d.Before+" → "+d.After;
    private string TrialTitle(string id)
    {
        var node=(CurrentPlay?.Card??draft)?.Content.Blueprint?.Nodes.FirstOrDefault(n=>n.Id==id);
        return node==null?"使用条件":trialTypes.TryGetValue(node.TypeId,out var type)?type.Title:"当前节点";
    }
    private Result<Unit> SelectTrialNode(string id)
    {
        if(Trial==null)return Refresh();
        var matches=Trial.Steps.Take(visibleSteps).Select((s,i)=>(s,i)).Where(p=>p.s.Node==id||p.s.Values.ContainsKey(id)).ToArray();
        if(matches.Length>0){traceIndex=matches.Where(p=>p.i>traceIndex).DefaultIfEmpty(matches[0]).First().i;showTrace=true;}
        return Refresh();
    }

    private Result<Unit> EditGraph(string key,string value)
    {
        if(page!=Page.Graph||draft?.Content.Blueprint is not {} graph)return Message("这张蓝图已关闭。");
        if(key.StartsWith("B/",StringComparison.Ordinal))return EditBlueprint(key,value);
        if(!InTrial)return Message("请先打开试算。");
        if(key.StartsWith("Timing/",StringComparison.Ordinal)&&Enum.TryParse<WorkTrigger>(key.Substring(7),out var trigger)&&graph.Nodes.Any(n=>n.TypeId=="entry."+trigger))
        {previewTrigger=trigger;ResetTrial(false);return Message("");}
        return TrialAction(key,value);
    }
}
