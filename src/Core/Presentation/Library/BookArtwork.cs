using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Library;

/// <summary>One open book borrows dictionary and idle sprites. Only published icon textures are owned here.</summary>
internal sealed class BookArtwork : IDisposable
{
    private readonly Dictionary<string,Sprite?> icons=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Sprite?> borrowed=new(StringComparer.Ordinal);
    private readonly AppearanceSprites frames=new();
    private readonly MediaService media;
    private readonly SessionAccess owner;
    private long revision;
    private readonly Func<string,string?> resolve;
    private readonly Action<string> log;
    internal BookArtwork(Func<string,string?> resolve,MediaService media,SessionAccess owner,Action<string> log)
    {
        this.resolve=resolve;this.media=media;this.owner=owner;this.log=log;
        revision=media.SceneryResourceRevision;
    }

    internal bool Changed()
    {
        if(revision==media.SceneryResourceRevision)return false;
        revision=media.SceneryResourceRevision;
        ClearIcons();
        return true;
    }

    internal Sprite? Icon(string? key)
    {
        if(string.IsNullOrEmpty(key))return null;
        if(borrowed.TryGetValue(key!,out var native)&&native!=null)return native;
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
    private Sprite[] Frames(CharacterAppearance? request)
    {
        if(request==null)return Array.Empty<Sprite>();
        var found=media.ResolveAppearance(owner,owner.Runtime,request);
        if(!found.IsSuccess)return Array.Empty<Sprite>();
        if(found.Value.Image is {} image)
            return Icon(image) is Sprite sprite ? new[]{sprite}:Array.Empty<Sprite>();
        foreach(var folder in found.Value.FrameFolders)
        {
            var source=frames.Borrow(folder,revision,log);
            if(source.Length!=0)
                return request.Motion==AppearanceMotion.Frames && folder.EndsWith("/Idle",StringComparison.Ordinal)
                    ?source:new[]{source[0]};
        }
        return Array.Empty<Sprite>();
    }
    internal Sprite? Card(ArchiveLine line)=>line.Avatar==null?Icon(line.Icon):Frames(line.Avatar).FirstOrDefault();
    internal Sprite[] Body(ArchiveLine row)=>Frames(row.Portrait);
    public void Dispose()=>ClearIcons();
    private void ClearIcons()
    {
        foreach(var sprite in icons.Values)if(sprite!=null)
        {
            var texture=sprite.texture;
            Object.Destroy(sprite);
            Object.Destroy(texture);
        }
        icons.Clear();borrowed.Clear();
    }
}
