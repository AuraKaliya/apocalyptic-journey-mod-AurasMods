using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Records;

namespace Aura.Core.Replay;

internal sealed class ReplaySceneTrack
{
    private readonly Dictionary<string,RecordObservation[]> battles;
    private readonly HashSet<string> basic;
    internal bool Basic(string id)=>basic.Contains(id);
    internal const string BasicReason="本场采用基础记录，仅提供战况摘要。";
    internal readonly Func<string,byte[]> Read;
    internal LegacyV17.V17Timeline? Historical {get;}
    internal StructuredTrack? Structured {get;}

    internal ReplaySceneTrack(RecordInfo record,IEnumerable<RecordObservation> observations,Func<string,byte[]> read,LegacyV17.V17Timeline? historical=null,StructuredTrack? structured=null)
    {
        Read=read;Historical=historical;Structured=structured;
        basic=new HashSet<string>(observations.Where(o=>o.Kind==RecordObservationKind.RecordingPolicy&&o.Source=="Basic"&&
            o.Player==record.Perspective&&o.AfterSequence<=record.LastSequence).Select(o=>o.BattleId),StringComparer.Ordinal);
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
        if(scene==null||scene.Version is not (1 or 2)||scene.Width<=0||scene.Height<=0||scene.Width>32768||scene.Height>32768||
            scene.HoldMilliseconds<1||scene.HoldMilliseconds>1000)return new[]{"原生画面的格式或尺寸缺失。"};
        if(time<row.PresentationMilliseconds||time-row.PresentationMilliseconds>scene.HoldMilliseconds)return new[]{"距本视角的上一张原画面已超过其有效时间。"};
        if(scene.Gaps.Count>0)return scene.Gaps.ToArray();
        if(scene.Version==2 && (scene.CameraColor?.Length!=64 || scene.Pieces.Any(p=>p.Texture!=scene.CameraColor)))
            return new[]{"原生战斗相机的画面与物件索引不一致。"};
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
        if(Basic(segment.BattleId))return new[]{BasicReason};
        if(Structured?.Has(segment.BattleId)==true)return Structured.Coverage(segment,first,last,start,end);
        var times=new SortedSet<long>{start,end};
        // The first frame is pinned to its requested step. A newer observation at
        // that same timestamp can be visible on the next tick, even without a new sample.
        if(start<end)times.Add(start+1);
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
        // Two distinct endpoint steps can share the same clock. Position() still emits both.
        if(start==end&&first!=last)
            foreach(string reason in Gaps(At(segment,last,end),end))reasons.Add(reason);
        return reasons;
    }
}
