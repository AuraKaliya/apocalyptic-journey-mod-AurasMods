using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;
using Aura.Core.Presentation;
using Aura.Core.Presentation.Media;
using Aura.Core.Records;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Replay;

// Reconstruct only the visible countdown. Playback never binds input or invokes a claim.
internal sealed class ReplayPickups:IDisposable
{
    private sealed class Tile
    {
        internal RectTransform Root=null!;
        internal TMPro.TMP_Text Label=null!;
        internal long Due;
        internal string Fallback="";
    }
    private readonly StructuredTrack source;
    private readonly StructuredTrack.Take take;
    private readonly Canvas canvas;
    private readonly Dictionary<string,Tile> tiles=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Texture2D> images=new(StringComparer.Ordinal);
    private int cursor;
    private long prior=-1,sequence=-1,first=-1;
    internal ReplayPickups(StructuredTrack source,StructuredTrack.Take take,Canvas canvas)
    {this.source=source;this.take=take;this.canvas=canvas;}
    private Texture2D? Image(PickupFrame item)
    {
        if(source.Content==null||string.IsNullOrEmpty(item.Hash)||!ResourceId.TryParse(item.Resource,out var id))return null;
        if(images.TryGetValue(item.Hash,out var priorImage))return priorImage;
        var resources=source.Content.ResourceStore;
        var active=resources.Active(id);
        if(!active.IsSuccess||active.Value.Identity.Sha256!=item.Hash||active.Value.Identity.Version.ToString()!=item.Version)return null;
        var file=resources.PresentationFile(active.Value);if(!file.IsSuccess)return null;
        var bytes=EffectBundleLibrary.Read(file.Value,item.Hash);
        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
        if(!texture.LoadImage(bytes,true)){UnityEngine.Object.Destroy(texture);return null;}
        return images[item.Hash]=texture;
    }
    private void Apply(PickupFrame item,long when)
    {
        if(tiles.Remove(item.Key,out var old))Drop(old);
        if(item.Remaining<0)return;
        var go=new GameObject("ReplayPickup",typeof(RectTransform)){layer=canvas.gameObject.layer};
        var root=(RectTransform)go.transform;root.SetParent(canvas.transform,false);
        root.anchorMin=root.anchorMax=new Vector2(.52f,.68f);root.sizeDelta=new Vector2(72,96);
        var tile=new Tile{Root=root,Due=when+item.Remaining};tiles.Add(item.Key,tile);
        Texture2D? texture;
        try{texture=Image(item);}
        catch(System.IO.IOException){texture=null;}
        catch(UnauthorizedAccessException){texture=null;}
        catch(System.IO.InvalidDataException){texture=null;}
        if(texture!=null)
        {
            var icon=new GameObject("Icon",typeof(RectTransform),typeof(RawImage)){layer=go.layer};
            var rect=(RectTransform)icon.transform;rect.SetParent(root,false);rect.sizeDelta=new Vector2(72,72);rect.anchoredPosition=new Vector2(0,12);
            var image=icon.GetComponent<RawImage>();image.texture=texture;image.raycastTarget=false;
        }
        else tile.Fallback=item.Label+"\n";
        tile.Label=UnityViewHost.Caption(root,"Time","",texture!=null?new ViewRect(0,0,1,.27f):ViewRect.Fill,21);
        tile.Label.gameObject.layer=go.layer;
    }
    internal void At(ReplayFrame frame,ReplaySegment span)
    {
        long now=frame.PresentationMilliseconds;
        if(now<prior||frame.Sequence<sequence||span.FirstSequence!=first)Clear();
        while(cursor<take.Pickups.Length)
        {
            var (row,item)=take.Pickups[cursor];
            if(row.PresentationMilliseconds>now||row.AfterSequence>frame.Sequence)break;
            if(row.AfterSequence>=span.FirstSequence)Apply(item,row.PresentationMilliseconds);
            cursor++;
        }
        foreach(var key in tiles.Where(x=>x.Value.Due<=now).Select(x=>x.Key).ToArray())
        {Drop(tiles[key]);tiles.Remove(key);}
        int index=0;
        foreach(var tile in tiles.Values)
        {
            tile.Root.anchoredPosition=new Vector2((index++-(tiles.Count-1)*.5f)*82,0);
            long t=(Math.Max(0,tile.Due-now)+99)/100;
            tile.Label.text=tile.Fallback+(t/10)+"."+(t%10)+" 秒";
        }
        prior=now;sequence=frame.Sequence;first=span.FirstSequence;
    }
    private static void Drop(Tile tile){tile.Root.gameObject.SetActive(false);UnityEngine.Object.Destroy(tile.Root.gameObject);}
    private void Clear(){foreach(var tile in tiles.Values)Drop(tile);tiles.Clear();cursor=0;}
    public void Dispose(){Clear();foreach(var image in images.Values)UnityEngine.Object.Destroy(image);images.Clear();}
}
