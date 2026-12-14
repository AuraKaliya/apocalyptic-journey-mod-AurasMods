using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Presentation.Media;

/// <summary>A consumer owns one release. Disposing a projection also gives back its source.</summary>
internal sealed class ResourceLease<T> : IDisposable where T:class
{
    private Action? release;
    private Func<bool>? live;
    private T? value;

    internal ResourceLease(T value,Action release,Func<bool> live)
    {
        this.value=value;
        this.release=release;
        this.live=live;
    }

    internal bool Active=>release!=null&&live!();
    internal T Value=>Active?value!:throw new ObjectDisposedException(nameof(ResourceLease<T>));

    internal ResourceLease<U> Select<U>(Func<T,U> use) where U:class
    {
        try { return new ResourceLease<U>(use(Value),Dispose,()=>Active); }
        catch { Dispose();throw; }
    }

    public void Dispose()
    {
        var action=release;
        release=null;live=null;value=null;
        action?.Invoke();
    }
}

/// <summary>One instance per runtime. Unity consumers acquire and release on the host thread.
/// A retired entry can outlive a replacement until the last existing user returns it.</summary>
internal sealed class ResourceLeases<TKey,T> : IDisposable where TKey:notnull where T:class,IDisposable
{
    private sealed class Entry
    {
        internal readonly TKey Key;
        internal T? Value;
        internal int Users;
        internal Entry(TKey key)=>Key=key;
    }

    private readonly Dictionary<TKey,Entry> current=new();
    private readonly HashSet<Entry> held=new();
    private readonly Action<Exception> report;
    private bool closed;

    internal ResourceLeases(Action<Exception> report)=>this.report=report;
    internal int Held=>held.Count;
    internal bool Contains(TKey key,Func<T,bool>? usable=null)=>current.TryGetValue(key,out var entry)&&
        entry.Value!=null&&(usable==null||usable(entry.Value));

    internal ResourceLease<T> Acquire(TKey key,Func<T> create,Func<T,bool>? usable=null)
    {
        if(closed)throw new ObjectDisposedException(nameof(ResourceLeases<TKey,T>));
        if(current.TryGetValue(key,out var entry))
        {
            if(entry.Value==null)throw new InvalidOperationException("Recursive resource load.");
            if(usable==null||usable(entry.Value))return Hold(entry);
            current.Remove(key);
        }
        entry=new Entry(key);
        current.Add(key,entry);
        try
        {
            var value=create()??throw new InvalidOperationException("Missing resource.");
            if(closed){value.Dispose();throw new ObjectDisposedException(nameof(ResourceLeases<TKey,T>));}
            entry.Value=value;
            held.Add(entry);
            return Hold(entry);
        }
        catch
        {
            current.Remove(key);
            throw;
        }
    }

    private ResourceLease<T> Hold(Entry entry)
    {
        entry.Users++;
        return new ResourceLease<T>(entry.Value!,()=>{if(--entry.Users==0)Drop(entry);},()=>entry.Value!=null);
    }

    private void Drop(Entry entry)
    {
        if(!held.Remove(entry))return;
        if(current.TryGetValue(entry.Key,out var selected)&&ReferenceEquals(entry,selected))current.Remove(entry.Key);
        var value=entry.Value;
        entry.Value=null;
        try { value?.Dispose(); }
        catch(Exception ex) { report(ex); }
    }

    public void Dispose()
    {
        if(closed)return;
        closed=true;
        current.Clear();
        foreach(var entry in held.ToArray())Drop(entry);
    }
}
