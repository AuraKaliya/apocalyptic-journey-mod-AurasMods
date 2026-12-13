using System.Collections.Generic;
using System.IO;
using Aura.Core.Api.Records;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    internal Replay.StructuredTrack FreezePresentation(string owner,string record,long through,IReadOnlyList<RecordObservation> observations)
    {
        var view=store.Resolve(owner,record);
        if(!core.HasLocalPlayer||core.LocalPlayer.Id!=owner||view.Info.Perspective!=owner||through>view.Info.LastSequence)
            throw new InvalidDataException("战场表现的视角或封存位置不匹配。");
        var rows=new List<(RecordObservation,SceneCommit)>();
        foreach(var row in observations)
            if(row.Kind==RecordObservationKind.BattlePresentation&&row.Player==owner&&row.AfterSequence<=through&&
                view.Book.Observations.TryGetValue(row.Id,out var original)&&original.AfterSequence==row.AfterSequence&&
                original.BattleId==row.BattleId&&view.Book.Performances.TryGetValue(original.Id,out var data))
                rows.Add((original,data));
        return new Replay.StructuredTrack(rows,PresentationMedia,core.Runtime,RecordContent);
    }
}
