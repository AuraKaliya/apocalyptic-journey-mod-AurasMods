using System;
using System.Collections.Generic;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

namespace Aura.Core.Replay.Native;

// Addressable handles are owned by this replay world or by a single audio decode.
internal sealed class ReplayNativeAssets:IDisposable
{
    [ThreadStatic] private static ReplayNativeAssets? current;
    private readonly Dictionary<(Type Type,string Key,bool All),UnityEngine.Object[]> assets=new();
    private readonly List<AsyncOperationHandle> handles=new();
    private readonly Action<string>? log;
    internal ReplayNativeAssets(Action<string>? log){this.log=log;}

    private sealed class Scope:IDisposable
    {
        private readonly ReplayNativeAssets? previous;
        internal Scope(ReplayNativeAssets next){previous=current;current=next;}
        public void Dispose(){current=previous;}
    }
    internal IDisposable Enter()=>new Scope(this);
    internal static T[] Get<T>(string key,bool all) where T:UnityEngine.Object
        =>(current??throw new InvalidOperationException("原资源没有所属的回放或音轨。")).Read<T>(key,all);

    private T[] Read<T>(string key,bool all) where T:UnityEngine.Object
    {
        var id=(typeof(T),key,all);
        if(assets.TryGetValue(id,out var held))
        {
            Diag.Owner(log)?.Measure("replay.asset.hit",1,0);
            return (T[])held;
        }
        using var cold=Diag.Time(log,"replay.asset.miss");
        var original=ReplayShippedCatalog.Find<T>(key,log);
        int count=all?original.Count:Math.Min(original.Count,1);
        var result=new T[count];
        int mark=handles.Count;
        try
        {
            for(int i=0;i<count;i++)
            {
                // Resolve the catalog's exact location, outside ResourceLoader's shared name cache.
                var operation=Addressables.ResourceManager.ProvideResource<T>(original[i]);
                handles.Add(operation);
                using(Diag.Time(log,"replay.asset.wait"))result[i]=operation.WaitForCompletion();
                if(operation.Status!=AsyncOperationStatus.Succeeded||result[i]==null)
                    throw new InvalidOperationException("原资源未能读取 "+key,operation.OperationException);
            }
            if(count!=0)assets.Add(id,result);
            return result;
        }
        catch{ReleaseFrom(mark);throw;}
    }
    private void ReleaseFrom(int index)
    {
        for(int i=handles.Count-1;i>=index;i--)
        {
            var handle=handles[i];handles.RemoveAt(i);
            if(handle.IsValid())Addressables.Release(handle);
        }
    }
    public void Dispose(){assets.Clear();ReleaseFrom(0);}
}
