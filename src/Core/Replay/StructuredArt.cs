using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Content.Catalog;
using UnityEngine;

namespace Aura.Core.Replay;

// Active only while drawing a structured take. Historical documents keep their original asset restrictions.
internal sealed class StructuredArt : IDisposable
{
    [ThreadStatic] internal static StructuredArt? Active;
    private readonly ContentCatalog? content;
    private readonly IReadOnlyDictionary<string,PublishedSprite[]> references;
    private readonly Dictionary<string,Sprite[]> cache=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<UnityEngine.Object> owned=new();
    internal StructuredArt(ContentCatalog? content,IReadOnlyDictionary<string,PublishedSprite[]> references)
    {this.content=content;this.references=references;}
    internal Sprite[] Resolve(string request)
    {
        if(cache.TryGetValue(request,out var existing))return existing;
        if(content==null||!references.TryGetValue(request,out var images)||images.Length is <1 or >2048)
            throw new InvalidDataException("这场战斗没有可核对的发布图像 "+request);
        var sprites=new List<Sprite>();
        foreach(var entry in images)
        {
            var bytes=content.ReadPublishedSprite(request,entry);
            var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
            owned.Add(texture);
            if(!texture.LoadImage(bytes,true))throw new InvalidDataException("发布图像无法解码 "+entry.File);
            var sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.5f),100f);
            owned.Add(sprite);sprite.name=Path.GetFileNameWithoutExtension(entry.File);
            sprites.Add(sprite);
        }
        return cache[request]=sprites.ToArray();
    }
    public void Dispose()
    {
        for(int i=owned.Count-1;i>=0;i--)if(owned[i]!=null)UnityEngine.Object.Destroy(owned[i]);
        owned.Clear();cache.Clear();
    }
}
