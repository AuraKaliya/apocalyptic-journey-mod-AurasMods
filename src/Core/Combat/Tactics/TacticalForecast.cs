using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalPlanner
{
    // This text is also an optional agent input. Never include native object ids or player names.
    private string ShowChanges(IReadOnlyList<SimulationDelta> changes)
    {
        var units=Frame.State.Units.Where(u=>u.Active).ToList();
        var result=new List<string>();
        foreach(var delta in changes)
        {
            int index=units.FindIndex(u=>u.InstanceId==delta.ObjectId);
            if(index<0||delta.IsText)continue;
            var unit=units[index];
            string subject=unit.InstanceId==Frame.State.ActorUnitId?"自己":BattleBrief.Unit(Frame,unit.InstanceId);
            string field=delta.Field switch
            {
                "Health"=>"生命","Shield"=>"护盾","Power"=>"魔能",
                _ when delta.Field.StartsWith("Buff/",StringComparison.Ordinal)=>Frame.Label(delta.Field.Substring(5)) is {Length:>0} label?label:"状态",
                _=>""
            };
            long change=(long)delta.After-delta.Before;
            if(field.Length>0&&change!=0)result.Add(subject+field+(change>0?"+":"")+change);
        }
        return string.Join("、",result.Take(8))+(result.Count>8?"等 "+result.Count+" 项":"");
    }

    private void Incomplete(TacticalMove root,BattleBranches.Branch branch,ref int randomBudget)
    {
        var gap=branch.Result.FirstGap!;
        root.DeathBoundary=gap.Operation=="Death";
        root.Gap=gap.Operation switch
        {
            "Death"=>"死亡或复活需现场结算",
            "RandomTarget"=>"随机结果未知",
            _ when gap.Reason==CardRule.Deferred=>"等待时锁触发",
            _ when gap.Reason.StartsWith("抽牌",StringComparison.Ordinal)=>"抽牌后需重新判断",
            _=>"部分效果无法试算"
        };
        string message="";
        if(branch.Result.Estimate is {} estimate)
        {
            root.Estimate=estimate.Changes;root.Caveat=estimate.Note;
            string changes=ShowChanges(estimate.Changes);
            if(changes.Length>0)message="牌面估算 · "+changes+"。"+estimate.Note;
        }
        else if(gap.Operation=="RandomTarget"&&randomBudget>0)
        {
            randomBudget--;
            var outcomes=((IsolatedBattle)branch.Action.Session).ExploreOutcomes(branch.Action,8);
            if(!outcomes.IsSuccess)return;
            var data=outcomes.Value;
            long EnemyLife(BattleSnapshot s)=>s.Units.Where(u=>u.Side==VisibleSide.Enemy&&u.Active).Sum(u=>(long)u.Health);
            long current=EnemyLife(Frame.State);
            var losses=data.Items.Where(x=>x.Step.FirstGap==null).Select(x=>current-EnemyLife(x.Step.Snapshot)).ToArray();
            message="随机目标 · 已看 "+data.Items.Count+" 条路径"+(data.Truncated?"，未列尽":"");
            if(losses.Length>0)message+="，完整路径中敌方合计失血 "+losses.Min()+" 至 "+losses.Max();
            if(losses.Length<data.Items.Count)message+="，另有 "+(data.Items.Count-losses.Length)+" 条需现场结算";
        }
        if(message.Length==0)return;
        if(root.Estimate==null)root.Caveat=message;
        root.Preview=message;
        if(Forecasts.Count>=16)return;
        Forecasts.Add(root.Name+" · "+message);
        PrivateTrials.Add(TrialLabel(branch.Action)+" · "+message);
    }

    private string TrialLabel(SimulationAction action)
    {
        int slot=Frame.Slot(action.CardInstance);
        var card=Frame.State.Hand[slot-1];
        string title="初始手牌 "+slot+" · "+card.Name;
        if(card.Target!=SimulationTarget.Selected)return title;
        var units=Frame.State.Units.Where(u=>u.Active).ToList();
        int index=units.FindIndex(u=>u.InstanceId==action.TargetInstance);
        if(index<0)return title;
        var target=units[index];
        return title+" → "+(target==Frame.Actor?"自己":BattleBrief.Unit(Frame,target.InstanceId));
    }
}
