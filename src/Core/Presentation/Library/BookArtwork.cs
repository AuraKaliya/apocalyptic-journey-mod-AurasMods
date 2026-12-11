using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Library;

/// <summary>One open book borrows dictionary and idle sprites. Only published icon textures are owned here.</summary>
internal sealed class BookArtwork : IDisposable
{
    private readonly Dictionary<string,Sprite?> icons=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Sprite?> portraits=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Sprite?> borrowed=new(StringComparer.Ordinal);
    private string? lastActor;
    private Sprite[] lastFrames=Array.Empty<Sprite>();
    private readonly Func<string,string?> resolve;
    private readonly Action<string> log;
    internal BookArtwork(Func<string,string?> resolve,Action<string> log){this.resolve=resolve;this.log=log;}

    internal Sprite? Icon(string? key)
    {
        if(string.IsNullOrEmpty(key))return null;
        if(borrowed.TryGetValue(key!,out var native))return native;
        if(icons.TryGetValue(key!,out var existing))return existing;
        Texture2D? texture=null;
        try
        {
            var path=resolve(key!);
            if(path!=null && GameMedia.TryResolveAddress(path,out var kind,out var address) && kind==ResourceKind.Image)
                return borrowed[key!]=ResourceLoader.Load<Sprite>(address);
            if(path!=null && File.Exists(path))
            {
                texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                if(!texture.LoadImage(File.ReadAllBytes(path),true))throw new InvalidDataException("Invalid icon");
                texture.wrapMode=TextureWrapMode.Clamp;
                return icons[key!]=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
            }
        }
        catch(Exception ex){Diag.For(log, "gui.library.icon-unavailable")?.Write(("id", key), ("reason", ex.GetBaseException()));}
        if(texture!=null)Object.Destroy(texture);
        return icons[key!]=null;
    }
    private Sprite[] Frames(string? id,string folder)
    {
        if(string.IsNullOrEmpty(id))return Array.Empty<Sprite>();
        try
        {
            var game=GameConfigManager.Instance;
            if(game!=null && game.DataConfigCache.TryGetValue(id!,out var row) && row?.data!=null &&
                row.data.TryGetValue("Animation",out var path) && !string.IsNullOrWhiteSpace(path))
                return ResourceLoader.LoadAll<Sprite>(path.TrimEnd('/')+"/"+folder)??Array.Empty<Sprite>();
        }
        catch(Exception ex){Diag.For(log, "gui.library.sprite-unavailable")?.Write(("id", id), ("reason", ex.GetBaseException()));}
        return Array.Empty<Sprite>();
    }
    internal Sprite? Card(ArchiveLine line)
    {
        if(line.Icon!=null)return Icon(line.Icon);
        if(line.PortraitKey==null)return null;
        if(!portraits.TryGetValue(line.PortraitKey,out var image))
            portraits[line.PortraitKey]=image=Frames(line.PortraitKey,"Dict").FirstOrDefault();
        return image;
    }
    internal Sprite[] Idle(ArchiveLine row)
    {
        if(row.PortraitKey!=null && row.PortraitKey==lastActor)return lastFrames;
        var frames=Frames(row.PortraitKey,"Idle").Where(s=>s!=null).OrderBy(s=>s.name.Length)
            .ThenBy(s=>s.name,StringComparer.Ordinal).ToArray();
        lastActor=row.PortraitKey;
        if(frames.Length==0 && Card(row) is Sprite face)frames=new[]{face};
        return lastFrames=frames;
    }
    public void Dispose()
    {
        foreach(var sprite in icons.Values)if(sprite!=null)
        {
            var texture=sprite.texture;
            Object.Destroy(sprite);
            Object.Destroy(texture);
        }
        icons.Clear();portraits.Clear();borrowed.Clear();lastFrames=Array.Empty<Sprite>();
    }
}
