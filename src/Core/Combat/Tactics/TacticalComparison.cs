using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalPlanner
{
    internal TacticalOption[] ListOptions(RouteStep[] path,string clue,object owner,RouteStep[]? suggested=null)
    {
        var extra=suggested is {Length:>1}?new[]{new TacticalOption{Owner=owner,Token=string.Join(",",suggested.Select(x=>Alias(x.Move))),
            Suggested=true,Title=string.Join(" → ",suggested.Select(x=>ActionText(x.Move))),
            HandInstance=suggested[0].Move.Action.Kind==AutoActionKind.PlayCard?suggested[0].Move.Action.Id:""}}:Array.Empty<TacticalOption>();
        return extra.Concat(Choices.Select(m=>new TacticalOption
        {
            Owner=owner,Token=Alias(m),Current=path.FirstOrDefault()?.Matches(m)==true,
            Suggested=Alias(m)==clue,Title=ActionText(m),
            HandInstance=m.Action.Kind==AutoActionKind.PlayCard?m.Action.Id:""
        })).OrderByDescending(x=>x.Current).ThenByDescending(x=>x.Suggested).ToArray();
    }

    internal string ForecastRoute(RouteStep[] route,out string detail,out IReadOnlyList<TacticalReading> readings,bool inline=false)
    {
        detail="";readings=Array.Empty<TacticalReading>();
        if(route.Length==0)return NoChoice;
        var before=Frame.State;
        var steps=new List<string>();
        var summary=new List<string>();
        var numbers=new List<TacticalReading>();
        bool stop=false;
        foreach(var step in route)
        {
            var move=step.Move;
            string action=ActionText(move);
            summary.Add(action);
            if(step.After is not {} after)
            {
                stop=true;
                string condition=move.Action.Kind==AutoActionKind.EndTurn?"结束后的敌方行动未计入。":
                    (step.Stop==""?"需要现场结算":step.Stop)+"。"+Notes(move);
                if(move.Action.Kind==AutoActionKind.UseSkill&&move.Estimate is {Count:>0})
                    condition+="\n技能直接效果估算　"+Impact(move.Estimate);
                steps.Add((steps.Count+1)+"．"+action+"\n"+condition);
                summary.Add(condition);
                break;
            }
            string change=Impact(IsolatedBattle.Compare(before,after),played:move);
            steps.Add((steps.Count+1)+"．"+action+"\n"+(change==""?"":change+"\n")+"剩余 "+after.Power+" 点魔能。");
            before=after;
        }
        detail=string.Join("\n\n",steps);
        if(before!=Frame.State)
        {
            string gain=Impact(IsolatedBattle.Compare(Frame.State,before),inline?null:numbers);
            if(gain!="")summary.Add((stop?"仅已核实步骤":"合计")+" · "+gain);
        }
        readings=numbers.AsReadOnly();
        return string.Join("\n",summary);
    }

    internal string Observed(BattleSnapshot after)
    {
        var change=Impact(IsolatedBattle.Compare(Frame.State,after));
        return change==""?"可核实的资源和状态未改变。":change;
    }

    private string Difference(BattleSnapshot baseline,BattleSnapshot other)
    {
        var lines=new List<string>();
        foreach(var group in IsolatedBattle.Compare(baseline,other).Where(x=>!x.IsText&&x.Before!=x.After).GroupBy(x=>x.ObjectId))
        {
            var unit=Frame.State.Units.FirstOrDefault(u=>u.InstanceId==group.Key);
            if(unit==null)continue;
            var changes=new List<string>();
            foreach(var d in group)
            {
                string field=d.Field switch
                {
                    "Power"=>"魔能","Health"=>"生命","Shield"=>"护盾",
                    _ when d.Field.StartsWith("Buff/",StringComparison.Ordinal)=>Frame.Label(d.Field.Substring(5)) is {Length:>0} label?label:"状态层数",
                    _=>""
                };
                if(field!="")changes.Add(field+(d.After>d.Before?"多 ":"少 ")+Math.Abs((long)d.After-d.Before));
            }
            if(changes.Count>0)lines.Add(Subject(unit)+"　"+string.Join("，",changes));
        }
        return lines.Count==0?"可核实的生命、护盾、魔能和状态变化相同。":string.Join("\n",lines);
    }

    internal TacticalComparison Compare(RouteStep[] current,RouteStep[] alternative,bool replay=false)
    {
        string a=ForecastRoute(current,out string left,out _,true);
        string b=ForecastRoute(alternative,out string right,out _,true);
        string difference="有步骤需要现场结算，不能比较整条路线的净收益。";
        // Compare like for like. A verified first action is enough even when a later draw is unknown.
        if(current.FirstOrDefault()?.After is {} baseline&&alternative.FirstOrDefault()?.After is {} other)
        {
            difference=(replay?"首步差异 · 备选相对实况":"首步差异 · 备选相对当前")+"\n"+Difference(baseline,other);
        }
        if(!replay&&current.Length>1&&alternative.Length>1&&current[0].Matches(alternative[0].Move))
        {
            int common=0;
            while(common<Math.Min(current.Length,alternative.Length)&&current[common].Matches(alternative[common].Move))common++;
            difference="前 "+common+" 步相同，比较后续行动。\n"+
                (current.Last().After is {} leftEnd&&alternative.Last().After is {} rightEnd?Difference(leftEnd,rightEnd):"后续需现场结算。");
        }
        return new TacticalComparison{Current=a,Alternative=b,Difference=difference,Detail="当前计划\n"+left+"\n\n备选计划\n"+right};
    }
}

