using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media;

/// <summary>Native sprites are borrowed. The mounted surface holds its own leases for packaged frames.
/// A retained widget can keep displaying a frame while a newer revision rebuilds the folder index.</summary>
internal sealed class AppearanceSprites : IDisposable
{
    private readonly Dictionary<(string Folder,bool Still),Sprite[]> sources=new();
    private readonly Dictionary<string,ResourceLease<Sprite>> held=new(StringComparer.Ordinal);
    private long revision=-1;

    internal Sprite[] Borrow(MediaService media,string folder,long current,Action<string> log,bool still=false)
    {
        if(current!=revision){revision=current;sources.Clear();}
        var key=(folder,still);
        if(sources.TryGetValue(key,out var previous)&&Array.TrueForAll(previous,frame=>frame!=null))return previous;
        try
        {
            if(!folder.StartsWith("Mods/",StringComparison.Ordinal))
                return sources[key]=NativeSpriteFrames.Borrow(folder).Where(s=>s!=null).OrderBy(s=>s.name.Length)
                    .ThenBy(s=>s.name,StringComparer.Ordinal).ToArray();
            var frames=new List<Sprite>();
            foreach(var file in media.FrameSources(folder))
            {
                try
                {
                    if(!held.TryGetValue(file.Digest,out var lease)||!lease.Active||lease.Value==null)
                    {
                        lease?.Dispose();
                        held[file.Digest]=lease=media.Resources.Sprite(file);
                    }
                    else file.Verify();
                    frames.Add(lease.Value);
                    if(still)break;
                }
                catch(Exception ex)
                {
                    Diag.For(log,"presentation.pose-unavailable")?.Write(("folder",folder),("frame",file.Name),("reason",ex.GetBaseException()));
                }
            }
            return sources[key]=frames.ToArray();
        }
        catch(Exception ex)
        {
            Diag.For(log,"presentation.pose-unavailable")?.Write(("folder",folder),("reason",ex.GetBaseException()));
            return sources[key]=Array.Empty<Sprite>();
        }
    }

    public void Dispose()
    {
        sources.Clear();
        foreach(var lease in held.Values)lease.Dispose();
        held.Clear();
    }

    internal static void Fit(Image image,CharacterAppearance? request)
    {
        if(request!=null)image.preserveAspect=true;
        var frame=image.GetComponent<AppearancePlacement>();
        if(frame==null && request?.Framing!=null)frame=image.gameObject.AddComponent<AppearancePlacement>();
        if(frame!=null)frame.Apply(image.rectTransform,request?.Framing);
    }
}

/// <summary>Preserve the prefab base transform across virtualized slot reassignments.</summary>
internal sealed class AppearancePlacement : MonoBehaviour
{
    private bool captured;
    private Vector2 position;
    private Vector3 scale;
    internal void Apply(RectTransform rect,AppearanceFraming? frame)
    {
        if(!captured){captured=true;position=rect.anchoredPosition;scale=rect.localScale;}
        rect.anchoredPosition=frame==null?position:position+new Vector2(frame.X*rect.rect.width,frame.Y*rect.rect.height);
        rect.localScale=scale*(frame?.Scale??1);
    }
}
