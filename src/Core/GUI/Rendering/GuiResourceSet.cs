using System;
using System.Collections.Generic;
using Aura.Core.Presentation.Media;

namespace Aura.Core.GUI;

/// <summary>Holds the leases for one mounted surface. The shared pool owns the assets.</summary>
internal sealed class GuiResourceSet<TKey,T> : IDisposable where TKey:notnull where T:class
{
    private readonly Dictionary<TKey,ResourceLease<T>> items=new();
    private HashSet<TKey>? previous;
    private bool closed;

    internal T? Get(TKey key,Func<TKey,ResourceLease<T>?> load)
    {
        if(closed)return null;
        previous?.Remove(key);
        if(items.TryGetValue(key,out var lease)&&lease.Active)return lease.Value;
        return Replace(key,load(key));
    }

    // Acquire before replacing. Rebinding the same sprite must not briefly drop its last user.
    internal T? Replace(TKey key,ResourceLease<T>? next)
    {
        if(closed){next?.Dispose();return null;}
        previous?.Remove(key);
        if(items.Remove(key,out var old)&&!ReferenceEquals(old,next))old.Dispose();
        if(next==null)return null;
        if(!next.Active){next.Dispose();return null;}
        items[key]=next;
        return next.Value;
    }
    internal void Remove(TKey key)
    {
        if(items.Remove(key,out var old))old.Dispose();
    }
    // A newly painted page can keep a subset of the previous page's sprites.
    internal void Rebind(Action paint)
    {
        if(closed)return;
        if(previous!=null)throw new InvalidOperationException("Nested resource refresh.");
        var unused=previous=new HashSet<TKey>(items.Keys);
        try{paint();}
        catch{Clear();throw;}
        finally{previous=null;}
        foreach(var key in unused)Remove(key);
    }
    internal void Clear()
    {
        foreach(var item in items.Values)item.Dispose();
        items.Clear();
    }
    public void Dispose(){closed=true;Clear();}
}
