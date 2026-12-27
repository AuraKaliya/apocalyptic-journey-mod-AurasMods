using System;
using System.Collections.Generic;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Operations;

namespace Aura.Core.Simulation;

/// <summary>Breadth-first, bounded forks. Only completed steps can become parents.</summary>
internal static class BattleBranches
{
    internal sealed class Branch
    {
        internal readonly Branch? Parent;
        internal readonly SimulationAction Action;
        internal readonly SimulationStep Result;
        internal readonly int Depth;
        internal Branch(Branch? parent,SimulationAction action,SimulationStep result)
        {Parent=parent;Action=action;Result=result;Depth=(parent?.Depth??0)+1;}
    }

    internal static IEnumerable<Branch> Explore(BattleSnapshot root,int depth,int budget,Func<BattleSnapshot,SimulationAction,Branch?,bool> allow)
    {
        var queue=new Queue<Branch?>();
        queue.Enqueue(null);
        while(queue.Count>0&&budget>0)
        {
            var parent=queue.Dequeue();
            var snapshot=parent?.Result.Snapshot??root;
            foreach(var choice in new IsolatedBattle(snapshot).Candidates())
            {
                if(!allow(snapshot,choice,parent))continue;
                if(budget--<=0)yield break;
                var fork=new IsolatedBattle(snapshot);
                var action=new SimulationAction(choice.CardInstance,choice.TargetInstance,0,fork);
                Result<SimulationStep> step;
                try{step=fork.Step(action,Array.Empty<string>());}
                catch(OverflowException){step=fork.NumericGap("数值超出试算范围");}
                if(!step.IsSuccess)continue;
                var branch=new Branch(parent,action,step.Value);
                yield return branch;
                if(branch.Depth<depth&&step.Value.FirstGap==null)queue.Enqueue(branch);
            }
        }
    }
}
