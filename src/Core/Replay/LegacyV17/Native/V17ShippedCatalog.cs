using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace Aura.Core.Replay.LegacyV17.Native;

internal static class V17ShippedCatalog
{
    // SHA256 of the original Windows catalog.bin installed with Witch build 25641160.
    private const string CatalogDigest="F3DD718D8220C36D103D5481E01177BB438A88B6D0EE5E7FF05B3D17C11E9252";
    private static IResourceLocator? shipped;

    private static IResourceLocator Read()
    {
        if(shipped!=null)return shipped;
        string file=Path.Combine(Application.streamingAssetsPath,"aa","catalog.bin");
        using var pin=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var sha=SHA256.Create();
        if(!string.Equals(BitConverter.ToString(sha.ComputeHash(pin)).Replace("-",""),CatalogDigest,StringComparison.Ordinal))
            throw new InvalidDataException("当前 Addressables 目录与已核实的原游戏 25641160 不同。");
        var type=typeof(ContentCatalogData);
        var read=type.GetMethod("LoadFromFile",BindingFlags.NonPublic|BindingFlags.Static,null,new[]{typeof(string),typeof(int)},null);
        var create=type.GetMethod("CreateCustomLocator",BindingFlags.NonPublic|BindingFlags.Instance,null,new[]{typeof(string),typeof(string),typeof(int)},null);
        object? data=read?.Invoke(null,new object[]{file,1024});
        return shipped=(data==null?null:create?.Invoke(data,new object?[]{"Aura.Replay.Original25641160",null,100}) as IResourceLocator)
            ??throw new InvalidDataException("无法读取该游戏构建的出厂资源目录。");
    }

    internal static IList<IResourceLocation> Find<T>(string path) where T:UnityEngine.Object
    {
        if(!Read().Locate(path,typeof(T),out var originals)||originals==null||originals.Count==0)return Array.Empty<IResourceLocation>();
        // The same name may have been registered by a mod. Check the actual first/single resolution and every LoadAll location.
        var query=Addressables.LoadResourceLocationsAsync(path,typeof(T));
        try
        {
            var active=query.WaitForCompletion();
            if(active==null||active.Count!=originals.Count||active.Where((item,i)=>!Same(item,originals[i],typeof(T),0)).Any())
                throw new InvalidDataException("当前资源的提供者、包或实际地址与游戏原目录不同："+path);
            return originals;
        }
        finally{if(query.IsValid())Addressables.Release(query);}
    }

    private static bool Same(IResourceLocation actual,IResourceLocation expected,Type requested,int depth)
    {
        if(depth>32||actual.ProviderId!=expected.ProviderId||actual.InternalId!=expected.InternalId||
           actual.ResourceType!=expected.ResourceType||actual.PrimaryKey!=expected.PrimaryKey||
           Addressables.ResourceManager.TransformInternalId(actual)!=expected.InternalId)return false;
        var provider=Addressables.ResourceManager.GetResourceProvider(requested,actual);
        if(provider==null||provider.GetType()!=typeof(BundledAssetProvider)&&provider.GetType()!=typeof(AssetBundleProvider))return false;
        if(provider.GetType()==typeof(AssetBundleProvider))
        {
            string file=expected.InternalId;
            if(Uri.TryCreate(file,UriKind.Absolute,out var uri)){if(!uri.IsFile)return false;file=uri.LocalPath;}
            string folder=Path.GetFullPath(Path.Combine(Application.streamingAssetsPath,"aa"))+Path.DirectorySeparatorChar;
            if(!Path.IsPathRooted(file)||!Path.GetFullPath(file).StartsWith(folder,StringComparison.OrdinalIgnoreCase))return false;
        }
        var left=actual.Dependencies;var right=expected.Dependencies;
        if((left?.Count??0)!=(right?.Count??0))return false;
        if(left!=null)for(int i=0;i<left.Count;i++)
            if(!Same(left[i],right![i],left[i].ResourceType,depth+1))return false;
        return true;
    }
}
