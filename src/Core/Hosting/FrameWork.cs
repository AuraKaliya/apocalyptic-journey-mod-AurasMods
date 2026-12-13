using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Aura.Core.Hosting;

// Only the owner thread mutates this queue. One slice per job per frame, even
// when the job appends work or requests another slice. A cancelled ticket
// stays in FIFO order until observed and cannot cancel a replacement ticket.
internal sealed class FrameQueue
{
    private sealed class Ticket
    {
        internal string Key = "";
        internal Func<bool> Step = null!;
        internal Func<bool>? Live;
        internal int Created;
    }
    private readonly Queue<Ticket> queue = new();
    private readonly Dictionary<string,Ticket> pending = new(StringComparer.Ordinal);
    private readonly Func<long> clock;
    private readonly long budget;
    private readonly Action<string,Exception> failed;
    internal int Count => pending.Count;
    internal bool HasWork => queue.Count!=0;
    internal FrameQueue(long budget, Func<long> clock, Action<string,Exception> failed)
    {
        this.budget = Math.Max(1,budget);
        this.clock = clock;
        this.failed = failed;
    }
    internal bool Add(int frame, string key, Func<bool> step, Func<bool>? live)
    {
        if (pending.ContainsKey(key)) return false;
        var ticket = new Ticket { Key=key, Step=step, Live=live, Created=frame };
        pending.Add(key,ticket);
        queue.Enqueue(ticket);
        return true;
    }
    internal void Cancel(string key) => pending.Remove(key);
    internal void Advance(int frame)
    {
        if (queue.Count==0) return;
        long start=clock();
        int remaining=queue.Count;
        while (remaining-->0 && queue.Count!=0)
        {
            var ticket=queue.Dequeue();
            if (pending.TryGetValue(ticket.Key,out var current) && ticket==current)
            {
                bool done=true;
                try
                {
                    done=ticket.Created!=frame && (ticket.Live?.Invoke()==false || ticket.Step());
                }
                catch(Exception error) { failed(ticket.Key,error); }
                if (pending.TryGetValue(ticket.Key,out current) && ticket==current)
                {
                    if (done) pending.Remove(ticket.Key);
                    else {ticket.Created=frame;queue.Enqueue(ticket);}
                }
            }
            if(clock()-start>=budget) break;
        }
    }
}

// Installed once per selected Core generation. Jobs must yield between
// indivisible Unity operations. Payment and combat ordering stay synchronous.
internal static class FrameWork
{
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
            (key,error)=>Diag.For(sink,"frame.job-failed")?.Write(("job",key),("reason",error.GetBaseException())));
    }
    internal static void Stop()
    {
        queue=null;
        log=null;
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime=null;
    }
    internal static bool Enqueue(string key, Func<bool> step, Func<bool>? live=null)
    {
        if(queue==null)return false;
        if(thread!=Environment.CurrentManagedThreadId)throw new InvalidOperationException("Frame jobs require the host thread.");
        return queue.Add(UnityEngine.Time.frameCount,key,step,live);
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
