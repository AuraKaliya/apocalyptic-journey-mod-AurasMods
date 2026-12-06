using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Records;

namespace Aura.Core.Replay;

internal sealed class ReplaySceneTrack
{
    private readonly Dictionary<string,RecordObservation[]> battles;
    internal readonly Func<string,byte[]> Read;
    internal LegacyV17.V17Timeline? Historical {get;}

    internal ReplaySceneTrack(RecordInfo record,IEnumerable<RecordObservation> observations,Func<string,byte[]> read,LegacyV17.V17Timeline? historical=null)
    {
        Read=read;Historical=historical;
        battles=observations.Where(o=>o.Kind==RecordObservationKind.NativeScene&&o.Player==record.Perspective&&o.AfterSequence<=record.LastSequence)
            .GroupBy(o=>o.BattleId,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.OrderBy(o=>o.PresentationMilliseconds)
            .ThenBy(o=>o.AfterSequence).ThenBy(o=>o.ObservedUtc,StringComparer.Ordinal).ThenBy(o=>o.Id,StringComparer.Ordinal).ToArray(),StringComparer.Ordinal);
    }
    internal RecordObservation? At(ReplaySegment span,long sequence,long time)
    {
        if(!battles.TryGetValue(span.BattleId,out var rows))return null;
        int low=0,high=rows.Length;
        while(low<high){int mid=low+(high-low)/2;if(rows[mid].PresentationMilliseconds<=time)low=mid+1;else high=mid;}
        for(int i=low-1;i>=0;i--)
        {
            var o=rows[i];
            if(time-o.PresentationMilliseconds>1000)return null;
            if(o.AfterSequence>sequence)continue;
            if(o.AfterSequence<span.FirstSequence||o.PresentationMilliseconds<span.StartMilliseconds)return null;
            return o;
        }
        return null;
    }
    internal static string[] Gaps(RecordObservation? row,long time)
    {
        if(row==null)return new[]{"该时点没有本视角的原生画面。"};
        var scene=row.Scene;
        if(scene==null||scene.Version!=1||scene.Width<=0||scene.Height<=0||scene.Width>32768||scene.Height>32768||
            scene.HoldMilliseconds<1||scene.HoldMilliseconds>1000)return new[]{"原生画面的格式或尺寸缺失。"};
        if(time<row.PresentationMilliseconds||time-row.PresentationMilliseconds>scene.HoldMilliseconds)return new[]{"距本视角的上一张原画面已超过其有效时间。"};
        if(scene.Gaps.Count>0)return scene.Gaps.ToArray();
        return scene.Pieces.Count is <1 or >1400?new[]{"画面中有效原件数量异常。"}:Array.Empty<string>();
    }
    internal IEnumerable<string> Coverage(VideoRequest request)
    {
        if(Historical!=null)
        {
            try
            {
                LegacyV17.Native.V17NativeResources.CheckBuild(Historical.Document.Header.GameBuildProvenance);
                var state=new LegacyV17.Native.V17FrameState(Historical);
                foreach(long step in request.HistoricalSteps())
                {
                    state.Advance((int)Math.Min(step,Historical.Events.Length));
                    state.RequireBindings();
                }
                return Array.Empty<string>();
            }
            catch(Exception e){return new[]{e.GetBaseException().Message};}
        }
        var timeline=request.Timeline;
        long first=request.First,last=request.Last,start=request.Start,end=request.End;
        var segment=timeline.Segment(first)!;
        var times=new SortedSet<long>{start,end};
        if(battles.TryGetValue(segment.BattleId,out var rows))
        {
            foreach(var o in rows)
            {
                if(o.PresentationMilliseconds>end)break;
                if(o.AfterSequence>last)continue;
                if(o.PresentationMilliseconds>=start)times.Add(o.PresentationMilliseconds);
                var expiry=o.PresentationMilliseconds+Math.Min(1000,Math.Max(0,o.Scene?.HoldMilliseconds??0))+1;
                if(expiry>=start&&expiry<=end)times.Add(expiry);
            }
        }
        var reasons=new HashSet<string>(StringComparer.Ordinal);
        foreach(long time in times)
        {
            long seq=time==start?first:time==end?last:timeline.SequenceAt(time,first,last);
            foreach(string reason in Gaps(At(segment,seq,time),time))reasons.Add(reason);
        }
        return reasons;
    }
}
