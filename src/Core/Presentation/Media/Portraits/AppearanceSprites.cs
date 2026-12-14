using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media;

/// <summary>One mounted surface borrows native sprites by resolved folder. Both successes and misses are
/// scoped to this mount and revision. Never destroy borrowed sprites or their source atlases.</summary>
internal sealed class AppearanceSprites
{
    private readonly Dictionary<string,Sprite[]> sources=new(StringComparer.Ordinal);
    private long revision=-1;

    internal Sprite[] Borrow(string folder,long current,Action<string> log)
    {
        if(current!=revision){revision=current;sources.Clear();}
        if(sources.TryGetValue(folder,out var previous) &&
            (previous.Length==0 || previous[0]!=null && previous[previous.Length-1]!=null))return previous;
        try
        {
            var found=ResourceLoader.LoadAll<Sprite>(folder)??Array.Empty<Sprite>();
            return sources[folder]=found.Where(s=>s!=null).OrderBy(s=>s.name.Length)
                .ThenBy(s=>s.name,StringComparer.Ordinal).ToArray();
        }
        catch(Exception ex)
        {
            Diag.For(log,"presentation.pose-unavailable")?.Write(("folder",folder),("reason",ex.GetBaseException()));
            return sources[folder]=Array.Empty<Sprite>();
        }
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
