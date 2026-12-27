using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Tactics;
using Aura.Core.Simulation;

namespace Aura.Core.Replay;

internal sealed partial class ReplayService
{
    private sealed partial class Api : IReplayReviewApi
    {
        public Result<ReplayReview> Review(PlaybackSession session,long start)
        {
            var found=Find(session);
            return found.IsSuccess?found.Value.Timeline.Review(start,found.Value.Media):Result<ReplayReview>.Failure(found.Error);
        }
    }
}

internal sealed partial class ReplayTimeline
{
    internal Result<ReplayReview> Review(long start,IReadOnlyList<RecordObservation> observations)
    {
        var span=Segment(start);
        if(span==null)return Result<ReplayReview>.Failure(CoreErrorCode.SourceUnavailable,"请从可还原的战斗区间开始。");
        const int batch=8;
        var points=checkpoints.Values.Where(c=>c.Sequence>=start&&c.Sequence<=span.LastSequence)
            .OrderBy(c=>c.Sequence).Take(batch+1).ToArray();
        var rows=new List<(long weight,ReplayDecision row)>();
        int missing=0,partial=0;
        foreach(var cp in points.Take(batch))
        {
            long end=points.FirstOrDefault(p=>p.Sequence>cp.Sequence)?.Sequence??span.LastSequence;
            if(cp.BattleId!=span.BattleId||cp.RecordId!=Session.RecordId||cp.Simulation is not {} state||
                !Own(state)||Session.Gaps.Any(g=>g.FromSequence<=end&&
                    g.ThroughSequence>=cp.Sequence&&g.Kind is RecordGapKind.State or RecordGapKind.Storage or RecordGapKind.Attribution))
            {missing++;continue;}
            if(!state.CanPlay||state.Hand.Count==0||end==cp.Sequence)continue;
            var play=OriginalPlay(cp,end,observations);
            if(play==null)continue;
            if(play.Gap!=null||play.Payment.Paid==null||!observations.Any(o=>o.Kind==RecordObservationKind.PhysicalCardPlay&&
                o.Player==Session.Perspective&&o.BattleId==cp.BattleId&&o.PlayId==play.Payment.ActionId&&o.OperationId==play.Payment.OperationId&&
                o.CardInstance==play.PhysicalCard&&o.AfterSequence>=cp.Sequence&&o.AfterSequence<=end)||play.ClosingCheckpoint is not {} closing||
                closing.RecordId!=cp.RecordId||closing.Simulation is not {} after||!Own(after))
            {missing++;continue;}
            if(!TryDecision(cp,state,play,after,rows,ref partial))missing++;
        }
        bool Own(BattleSnapshot state)=>state.Player.Kind==OwnerKind.Player&&state.Player.Id==Session.Perspective&&
            state.Battle.InstanceId==span.BattleId&&state.Units.Any(u=>u.InstanceId==state.ActorUnitId&&u.Side==VisibleSide.LocalPlayer);
        return Result<ReplayReview>.Success(new ReplayReview
        {
            Examined=Math.Min(points.Length,batch),Missing=missing,Partial=partial,Next=points.Length>batch?points[batch].Sequence:null,
            Decisions=rows.OrderByDescending(x=>x.weight).Take(3).Select(x=>x.row).OrderBy(r=>r.Sequence).ToList().AsReadOnly()
        });
    }

    // Replay only one step, without importing the observed draw stream, live preferences or a model.
    private static bool TryDecision(RecordCheckpoint cp,BattleSnapshot state,ReplayRecordedPlay play,BattleSnapshot after,
        List<(long,ReplayDecision)> rows,ref int partial)
    {
        var frame=new TacticalFrame{State=state};
        new BattleNotes().Identify(frame);
        var planner=new TacticalPlanner(frame,Array.Empty<TacticalRule>());
        planner.Plan(state.Hand.Where(c=>c.Usable&&c.UnavailableReason==null&&c.Target!=SimulationTarget.RandomEnemy)
            .Select(c=>new AutoCandidate(c.InstanceId,AutoActionKind.PlayCard,c.DefinitionId,c.ChargedPower)),1);
        var original=planner.Choices.FirstOrDefault(m=>m.Action.Id==play.PhysicalCard&&m.Action.Cost==play.Payment.Paid&&
            (m.Target==null||m.Target.InstanceId==play.Payment.TargetId));
        if(original==null||!planner.FollowPrefix(planner.Alias(original),out var actual,out _)||
            actual[0].After is not {} expected||IsolatedBattle.Compare(expected,after).Count!=0)return false;
        if(planner.Choices.Count>17||cp.Gaps.Contains(RecordGapKind.Rules)||state.Hand.Any(c=>c.Target==SimulationTarget.RandomEnemy||c.UnavailableReason!=null))partial++;
        bool unknown=false;
        foreach(var move in planner.Choices.Where(m=>m!=original).Take(16))
        {
            if(!planner.FollowPrefix(planner.Alias(move),out var alt,out _)||alt[0].After is not {} other)
            {unknown=true;continue;}
            long weight=IsolatedBattle.Compare(expected,other)
                .Where(d=>!d.IsText&&d.Field is "Health" or "Shield" or "Power").Sum(d=>Math.Abs((long)d.After-d.Before));
            if(weight==0)continue;
            var comparison=planner.Compare(actual,alt,replay:true);
            rows.Add((weight,new ReplayDecision
            {
                Sequence=cp.Sequence,Milliseconds=cp.PresentationMilliseconds,
                Played=planner.ListOptions(actual,"",new object()).Single(x=>x.Current).Title+" · 实付 "+play.Payment.Paid+" 魔能",
                Observed=planner.Observed(after),Alternative=comparison.Alternative,Comparison=comparison.Difference
            }));
            return true;
        }
        return !unknown;
    }
}
