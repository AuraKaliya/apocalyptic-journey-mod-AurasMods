using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Foundation.Storage;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

internal sealed class EffectBundleLibrary:IDisposable
{
    private sealed class Entry {internal AssetBundle Bundle=null!;internal int Users;}
    private readonly Dictionary<string,Entry> entries=new(StringComparer.Ordinal);
    internal static byte[] Read(string path,string digest)
    {
        byte[] data=File.ReadAllBytes(path);
        if(AtomicFileStore.Digest(data)!=digest)throw new InvalidDataException("已发布的表现资源摘要不符。");
        return data;
    }
    internal (AssetBundle Bundle,Action Release) Open(string path,string digest)
    {
        if(!entries.TryGetValue(digest,out var entry))
        {
            var bundle=AssetBundle.LoadFromMemory(Read(path,digest));
            if(bundle==null)throw new InvalidDataException("Unity 无法载入原表现资源包。");
            entries[digest]=entry=new Entry{Bundle=bundle};
        }
        entry.Users++;bool open=true;
        return (entry.Bundle,()=>{
            if(!open)return;open=false;
            if(--entry.Users==0&&entries.Remove(digest))entry.Bundle.Unload(true);
        });
    }
    public void Dispose(){foreach(var e in entries.Values)e.Bundle.Unload(true);entries.Clear();}
}

internal sealed class NativeOrbitMaterials:IDisposable
{
    private readonly Material[] layers=new Material[4];
    private readonly List<Texture2D> textures=new();
    private readonly CharacterOrbitDefinition spec;
    private Action? release;
    internal readonly int Time,Intensity,Layer;
    internal NativeOrbitMaterials(MediaService media,ScopeRef scope,CharacterOrbitDefinition definition,EffectBundleLibrary library)
    {
        spec=definition;
        Time=Shader.PropertyToID(spec.Bindings[2]);Intensity=Shader.PropertyToID(spec.Bindings[3]);Layer=Shader.PropertyToID(spec.Bindings[4]);
        try
        {
            var held=library.Open(media.OrbitFile(scope,spec.Bundle,ResourceKind.Other),spec.Bundle.Sha256);release=held.Release;
            var names=held.Bundle.GetAllAssetNames();
            for(int i=0;i<4;i++)
            {
                var layer=spec.Layers[i];
                string material=layer.Material;
                string[] matched=names.Where(s=>string.Equals(s,material,StringComparison.OrdinalIgnoreCase)||
                    !material.Contains('/')&&s.EndsWith(".mat",StringComparison.OrdinalIgnoreCase)&&
                    string.Equals(Path.GetFileNameWithoutExtension(s),material,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(matched.Length!=1)throw new InvalidDataException("无法唯一定位轨道原材质 "+material);
                var original=held.Bundle.LoadAsset<Material>(matched[0]);
                if(original==null||original.shader==null||!original.shader.isSupported||original.shader.name!=spec.Shader||
                    original.passCount<1||!spec.Bindings.Concat(layer.Floats.Keys).Concat(layer.Colors.Keys).All(original.HasProperty))
                    throw new InvalidDataException("角色轨道原材质未提供完整的声明属性。");
                layers[i]=original;
            }
            foreach(var reference in new[]{spec.Mask,spec.Noise})
            {
                var data=EffectBundleLibrary.Read(media.OrbitFile(scope,reference,ResourceKind.Image),reference.Sha256);
                var image=new Texture2D(2,2,TextureFormat.RGBA32,false);textures.Add(image);
                if(!image.LoadImage(data,true)||image.width<1||image.height<1)throw new InvalidDataException("无法解码轨道贴图。");
                image.filterMode=FilterMode.Bilinear;image.wrapMode=TextureWrapMode.Repeat;
            }
        }
        catch{Dispose();throw;}
    }
    internal Material Clone(bool front,bool core)
    {
        int n=(core?0:2)+(front?1:0);var definition=spec.Layers[n];
        var copy=new Material(layers[n]){hideFlags=HideFlags.HideAndDontSave};
        foreach(var pair in definition.Floats)copy.SetFloat(pair.Key,pair.Value);
        foreach(var pair in definition.Colors){ColorUtility.TryParseHtmlString(pair.Value,out var color);copy.SetColor(pair.Key,color);}
        copy.SetTexture(spec.Bindings[0],textures[0]);copy.SetTexture(spec.Bindings[1],textures[1]);
        copy.SetFloat(spec.Bindings[4],front?1f:-1f);copy.SetFloat(spec.Bindings[5],core?1f:0f);
        return copy;
    }
    internal static void DestroyAll(IEnumerable<Material?> materials){foreach(var m in materials)if(m!=null)Object.Destroy(m);}
    public void Dispose(){foreach(var t in textures)if(t!=null)Object.Destroy(t);textures.Clear();release?.Invoke();release=null;}
}
