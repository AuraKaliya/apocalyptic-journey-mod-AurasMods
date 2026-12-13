using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Records;

namespace Aura.Core.Replay;

internal sealed class ReplaySceneTrack
{
    private readonly HashSet<string> basic;
    internal StructuredTrack Structured {get;}

    internal ReplaySceneTrack(RecordInfo record,IEnumerable<RecordObservation> observations,StructuredTrack structured)
    {
        Structured=structured;
        basic=new HashSet<string>(observations.Where(o=>o.Kind==RecordObservationKind.RecordingPolicy&&o.Source=="Basic"&&
            o.Player==record.Perspective&&o.AfterSequence<=record.LastSequence).Select(o=>o.BattleId),StringComparer.Ordinal);
    }

    internal bool CanRender(string battle)=>!basic.Contains(battle)&&Structured.Has(battle);

    internal string MissingReason(string battle)=>basic.Contains(battle)?
        ContributionStatistics.BasicReason:ContributionStatistics.NoSceneReason;

    internal IEnumerable<string> Coverage(VideoRequest request)
    {
        var segment=request.Segment;
        if(!CanRender(segment.BattleId))return new[]{MissingReason(segment.BattleId)};
        return Structured.Coverage(segment,request.First,request.Last,request.Start,request.End);
    }
}
