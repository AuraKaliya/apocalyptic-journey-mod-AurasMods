using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Simulation;

internal sealed partial class IsolatedBattle
{
    internal Result<SimulationOutcomes> ExploreOutcomes(SimulationAction action,int budget)
    {
        if(action==null||!ReferenceEquals(action.Session,this)||action.Step!=index)
            return Result<SimulationOutcomes>.Failure(CoreErrorCode.StaleRevision,"请重新选择本步的候选。");
        if(budget is <1 or >32)return Result<SimulationOutcomes>.Failure(CoreErrorCode.InvalidInput,"随机分支预算为 1 至 32。");
        var known=((BattleRules)State.Boundary).Work?.Enemies;
        var enemies=State.Units.Where(u=>u.Active&&u.Side==VisibleSide.Enemy&&(known==null||known.Contains(u.InstanceId)))
            .Select(u=>u.InstanceId).ToArray();
        var outcomes=new List<SimulationOutcome>();
        int attempts=0;
        bool truncated=false;
        void Expand(string[] path)
        {
            if(outcomes.Count>=budget||attempts++>=128){truncated=true;return;}
            var copy=new IsolatedBattle(State){index=this.index};
            var candidate=new SimulationAction(action.CardInstance,action.TargetInstance,index,copy);
            SimulationStep step;
            try{step=copy.Step(candidate,path).Value;}
            catch(OverflowException){step=copy.NumericGap("数值超出试算范围。").Value;}
            if(step.FirstGap?.Operation!="RandomTarget"||enemies.Length==0)
            {
                outcomes.Add(new SimulationOutcome(path,step));return;
            }
            if(path.Length>=8){truncated=true;return;}
            foreach(var enemy in enemies)
            {
                if(truncated)return;
                var next=new string[path.Length+1];
                Array.Copy(path,next,path.Length);next[path.Length]=enemy;
                Expand(next);
            }
        }
        Expand(Array.Empty<string>());
        return Result<SimulationOutcomes>.Success(new SimulationOutcomes(outcomes,truncated));
    }
}
