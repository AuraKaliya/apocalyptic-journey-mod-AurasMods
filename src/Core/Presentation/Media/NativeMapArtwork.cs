using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class MapArtwork
    {
        internal MapItem Item=null!;
        internal MapTree.Node Node=null!;
        internal MapSelectUI Page=null!;
        internal RectTransform Icon=null!;
        internal MeshRenderer Renderer=null!;
        internal Material Material=null!;
        internal Texture Native=null!;
        internal Texture? Written;
        internal Vector2 NativeTiling,NativeOffset,WrittenTiling,WrittenOffset;
        internal Vector2 NativePosition,WrittenPosition;
        internal Vector3 NativeScale,WrittenScale;
        internal ScopeRef Scope;
        internal string Subject="",Lease="";
    }
    private readonly Dictionary<int,MapArtwork> mapArt=new();
    private readonly Dictionary<int,(MapItem Item,Vector2 Position)> mapAnchors=new();
    private readonly Dictionary<int,(MapItem Item,MapTree.Node Node,ScopeRef Scope,string Subject,string Signature)> changedMapOwners=new();
    private sealed class MapAnimationWrite
    {
        internal MapArtwork Bound=null!;internal Texture Frame=null!,Previous=null!;
    }
    private static void LeaveMapArtwork(MapItem __instance)=>Guard(h=>
    {
        if(__instance==null)return;
        int id=__instance.GetInstanceID();
        h.changedMapOwners.Remove(id);
        if(h.mapArt.TryGetValue(id,out var old))h.DropMapArtwork(old);
        if(__instance.transform.Find("Front/icon") is RectTransform icon)h.mapAnchors[id]=(__instance,icon.anchoredPosition);
    });
    private static void EnterMapArtwork(MapItem __instance)=>Guard(h=>h.FindMapArtwork(__instance));
    private static void BeforeMapArtFrame(MapItem __instance,out MapAnimationWrite? __state)
    {
        __state=null;var h=current;
        if(h==null||__instance==null||!h.mapArt.TryGetValue(__instance.GetInstanceID(),out var b)||!h.MapStillHere(b)||!__instance.NeedUp||
            b.Material==null||!ReferenceEquals(b.Renderer.sharedMaterial,b.Material)||__instance.AnimatedStateSprites==null||
            __instance.AnimIndex<0||__instance.AnimIndex>=__instance.AnimatedStateSprites.Count||b.Material.mainTexture!=(b.Written??b.Native))return;
        __state=new MapAnimationWrite{Bound=b,Frame=__instance.AnimatedStateSprites[__instance.AnimIndex],Previous=b.Material.mainTexture};
    }
    private static void AfterMapArtFrame(MapAnimationWrite? __state)
    {
        if(__state==null||current is not NativeMediaSignals h)return;
        var b=__state.Bound;
        if(b.Item==null||!h.mapArt.TryGetValue(b.Item.GetInstanceID(),out var registered)||!ReferenceEquals(registered,b)||
            !h.MapStillHere(b)||!ReferenceEquals(b.Renderer.sharedMaterial,b.Material)||b.Material.mainTexture!=__state.Frame||
            b.Material.mainTexture==__state.Previous)return;
        // The game's cursor and timing advance normally. Keep its newest real frame for immediate release.
        b.Native=__state.Frame;
        if(b.Written!=null)b.Material.mainTexture=b.Written;
    }
    private static string MapIdentity(MapItem item)=>item?.node?.data!=null&&item.node.data.TryGetValue("Id",out var id)?id:"";
    private void FindMapArtwork(MapItem? item)
    {
        if(item==null||!item.gameObject.activeInHierarchy||MapIdentity(item) is not {Length:>0} subject)return;
        int id=item.GetInstanceID();if(mapArt.ContainsKey(id)||changedMapOwners.TryGetValue(id,out var foreign)&&
            ReferenceEquals(foreign.Item,item)&&ReferenceEquals(foreign.Node,item.node))return;
        var page=UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI");
        var adventures=scopes.OfKind(ScopeKind.Adventure);
        if(adventures.Count!=1||page==null||!page.isActiveAndEnabled||!item.transform.IsChildOf(page.transform)||
            item.transform.Find("Front/icon") is not RectTransform icon||!icon.gameObject.activeInHierarchy||
            icon.GetComponent<MeshRenderer>() is not MeshRenderer renderer||renderer.material is not Material material||material.mainTexture==null)return;
        var b=new MapArtwork{Item=item,Node=item.node,Page=page,Subject=subject,Scope=adventures[0],Icon=icon,Renderer=renderer,Material=material,
            Native=material.mainTexture,NativePosition=icon.anchoredPosition,NativeScale=icon.localScale,
            NativeTiling=material.mainTextureScale,NativeOffset=material.mainTextureOffset};
        mapArt[id]=b;
        LoadMapArtwork(b);
    }
    private bool MapStillHere(MapArtwork b)=>owner.HasLocalPlayer&&scopes.IsLive(b.Scope)&&b.Item!=null&&b.Icon!=null&&b.Renderer!=null&&b.Page!=null&&
        b.Item.gameObject.activeInHierarchy&&b.Icon.gameObject.activeInHierarchy&&ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),b.Page)&&
        b.Page.isActiveAndEnabled&&b.Item.transform.IsChildOf(b.Page.transform)&&ReferenceEquals(b.Item.node,b.Node)&&MapIdentity(b.Item)==b.Subject;
    private void LoadMapArtwork(MapArtwork b)
    {
        if(!MapStillHere(b))return;
        string lease=b.Lease="map-art/"+(++serial);
        ProbeScenery(b.Scope,PresentationSlot.MapNodeArtwork,b.Subject,lease,()=>b.Lease==lease&&MapStillHere(b),(asset,sprite)=>
        {
            // A subsequent owner of this material or transform keeps its new values.
            if(!ReferenceEquals(b.Renderer.sharedMaterial,b.Material)||b.Material.mainTexture!=b.Native||
                b.Material.mainTextureScale!=b.NativeTiling||b.Material.mainTextureOffset!=b.NativeOffset||
                b.Icon.anchoredPosition!=b.NativePosition||b.Icon.localScale!=b.NativeScale)return;
            var t=sprite.texture;if(t==null)return;
            var rect=sprite.textureRect;
            float width=rect.width,height=rect.height,left=0,right=0,top=0,bottom=0;
            if(t.isReadable&&width==t.width&&height==t.height)
            {
                var edges=TextureTransparencyAnalyzer.AnalyzeAllEdges(t);
                left=edges.leftTransparentWidth;right=edges.rightTransparentWidth;top=edges.topTransparentHeight;bottom=edges.bottomTransparentHeight;
            }
            float scale=Mathf.Min(1f,160f/Math.Max(1f,width-left-right),238f/Math.Max(1f,height-top-bottom));
            Vector2 origin=mapAnchors.TryGetValue(b.Item.GetInstanceID(),out var anchor)&&ReferenceEquals(b.Item,anchor.Item)?anchor.Position:b.NativePosition;
            b.WrittenScale=new Vector3(width*scale,height*scale,b.NativeScale.z);
            b.WrittenPosition=origin+new Vector2(right-left,top-bottom)*(.5f*scale);
            b.WrittenTiling=new Vector2(width/t.width,height/t.height);b.WrittenOffset=new Vector2(rect.x/t.width,rect.y/t.height);
            b.Written=t;b.Material.mainTexture=t;b.Material.mainTextureScale=b.WrittenTiling;b.Material.mainTextureOffset=b.WrittenOffset;
            b.Icon.localScale=b.WrittenScale;b.Icon.anchoredPosition=b.WrittenPosition;
            media.Actual(b.Scope,PresentationSlot.MapNodeArtwork,b.Subject,asset.Id);
        });
    }
    private void DropMapArtwork(MapArtwork b)
    {
        string lease=b.Lease;b.Lease="";
        if(b.Written!=null)
        {
            if(b.Material!=null)
            {
                if(b.Material.mainTexture==b.Written)b.Material.mainTexture=b.Native;
                if(b.Material.mainTextureScale==b.WrittenTiling)b.Material.mainTextureScale=b.NativeTiling;
                if(b.Material.mainTextureOffset==b.WrittenOffset)b.Material.mainTextureOffset=b.NativeOffset;
            }
            if(b.Icon!=null)
            {
                if(b.Icon.localScale==b.WrittenScale)b.Icon.localScale=b.NativeScale;
                if(b.Icon.anchoredPosition==b.WrittenPosition)b.Icon.anchoredPosition=b.NativePosition;
            }
        }
        foreach(var p in mapArt.Where(p=>ReferenceEquals(p.Value,b)).ToArray())mapArt.Remove(p.Key);
        if(lease.Length!=0)player.Stop(lease);
    }
    private void RefreshMapArtwork(bool changed)
    {
        string Signature(ScopeRef scope,string subject)=>string.Join("\n",media.PersonalAssets(scope,PresentationSlot.MapNodeArtwork,subject).Select(media.ScenerySignature));
        if(changed)foreach(var p in changedMapOwners.ToArray())
            if(!scopes.IsLive(p.Value.Scope)||Signature(p.Value.Scope,p.Value.Subject)!=p.Value.Signature)changedMapOwners.Remove(p.Key);
        foreach(var b in mapArt.Values.ToArray())
        {
            if(!MapStillHere(b)){DropMapArtwork(b);continue;}
            if(b.Written!=null&&(b.Material==null||!ReferenceEquals(b.Renderer.sharedMaterial,b.Material)||b.Material.mainTexture!=b.Written))
            {
                changedMapOwners[b.Item.GetInstanceID()]=(b.Item,b.Node,b.Scope,b.Subject,Signature(b.Scope,b.Subject));
                media.Actual(b.Scope,PresentationSlot.MapNodeArtwork,b.Subject,"当前原地图外观");
                DropMapArtwork(b);
            }
            else if(changed)DropMapArtwork(b);
        }
        foreach(var k in mapAnchors.Where(p=>p.Value.Item==null).Select(p=>p.Key).ToArray())mapAnchors.Remove(k);
        foreach(var k in changedMapOwners.Where(p=>p.Value.Item==null).Select(p=>p.Key).ToArray())changedMapOwners.Remove(k);
        var page=UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI");
        if(page==null||!page.isActiveAndEnabled)return;
        foreach(var node in page.GetComponentsInChildren<MapItem>(false))FindMapArtwork(node);
    }
    private void ProbeScenery(ScopeRef scope,PresentationSlot slot,string subject,string lease,Func<bool> alive,Action<MediaService.Asset,Sprite> ready)
    {
        var options=media.PersonalAssets(scope,slot,subject);
        var original=options.Select(media.ScenerySignature).ToArray();
        void Next(int i)
        {
            if(!alive()||i>=options.Length)return;
            var source=options[i];
            player.Probe(source,lease,ok=>
            {
                if(!alive())return;
                if(!media.PersonalAssets(scope,slot,subject).Select(media.ScenerySignature).SequenceEqual(original,StringComparer.Ordinal))return;
                if(ok&&player.SpriteFor(source) is Sprite sprite)
                {
                    try
                    {
                        var pixels=sprite.textureRect;
                        if(pixels.width>0&&pixels.height>0&&(!sprite.packed||sprite.packingRotation==SpritePackingRotation.None))
                        {ready(source,sprite);return;}
                    }
                    catch(Exception error){log("event=presentation.scenery-source-unavailable slot="+slot+" id="+source.Id+" reason="+error.GetType().Name);}
                }
                Next(i+1);
            });
        }
        Next(0);
    }
}
