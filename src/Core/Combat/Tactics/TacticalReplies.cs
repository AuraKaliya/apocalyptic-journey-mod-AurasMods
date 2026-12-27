using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalPlanner
{
    // Local display only. The agent uses aliases and its own bounded change summaries.
    internal string Subject(VisibleUnit unit)
    {
        if(unit.InstanceId==Frame.State.ActorUnitId)return "自己";
        string name=string.IsNullOrWhiteSpace(unit.Name)?(unit.Side==VisibleSide.Enemy?"敌人":"队友"):unit.Name;
        var same=Frame.State.Units.Where(u=>u.Active&&u.Side==unit.Side&&u.Name==unit.Name).ToArray();
        return same.Length<2?name:name+"（"+(Array.FindIndex(same,u=>u.InstanceId==unit.InstanceId)+1)+"）";
    }

    private string ActionText(TacticalMove move)
    {
        if(move.Action.Kind==AutoActionKind.EndTurn)return "结束行动";
        string target=move.Target==null?"":"对"+Subject(move.Target);
        string slot=move.DuplicateSlot>0?"第 "+move.DuplicateSlot+" 张手牌":"";
        return target+(move.Action.Kind==AutoActionKind.UseSkill?"使用技能":"打出")+slot+"【"+move.ActionTitle+"】";
    }

    private string Impact(IReadOnlyList<SimulationDelta> changes,List<TacticalReading>? readings=null,TacticalMove? played=null,string? namedEnemy=null)
    {
        var lines=new List<string>();
        var power=changes.FirstOrDefault(x=>x.ObjectId==Frame.State.ActorUnitId&&x.Field=="Power"&&!x.IsText);
        long net=power==null?0:(long)power.After-power.Before;
        int cost=played?.Action.Cost??0;
        bool separate=cost>0&&net!=-cost;
        if(separate)
        {
            string result=net==0?"魔能回到原值":$"魔能净{(net>0?"增加":"减少")} {Math.Abs(net)} 点";
            lines.Add($"出牌先消耗 {cost} 点魔能，结算后{result}。");
        }
        foreach(var group in changes.Where(x=>!x.IsText&&x.Before!=x.After).GroupBy(x=>x.ObjectId))
        {
            var unit=Frame.State.Units.FirstOrDefault(u=>u.InstanceId==group.Key);
            if(unit==null)continue;
            bool self=unit==Frame.Actor;
            var clauses=new List<string>();
            foreach(var d in group.OrderBy(d=>d.Field=="Health"?1:0))
            {
                if(separate&&d==power)continue;
                TacticalResource? resource=d.Field switch
                {
                    "Power"=>TacticalResource.Power,"Shield"=>TacticalResource.Shield,"Health"=>TacticalResource.Health,_=>null
                };
                bool up=d.After>d.Before;
                long amount=Math.Abs((long)d.After-d.Before);
                if(resource.HasValue)
                {
                    var reading=new TacticalReading(resource.Value,d.Before,d.After);
                    if(self&&readings!=null&&readings.Count<3)
                    {
                        readings.Add(reading);
                        continue;
                    }
                    string verb=d.Field=="Power"?(up?"恢复":"消耗"):up?(d.Field=="Health"?"回复":"获得"):"失去";
                    clauses.Add(verb+" "+amount+" 点"+reading.Name);
                }
                else if(d.Field.StartsWith("Buff/",StringComparison.Ordinal))
                {
                    string label=Frame.Label(d.Field.Substring(5));
                    clauses.Add((up?"获得":"失去")+" "+amount+" 层"+(label.Length==0?"状态":"【"+label+"】"));
                }
            }
            if(clauses.Count==2&&clauses.All(s=>s.StartsWith("失去 ",StringComparison.Ordinal)))
            {
                clauses[0]+="和"+clauses[1].Substring(2);
                clauses.RemoveAt(1);
            }
            if(clauses.Count>0)lines.Add((self?(lines.Count==0?"":"你"):unit.InstanceId==namedEnemy?"对方":Subject(unit))+string.Join("，",clauses)+"。");
        }
        return string.Join("\n",lines);
    }

    private static string Notes(TacticalMove move)
    {
        var lines=new List<string>();
        if(move.Rationale.Any())lines.Add(string.Join("，",move.Rationale)+"。");
        if(move.Caveat.Length>0)lines.Add(move.Caveat.Replace("随机目标 · ","目标随机，").TrimEnd('。')+"。");
        if(move.Gap.Length>0)lines.Add(move.Gap+"。");
        if(move.RuleNames.Count>0)
        {
            string names=string.Join("、",move.RuleNames.Distinct().Take(2));
            lines.Add("参考了"+names+(move.RuleNames.Count>2?$"等 {move.RuleNames.Count} 条原则":"")+"。");
        }
        return string.Join("\n",lines);
    }

    internal string Describe(TacticalMove move,bool first=false)
    {
        string action=ActionText(move);
        if(move.Blocked.Length>0)return action+"不可选。"+move.Blocked.Replace("受限 · ","受到限制，").Replace("无法核实 · ","无法核实条件，")+"。";
        string lead=first?(move.Action.Kind==AutoActionKind.EndTurn?"建议":"先"):"";
        string impact=move.Observed!=null?Impact(move.Observed,played:move):move.Estimate!=null?Impact(move.Estimate):"";
        if(impact.Length>0&&move.Observed==null)impact="按牌面估算，"+impact;
        return string.Join("\n",new[]{lead+action+"。",impact,Notes(move)}.Where(x=>x.Length>0));
    }

    private static List<BattleBranches.Branch> Path(BattleBranches.Branch leaf)
    {
        var path=new List<BattleBranches.Branch>();
        for(var node=leaf;node!=null;node=node.Parent)path.Add(node);
        path.Reverse();
        return path;
    }

    internal string ForecastReply(out string detail,out IReadOnlyList<TacticalReading> readings)=>
        ForecastRoute(FirstLine(),out detail,out readings);
}
