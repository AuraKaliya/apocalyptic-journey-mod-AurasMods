using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Presentation.Media;

namespace Aura.Core.GUI;

/// <summary>Bounded extra owners only. A new consumer always goes through the normal source checks.
/// The cache deliberately has no API for retrieving a sprite by its old address.</summary>
internal sealed class ArtworkHistory<TKey,T> : IDisposable where TKey:notnull where T:class
{
    private sealed class Item
    {
        internal readonly TKey Key;
        internal readonly ResourceLease<T> Lease;
        internal readonly long Bytes;
        internal readonly string Target;
        internal Item(TKey key,ResourceLease<T> lease,long bytes,string target)
        {Key=key;Lease=lease;Bytes=bytes;Target=target;}
    }
    private readonly Dictionary<TKey,LinkedListNode<Item>> index=new();
    private readonly LinkedList<Item> recent=new(),adjacent=new();
    private readonly Dictionary<string,ResourceLease<T>> pending=new(StringComparer.Ordinal);
    private readonly HashSet<string> visible=new(StringComparer.Ordinal);
    private readonly long budget;
    private readonly int capacity;
    private bool closed;
    internal long Bytes {get;private set;}
    internal int Count=>index.Count;
    internal int Prefetched=>adjacent.Count;
    internal int Pending=>pending.Count;

    internal ArtworkHistory(int pageCapacity,long budget)
    {
        if(pageCapacity<1||budget<1)throw new ArgumentOutOfRangeException();
        capacity=pageCapacity;
        this.budget=budget;
    }

    // Pin incoming visible items BEFORE the outgoing page occupies the recent list. A pin holds
    // pixels until their replacement request finishes. It is never handed to the new binding.
    internal void Prepare(IEnumerable<string> targets)
    {
        visible.Clear();
        visible.UnionWith(targets);
        foreach(var id in pending.Keys.Where(id=>!visible.Contains(id)).ToArray())Complete(id);
        foreach(var node in index.Values.Where(n=>visible.Contains(n.Value.Target)).ToArray())
        {
            Detach(node);
            Pin(node.Value.Target,node.Value.Lease);
        }
    }
    private void Pin(string id,ResourceLease<T> lease)
    {
        if(!pending.TryAdd(id,lease))lease.Dispose();
    }
    internal void Complete(string id)
    {
        if(pending.Remove(id,out var lease))lease.Dispose();
    }

    // Called only AFTER acquiring a fresh, validated lease for the same underlying texture.
    internal void InUse(TKey key)
    {
        if(index.TryGetValue(key,out var node))Drop(node);
    }

    // Always takes ownership, including when the budget rejects the item.
    internal void Retain(string target,TKey key,ResourceLease<T> lease,long bytes,bool speculative=false)
    {
        if(!closed&&!speculative&&visible.Contains(target)){Pin(target,lease);return;}
        if(closed||!lease.Active||bytes<=0||bytes>budget){lease.Dispose();return;}
        if(index.TryGetValue(key,out var old))
        {
            // Speculation must never displace a recently viewed item.
            if(speculative&&old.Value.Lease.Active){lease.Dispose();return;}
            Drop(old);
        }
        var destination=speculative?adjacent:recent;
        if(speculative&&Bytes>budget-bytes){lease.Dispose();return;}
        while(destination.Count>=capacity)Drop(destination.First!);
        while(Bytes>budget-bytes)Drop(adjacent.First??recent.First!);
        index.Add(key,destination.AddLast(new Item(key,lease,bytes,target)));
        Bytes+=bytes;
    }

    private void Detach(LinkedListNode<Item> node)
    {
        var item=node.Value;
        node.List!.Remove(node);
        index.Remove(item.Key);
        Bytes-=item.Bytes;
    }
    private void Drop(LinkedListNode<Item> node){Detach(node);node.Value.Lease.Dispose();}

    internal void CancelPrediction()
    {
        while(adjacent.First!=null)Drop(adjacent.First);
    }

    public void Dispose()
    {
        closed=true;
        visible.Clear();
        foreach(var lease in pending.Values)lease.Dispose();
        pending.Clear();
        CancelPrediction();
        while(recent.First!=null)Drop(recent.First);
    }
}
