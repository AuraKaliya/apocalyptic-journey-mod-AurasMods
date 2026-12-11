using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace Aura.Core.Records;

// One battle on the host thread. No samples, strings or logging on the default recording path.
internal sealed class RecordPerformance
{
    [ThreadStatic] private static RecordPerformance? current;
    internal static RecordPerformance? Active=>current;
    private readonly Dictionary<string,(long Count,long Ticks,long Bytes)> totals=new(StringComparer.Ordinal);
    private readonly int[] frames=new int[1001];
    private readonly int gc0=GC.CollectionCount(0),gc1=GC.CollectionCount(1),gc2=GC.CollectionCount(2);
    private readonly long memory=GC.GetTotalMemory(false);
    private readonly long allocated=Allocated();
    private static long Allocated()
    {
        try{return GC.GetAllocatedBytesForCurrentThread();}
        catch(NotSupportedException){return -1;}
    }
    private long frameCount,previous,elapsed,peak;
    private int backlog;
    internal RecordPerformance(){current=this;}
    internal void Count(string name,long size=0)
    {
        totals.TryGetValue(name,out var entry);
        totals[name]=(entry.Count+1,entry.Ticks,entry.Bytes+size);
    }
    internal void Measured(string name,long start,long size=0)
    {
        totals.TryGetValue(name,out var entry);
        totals[name]=(entry.Count+1,entry.Ticks+Stopwatch.GetTimestamp()-start,entry.Bytes+size);
    }
    internal void Frame(RecordJournal? journal)
    {
        long now=Stopwatch.GetTimestamp();
        if(previous!=0)
        {
            long time=now-previous;
            frames[Math.Min(1000,(time*1000+Stopwatch.Frequency-1)/Stopwatch.Frequency)]++;
            elapsed+=time;peak=Math.Max(peak,time);frameCount++;
        }
        previous=now;backlog=Math.Max(backlog,journal?.Backlog??0);
    }
    private int Percentile(int percent)
    {
        long sum=0;
        for(int i=0;i<frames.Length;i++){sum+=frames[i];if(sum*100>=frameCount*percent)return i;}
        return frames.Length-1;
    }
    private static string Ms(long ticks,long n=1)=>(ticks*1000d/Stopwatch.Frequency/Math.Max(1,n)).ToString("0.00",CultureInfo.InvariantCulture);
    internal void Finish(Action<string> log,string battle,RecordJournal? journal)
    {
        if(current==this)current=null;
        Diag.For(log,"records.performance")?.Write(
            ("battle",battle), ("frames",frameCount), ("meanMs",elapsed*1000d/Stopwatch.Frequency/Math.Max(1,frameCount)),
            ("p95Ms",Percentile(95)), ("p99Ms",Percentile(99)), ("maxMs",peak*1000d/Stopwatch.Frequency),
            ("maxBacklog",backlog), ("allocatedOnMain",allocated<0?-1:Allocated()-allocated),
            ("heapDelta",GC.GetTotalMemory(false)-memory), ("gc0",GC.CollectionCount(0)-gc0),
            ("gc1",GC.CollectionCount(1)-gc1), ("gc2",GC.CollectionCount(2)-gc2),
            ("metrics",string.Join(",",totals.Select(x=>x.Key+"="+x.Value.Count+"/"+Ms(x.Value.Ticks)+"/"+x.Value.Bytes))),
            ("writerSession",journal?.Metrics));
    }
}
