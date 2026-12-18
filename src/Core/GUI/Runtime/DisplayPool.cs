using System;
using System.Collections.Generic;

namespace Aura.Core.GUI;

/// <summary>Owned by one window or gesture. Active objects are owned by the caller, never by this pool.</summary>
internal sealed class DisplayPool<TKey,T> : IDisposable where TKey:notnull where T:class
{
    private readonly Dictionary<TKey,Stack<T>> idle=new();
    private readonly Action<T> release;
    private readonly int capacity;
    private bool closed;
    internal int Count {get;private set;}

    internal DisplayPool(int capacity,Action<T> release)
    {
        if(capacity<0)throw new ArgumentOutOfRangeException(nameof(capacity));
        this.capacity=capacity;
        this.release=release;
    }

    internal T? Rent(TKey key)
    {
        if(closed)throw new ObjectDisposedException(nameof(DisplayPool<TKey,T>));
        if(!idle.TryGetValue(key,out var items))return null;
        var item=items.Pop();
        if(items.Count==0)idle.Remove(key);
        Count--;
        return item;
    }

    // The view must sever the previous binding before it parks a slot.
    internal bool Return(TKey key,T item)
    {
        if(closed||Count>=capacity){release(item);return false;}
        if(!idle.TryGetValue(key,out var items))idle.Add(key,items=new Stack<T>());
        items.Push(item);
        Count++;
        return true;
    }

    public void Dispose()
    {
        if(closed)return;
        closed=true;
        foreach(var list in idle.Values)
            while(list.Count!=0){Count--;release(list.Pop());}
        idle.Clear();
    }
}
