#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Aura.Foundation.Storage;

/// <summary>One FIFO consumer. Producer never waits for I/O. A ticket is complete only after its
/// batch callback has returned. The caller owns persistence errors and any retry policy.</summary>
public sealed class OrderedBatchQueue<T> : IDisposable
{
    private readonly object gate=new();
    private readonly Queue<T> pending=new();
    private readonly int capacity,maximum,delay;
    private readonly Action<T[]> write;
    private readonly Action<T[],Exception> failed;
    private readonly Thread worker;
    private long accepted,completed,flushThrough,firstTick;
    private bool stopping;
    public int Backlog { get {lock(gate)return (int)(accepted-completed);} }
    public long Completed { get {lock(gate)return completed;} }
    public OrderedBatchQueue(int capacity,int maximum,int delayMilliseconds,Action<T[]> write,Action<T[],Exception> failed)
    {
        if(maximum<1||capacity<maximum||delayMilliseconds<1)throw new ArgumentOutOfRangeException();
        this.capacity=capacity;this.maximum=maximum;delay=delayMilliseconds;
        this.write=write??throw new ArgumentNullException(nameof(write));
        this.failed=failed??throw new ArgumentNullException(nameof(failed));
        worker=new Thread(Consume){IsBackground=true,Name="Aura ordered storage"};
        worker.Start();
    }
    public bool TrySubmit(T value,out long ticket)
    {
        lock(gate)
        {
            ticket=0;
            if(stopping||accepted-completed>=capacity)return false;
            if(pending.Count==0)firstTick=Stopwatch.GetTimestamp();
            pending.Enqueue(value);ticket=++accepted;
            if(pending.Count==1||pending.Count==maximum)Monitor.PulseAll(gate);
            return true;
        }
    }
    public void RequestFlush()
    {
        lock(gate){flushThrough=accepted;Monitor.PulseAll(gate);}
    }
    public bool WaitFor(long ticket,int timeoutMilliseconds)
    {
        var timer=Stopwatch.StartNew();
        lock(gate)
        {
            if(ticket>accepted||ticket<0)throw new ArgumentOutOfRangeException(nameof(ticket));
            flushThrough=Math.Max(flushThrough,ticket);Monitor.PulseAll(gate);
            while(completed<ticket)
            {
                long time=timeoutMilliseconds-timer.ElapsedMilliseconds;
                if(time<=0)return false;
                Monitor.Wait(gate,(int)time);
            }
            return true;
        }
    }
    private void Consume()
    {
        while(true)
        {
            T[] values;
            lock(gate)
            {
                while(pending.Count==0&&!stopping)Monitor.Wait(gate);
                if(pending.Count==0)return;
                while(!stopping&&pending.Count<maximum&&flushThrough<=completed)
                {
                    long left=delay-(Stopwatch.GetTimestamp()-firstTick)*1000/Stopwatch.Frequency;
                    if(left<=0)break;
                    Monitor.Wait(gate,(int)left);
                }
                values=new T[Math.Min(maximum,pending.Count)];
                for(int i=0;i<values.Length;i++)values[i]=pending.Dequeue();
            }
            try{write(values);}
            catch(Exception e){failed(values,e);}
            lock(gate){completed+=values.Length;Monitor.PulseAll(gate);}
        }
    }
    public void Dispose()
    {
        lock(gate){stopping=true;Monitor.PulseAll(gate);}
        if(!worker.Join(5000))throw new TimeoutException("Waiting for ordered storage to finish.");
    }
}