internal sealed partial class TacticalService
{
    private sealed partial class Bound
    {
        private Result<Unit> WithPlan(ScopeRef battle,string key,long version,Func<Encounter,TacticalPlanner,Result<Unit>> action)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            if(service.options?.Advisor!=true)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"顾问已关闭。");
            var e=service.Scene(battle);
            var read=service.Self(simulations,e,e.Deep);
            if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
            if(!e.Ready||key!=e.LastState||version!=e.PlanVersion||e.Route.Length==0)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"计划已经更新，请重新查看。");
            return action(e,read.Value);
        }
        public Result<Unit> ForecastPlan(ScopeRef battle,string stateKey,long planVersion)=>
            WithPlan(battle,stateKey,planVersion,(e,p)=>
            {
                var text=p.ForecastRoute(e.Route,out var details,out var readings);
                e.Asked("试算当前计划");e.Answer(text,details,readings:readings,version:e.PlanVersion);
                return Result<Unit>.Success(Unit.Value);
            });
        public Result<Unit> ComparePlan(ScopeRef battle,string stateKey,long planVersion,TacticalOption option)=>
            WithPlan(battle,stateKey,planVersion,(e,p)=>
            {
                if(option!=null&&ReferenceEquals(option.Owner,e.OptionOwner)&&e.Suggested.Length>1&&
                    option.Token==string.Join(",",e.Suggested.Select(x=>p.Alias(x.Move)))&&
                    p.FollowPrefix(option.Token,out var verified,out _)&&verified.Length==e.Suggested.Length&&
                    verified.Zip(e.Suggested,(a,b)=>a.Matches(b.Move)).All(x=>x))
                {
                    e.StopSearch();e.Preview=verified;e.Comparison=p.Compare(e.Route,verified);
                    e.Trace?.Record("compare-proposal",e.PlanVersion,new{length=verified.Length},new{option.Token},e.PlanRequest);
                    service.nextTick=0;return Result<Unit>.Success(Unit.Value);
                }
                if(option==null||!ReferenceEquals(option.Owner,e.OptionOwner)||
                    p.Choices.FirstOrDefault(x=>p.Alias(x)==option.Token) is not {} move||e.Route[0].Matches(move))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请选择当前计划之外的合法首步。");
                e.BeginComparison(p,move);
                return Result<Unit>.Success(Unit.Value);
            });
        public Result<Unit> PreferPlan(ScopeRef battle,string stateKey,long planVersion,TacticalComparison comparison)=>
            WithPlan(battle,stateKey,planVersion,(e,p)=>
            {
                if(comparison==null||!ReferenceEquals(e.Comparison,comparison)||e.Preview.Length==0||
                    !p.FollowPrefix(string.Join(",",e.Preview.Select(s=>p.Alias(s.Move))),out var path,out _)||
                    path.Length!=e.Preview.Length||!path.Zip(e.Preview,(a,b)=>a.Matches(b.Move)).All(v=>v))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"备选已失效，请重新比较。");
                if(e.Advice.Pending!=null)e.Stale("已切换计划，上一份分析已取消。");
                e.StopPilot("已切换计划，请重新确认代理。");
                e.StopSearch();e.Strategy=e.Clue="";e.Annotations=Array.Empty<BattleMark>();
                e.Publish(path,"本人选择","只改变建议，仍由你出牌。",p);
                e.RememberGuidance(p.Frame);
                service.SyncMarks(e);service.nextTick=0;
                return Result<Unit>.Success(Unit.Value);
            });
    }
}
