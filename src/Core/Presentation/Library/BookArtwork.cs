using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;
using UnityEngine;

namespace Aura.Core.Presentation.Library;

/// <summary>One open book retains its current revision's icons and poses.</summary>
internal sealed class BookArtwork : IDisposable
{
    private readonly GuiResourceSet<string,Sprite> icons=new();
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
        icons.Clear();
        frames.Dispose();
        return true;
    }

    internal ResourceLease<Sprite> EmptySlot(byte[] verified)=>
        media.Resources.Sprite(AtomicFileStore.Digest(verified),()=>verified,200);

    internal Sprite? Icon(string? key)=>string.IsNullOrEmpty(key)?null:icons.Get(key!,OpenIcon);
    private ResourceLease<Sprite>? OpenIcon(string key)
    {
        try
        {
            var path=resolve(key);
            return path==null?null:media.Resources.Sprite(path);
        }
        catch(Exception ex){Diag.For(log, "gui.library.icon-unavailable")?.Write(("id", key), ("reason", ex.GetBaseException()));}
        return null;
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
            bool animate=request.Motion==AppearanceMotion.Frames&&folder.EndsWith("/Idle",StringComparison.Ordinal);
            var source=frames.Borrow(media,folder,revision,log,still:!animate);
            if(source.Length!=0)return animate?source:new[]{source[0]};
        }
        return Array.Empty<Sprite>();
    }
    internal Sprite? Card(ArchiveLine line)=>line.Avatar==null?Icon(line.Icon):Frames(line.Avatar).FirstOrDefault();
    internal Sprite[] Body(ArchiveLine row)=>Frames(row.Portrait);
    public void Dispose()
    {
        icons.Dispose();
        frames.Dispose();
    }
}
