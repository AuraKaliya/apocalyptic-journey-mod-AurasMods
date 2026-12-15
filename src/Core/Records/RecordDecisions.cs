using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private void CaptureDecision(RecordBook book,ScopeRef scope,ArchivedCheckpoint point)
    {
        if(point.Simulation!=null||book.Decisions.ContainsKey(point.Sequence)||point.Gaps.Contains(RecordGapKind.State))return;
        long start=performance==null?0:Stopwatch.GetTimestamp();
        var result=snapshots.CaptureBattle(scope,core.LocalPlayer);
        if(!result.IsSuccess||!SamePublicState(point,result.Value))return;
        var detailPoint=new ArchivedCheckpoint{Adventure=point.Adventure,Perspective=point.Perspective,Battle=point.Battle,
            Sequence=point.Sequence,Milliseconds=point.Milliseconds,Units=point.Units,Gaps=point.Gaps,NativeBatch=point.NativeBatch};
        SetSimulation(detailPoint,result.Value);
        book.PutDecision(detailPoint);
        performance?.Measured("decisions",start);
    }
    private static bool SamePublicState(ArchivedCheckpoint cp,BattleSnapshot snapshot)=>
        cp.Units.Length==snapshot.Units.Count&&cp.Units.All(u=>snapshot.Units.Any(v=>v.InstanceId==u.Id&&v.Health==u.Health&&
            v.MaxHealth==u.MaximumHealth&&v.Shield==u.Shield&&v.Buffs.Count==u.Buffs.Count&&
            u.Buffs.All(b=>v.Buffs.Any(w=>w.Id==b.Id&&w.Stacks==b.Level))));
}

internal sealed partial class RecordBook
{
    internal readonly Dictionary<long,ArchivedCheckpoint> Decisions=new();
    internal ArchivedCheckpoint WithDecision(ArchivedCheckpoint point)=>Decisions.TryGetValue(point.Sequence,out var local)?local:point;
    internal void PutDecision(ArchivedCheckpoint point)
    {
        if(!Checkpoints.TryGetValue(point.Sequence,out var parent)||parent.Battle!=point.Battle||parent.Perspective!=point.Perspective||
            parent.Adventure!=point.Adventure||point.Simulation==null)throw new InvalidOperationException("试算决策与当前检查点不一致。");
        if(Decisions.ContainsKey(point.Sequence))return;
        point.Units=parent.Units;
        Decisions.Add(point.Sequence,point);
        var row=new JournalRow{Decision=point};
        if(CanQueue)Queue(row);else Pending(row);
    }
}
