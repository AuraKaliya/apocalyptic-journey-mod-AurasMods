using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Aura.Core.Hosting;

// The host thread owns all lanes. All priorities spend the same per-frame budget.
internal enum FramePriority { Interaction, Visible, Opening, Prefetch, Idle }

internal sealed class FrameQueue
{
    private sealed class Ticket
    {
        internal string Key = "";
        internal Func<bool> Step = null!;
        internal Func<bool>? Live;
        internal int Created;
        internal long Queued;
        internal FramePriority Priority;
    }

    private readonly LinkedList<Ticket>[] lanes={new(),new(),new(),new(),new()};
    private readonly Dictionary<string,LinkedListNode<Ticket>> pending=new(StringComparer.Ordinal);
    private readonly Func<long> clock;
    private readonly long budget;
    private readonly Action<string,Exception> failed;
    private readonly Action<string,long>? overrun;
    private int? lastFrame;
    private bool promotedLast;
    internal const int PromotionAge=8;
    internal Action<FramePriority,long,bool>? WaitMeasured;
    internal int Count=>pending.Count;
    internal bool HasWork=>Count!=0;

    internal FrameQueue(long budget,Func<long> clock,Action<string,Exception> failed,Action<string,long>? overrun=null)
    {
        this.budget=Math.Max(1,budget);
        this.clock=clock;
        this.failed=failed;
        this.overrun=overrun;
    }

    internal bool Add(int frame,string key,Func<bool> step,Func<bool>? live,FramePriority priority=FramePriority.Opening)
    {
        if(pending.ContainsKey(key))return false;
        var node=lanes[(int)priority].AddLast(new Ticket{Key=key,Step=step,Live=live,Created=frame,Queued=clock(),Priority=priority});
        pending.Add(key,node);
        return true;
    }

    internal void Cancel(string key)
    {
        if(!pending.Remove(key,out var node)||node.List==null)return;
        node.List.Remove(node);
        WaitMeasured?.Invoke(node.Value.Priority,clock()-node.Value.Queued,true);
    }

    internal void Clear()
    {
        foreach(var lane in lanes)lane.Clear();
        pending.Clear();
        promotedLast=false;
    }

    // Reserve at most one step on alternate frames for an overdue visible or
    // opening job. A flood of those jobs must not starve direct interaction.
    private int DueLane(int frame)
    {
        if(promotedLast)return -1;
        int selected=-1,age=PromotionAge-1;
        for(int i=(int)FramePriority.Visible;i<=(int)FramePriority.Opening;i++)
        {
            if(lanes[i].First is not {} first)continue;
            int waited=unchecked(frame-first.Value.Created);
            if(waited>age){selected=i;age=waited;}
        }
        return selected;
    }

    internal void Advance(int frame)
    {
        if(!HasWork||lastFrame==frame)return;
        lastFrame=frame;
        long start=clock(),before=start;
        int due=DueLane(frame);
        promotedLast=due>=0;
        for(int pass=due>=0?-1:0;pass<lanes.Length;pass++)
        {
            var lane=lanes[pass<0?due:pass];
            // New and yielded tickets go to the tail. They cannot run again in this frame.
            while(lane.First is {} node&&node.Value.Created!=frame)
            {
                lane.RemoveFirst();
                var ticket=node.Value;
                bool done=true;
                try
                {
                    bool cancelled=ticket.Live?.Invoke()==false;
                    WaitMeasured?.Invoke(ticket.Priority,before-ticket.Queued,cancelled);
                    done=cancelled||ticket.Step();
                }
                catch(Exception error){ failed(ticket.Key,error); }
                // A step may cancel itself and replace its key, or close the whole generation.
                if(pending.TryGetValue(ticket.Key,out var current)&&ReferenceEquals(current,node))
                {
                    if(done)pending.Remove(ticket.Key);
                    else {ticket.Created=frame;ticket.Queued=clock();lane.AddLast(node);}
                }
                long now=clock();
                if(now-before>budget)overrun?.Invoke(ticket.Key,now-before);
                if(now-start>=budget)return;
                before=now;
                if(pass<0)break;
            }
        }
    }
}

// Installed once per selected Core generation. Jobs must yield between
// indivisible Unity operations. Payment and combat ordering stay synchronous.
internal static class FrameWork
{
    private static readonly string[] WaitMetrics={"frame.wait.interaction","frame.wait.visible","frame.wait.opening","frame.wait.prefetch","frame.wait.idle"};
    private static FrameQueue? queue;
    private static Action<string>? log;
    private static CancellationTokenSource? lifetime;
    private static int thread;
    private static readonly SemaphoreSlim readers = new(2,2);
    internal static bool Running => queue!=null;
    internal static void Start(Action<string> sink)
    {
        Stop();
        thread=Environment.CurrentManagedThreadId;
        lifetime=new CancellationTokenSource();
        log=sink;
        queue=new FrameQueue(Stopwatch.Frequency/500, Stopwatch.GetTimestamp,
            (key,error)=>Diag.For(sink,"frame.job-failed")?.Write(("job",key),("reason",error.GetBaseException())),
            (key,ticks)=>{
                double ms=ticks*1000d/Stopwatch.Frequency;
                Diag.Owner(sink)?.Measure("frame.overrun",1,ms);
                Diag.For(sink,"frame.job-overrun")?.Write(("job",key),("elapsedMs",ms));
            });
        queue.WaitMeasured=(priority,ticks,cancelled)=>
            Diag.Owner(sink)?.Measure(cancelled?"frame.cancelled":WaitMetrics[(int)priority],1,
                Math.Max(0,ticks)*1000d/Stopwatch.Frequency);
    }
    internal static void Stop()
    {
        queue?.Clear();
        queue=null;
        log=null;
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime=null;
    }
    internal static bool Enqueue(string key, Func<bool> step, Func<bool>? live=null,FramePriority priority=FramePriority.Opening)
    {
        if(queue==null)return false;
        if(thread!=Environment.CurrentManagedThreadId)throw new InvalidOperationException("Frame jobs require the host thread.");
        return queue.Add(UnityEngine.Time.frameCount,key,step,live,priority);
    }
    internal static void Cancel(string key)=>queue?.Cancel(key);
    internal static void Pump()
    {
        if(queue==null||!queue.HasWork)return;
        long begin=Stopwatch.GetTimestamp();
        queue.Advance(UnityEngine.Time.frameCount);
        if(log!=null)Diag.Owner(log)?.Measure("frame.jobs",1,Elapsed(begin));
    }
    internal static double Elapsed(long begin)=>(Stopwatch.GetTimestamp()-begin)*1000d/Stopwatch.Frequency;

    // Only captured immutable inputs may be accessed from the worker.
    internal static async Task<T> Read<T>(Func<CancellationToken,T> work,CancellationToken cancelled)
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(cancelled,lifetime?.Token??default);
        var token=linked.Token;
        await readers.WaitAsync(token).ConfigureAwait(false);
        try { return await Task.Run(()=>work(token),token).ConfigureAwait(false); }
        finally { readers.Release(); }
    }
}
