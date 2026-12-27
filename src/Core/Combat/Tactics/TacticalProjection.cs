using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalService
{
    internal bool Waiting(ScopeRef battle,string actor,int round)
    {
        var e=current;
        return Knowledge.HasProjection&&e!=null&&e.Battle.Equals(battle)&&e.Round==actor+"/"+round&&e.Auto.Pending is {IsCompleted:false};
    }
    internal TacticalPlanner Finish(TacticalFrame f)
    {
        Enrich(f);
        var scene=Scene(f.State.Battle);
        return new TacticalPlanner(f,projection!.Plans[projection.AutoPlan].Rules.Concat(scene.AutoTemporary.Rules).ToArray());
    }
    internal void Stop(ScopeRef battle,string actor)
    {
        var e=current;
        if(e==null||!e.Battle.Equals(battle)||!e.Round.StartsWith(actor+"/",StringComparison.Ordinal))return;
        if(e.Auto.Pending!=null)e.Projection="投影分析已取消";
        e.Auto.Reset();e.Plan.Clear();e.LocalOnce=false;
    }

    // Called again by the existing host tick. No Unity object crosses the model wait.
    internal bool Decide(TacticalFrame f,List<AutoCandidate> candidates,out TacticalPlanner planner,out TacticalMove? choice)
    {
        var cfg=projection!;var e=Scene(f.State.Battle);
        string round=f.State.ActorUnitId+"/"+f.Round;
        if(e.Round!=round){e.Round=round;e.Plan.Clear();e.Auto.Reset();e.RoundCount=0;e.LocalOnce=false;}
        IncludeSignals(e,f);
        Enrich(f);
        var p=planner=Planner(f,cfg.Plans[cfg.AutoPlan],e.AutoTemporary,candidates,2);
        choice=p.Choices.FirstOrDefault();
        string note="";
        if(e.Plan.Count>0&&f.LastOutcome!=AutoOutcome.Settled)
        {e.Plan.Clear();note="前一步未完整生效，改用本地策略";}
        var link=e.Auto;
        // An index is meaningful only in the exact ordered candidate set sent to this model.
        string signature=Stamp(f,Knowledge.Revision)+Newtonsoft.Json.JsonConvert.SerializeObject(
            p.Choices.Select(m=>new{m.Action.Id,m.Action.Definition,m.Action.Cost,m.Score,Target=m.Target?.InstanceId,m.PreferredCard}));
        bool reply=link.Pending!=null;
        if(reply)
        {
            if(!link.Pending!.IsCompleted){choice=null;return false;}
            var answer=link.Pending.GetAwaiter().GetResult();
            link.Pending=null;
            if(link.Stamp!=signature){note="局面变化，已重选";link.Reset();}
            else if(answer.Error.Length>0){note=answer.Error;link.Reset();}
            else
            {
                int[] steps=ParseSteps(answer.Text,p.Choices.Count);
                if(steps.Length==0)note="模型返回了无效候选，改用本地策略";
                foreach(int i in steps.Take(cfg.Mode==TacticalMode.TurnPlan?6:1))
                {
                    var picked=p.Choices[i];
                    e.Plan.Enqueue((picked.Action.Id,picked.Action.Definition,picked.Target?.InstanceId??"",picked.Action.Cost));
                }
            }
        }
        bool accepted=false;
        if(e.Plan.Count>0)
        {
            var proposed=e.Plan.Dequeue();
            var valid=p.Choices.FirstOrDefault(m=>m.Action.Id==proposed.id&&m.Action.Definition==proposed.definition&&m.Action.Cost==proposed.cost&&
                (m.Target?.InstanceId??"")==proposed.target);
            if(valid==null){e.Plan.Clear();note="计划失效，重新判断";}
            else{choice=valid;accepted=true;note="模型计划";}
        }
        bool difficult=p.Choices.Count>1&&(p.Choices.Any(m=>m.Gap.Length>0)||p.Choices[0].Score-p.Choices[1].Score<=8);
        bool localOnce=e.LocalOnce;e.LocalOnce=false;
        if(!localOnce&&!reply&&!accepted&&cfg.AutoModel>=0&&cfg.Mode!=TacticalMode.Offline&&
           (cfg.Mode!=TacticalMode.Difficult||difficult)&&p.Choices.Count>1&&
           e.AutoCount<cfg.AutomaticLimit&&e.RoundCount<cfg.RoundLimit&&
           (cfg.Mode!=TacticalMode.TurnPlan||e.RoundCount==0))
        {
            var start=Start(e,link,p,cfg.AutoModel,"根据合法候选选择当前行动。",true,signature);
            if(start.IsSuccess){choice=null;e.AutoCount++;e.RoundCount++;e.Projection="投影正在分析战局…";return false;}
            note=start.Error.Message;
        }
        // Only the committed action becomes public. Never expose the unplayed hand to the advisor.
        e.Projection=(note.Length==0?"本地策略":note)+" · "+(choice==null||choice.Action.Kind==AutoActionKind.EndTurn?
            "投影结束行动":"投影已选择行动")+(p.Blocked.Count>0?" · 已排除 "+p.Blocked.Count+" 项":"");
        return true;
    }

    internal static int[] ParseSteps(string text,int count)
    {
        if(text.Length>256)return Array.Empty<int>();
        try
        {
            var data=JArray.Parse(text);
            if(data.Count is <1 or >6||data.Any(x=>x.Type!=JTokenType.Integer))return Array.Empty<int>();
            var indices=data.Select(x=>(int)x).ToArray();
            return indices.All(i=>i>=0&&i<count)&&indices.Distinct().Count()==indices.Length?indices:Array.Empty<int>();
        }
        catch(Exception e) when(e is Newtonsoft.Json.JsonException or OverflowException or InvalidCastException){return Array.Empty<int>();}
    }
}
