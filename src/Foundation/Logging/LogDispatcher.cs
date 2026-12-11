using System;
using System.Collections.Generic;
using System.Threading;

namespace Aura.Foundation.Logging;

/// <summary>Ordered, non-blocking producer. The consumer owns serialization, IO and retries.</summary>
public sealed class LogDispatcher<T>
{
    private readonly object gate = new();
    private readonly LinkedList<(long Id, int Priority, T Value)> queue = new();
    private readonly Action<T[], LogLoss> consume;
    private readonly Action<Exception> fault;
    private readonly Thread worker;
    private readonly Action? completed;
    private bool stopping;
    private int interval = 1000;
    private LogLoss loss;

    public LogDispatcher(Action<T[], LogLoss> consume, Action<Exception> fault, Action? completed = null)
    {
        this.completed = completed;
        this.consume = consume;
        this.fault = fault;
        worker = new Thread(Drain) { IsBackground = true, Name = "Aura.Diagnostics" };
        worker.Start();
    }

    public int Pending { get { lock (gate) return queue.Count; } }

    public void Offer(long id, int priority, T value, int capacity, int intervalMs)
    {
        lock (gate)
        {
            if (stopping) return;
            interval = Math.Max(1, intervalMs);
            int limit = Math.Max(8, capacity);
            // Reserve the last eighth for errors. Discard detail before important results.
            if (priority < 2) limit -= limit / 8;
            while (queue.Count >= limit)
            {
                if (priority == 0) { loss = loss.Add(id); return; }
                var victim = queue.First;
                while (victim != null && victim.Value.Priority >= priority) victim = victim.Next;
                if (victim == null) { loss = loss.Add(id); return; }
                loss = loss.Add(victim.Value.Id);
                queue.Remove(victim);
            }
            queue.AddLast((id, priority, value));
            if (queue.Count == 1 || queue.Count >= 64 || priority >= 2) Monitor.Pulse(gate);
        }
    }

    public bool Close(int timeoutMs)
    {
        lock (gate) { stopping = true; Monitor.PulseAll(gate); }
        return Thread.CurrentThread != worker && worker.Join(timeoutMs);
    }

    private void Drain()
    {
        try { ConsumePending(); }
        finally { try { completed?.Invoke(); } catch (Exception ex) { try { fault(ex); } catch { } } }
    }

    private void ConsumePending()
    {
        while (true)
        {
            T[] batch;
            LogLoss missing;
            lock (gate)
            {
                while (!stopping && queue.Count == 0) Monitor.Wait(gate);
                if (queue.Count == 0 && stopping) return;
                if (!stopping && queue.Count < 64 && queue.Last!.Value.Priority < 2) Monitor.Wait(gate, interval);
                batch = new T[Math.Min(queue.Count, 256)];
                for (int i = 0; i < batch.Length; i++)
                {
                    batch[i] = queue.First!.Value.Value;
                    queue.RemoveFirst();
                }
                missing = loss;
                loss = default;
            }
            try { consume(batch, missing); }
            catch (Exception ex) { try { fault(ex); } catch { /* Never feed a failed sink back into itself. */ } }
        }
    }
}

public readonly struct LogLoss
{
    public readonly long First, Last, Count;
    private LogLoss(long first, long last, long count) { First = first; Last = last; Count = count; }
    internal LogLoss Add(long id) => new(Count == 0 ? id : Math.Min(First, id), Math.Max(Last, id), Count + 1);
}
