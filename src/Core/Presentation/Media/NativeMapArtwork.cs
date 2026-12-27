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
        internal MeshRenderer? Background;
        internal int NativeOrder;
        internal Material Material=null!;
        internal Texture Native=null!;
        internal Texture? Written;
        internal Vector2 NativeTiling,NativeOffset,WrittenTiling,WrittenOffset;
        internal Vector2 NativePosition,WrittenPosition;
        internal Vector3 NativeScale,WrittenScale;
        internal ScopeRef Scope;
        internal string Subject="",Lease="",Loading="",Signature="";
        internal int Id,NativeWrites,RestoredFrames;
        internal string Binding="";
        internal bool Concealed,Retry,Failed;
        internal void Reveal()
        {
            if(Concealed&&Renderer!=null)Renderer.forceRenderingOff=false;
            Concealed=false;
        }
    }
    private readonly Dictionary<int,MapArtwork> mapArt=new();
    private sealed class MapInit
    {
        internal MapItem Item=null!;
        internal RectTransform Icon=null!;
        internal Vector2 Origin,Adjusted;
        internal MapArtwork? Native;
        internal bool Owned,Foreign;
    }
    private readonly Dictionary<int,MapInit> mapAnchors=new();
    private readonly Dictionary<int,(MapItem Item,MapTree.Node Node,ScopeRef Scope,string Subject,string Signature)> changedMapOwners=new();
    private struct MapAnimationWrite
    {
        internal MapArtwork? Bound;internal Texture? Frame,Previous;
    }
    // The host builds some hand cards before activating them. Track these actual instances,
    // including temporarily hidden cards. A page scan is only needed on initial attachment.
    private MapSelectUI? scannedMap;
    private readonly HashSet<int> awaitingMap=new();
    private readonly Dictionary<int,MapItem> mapCandidates=new();
    private static void LeaveMapArtwork(MapItem __instance,out string __state)
    {
        string held="";
        Guard(h=>{
            int id=__instance.GetInstanceID();
            h.mapCandidates.Remove(id);h.awaitingMap.Remove(id);
            h.changedMapOwners.Remove(id);
            if(h.mapArt.TryGetValue(id,out var old))
            {
                // Hold the old cache reference until the new binding can acquire its own.
                held=old.Lease;
                old.Lease="";
                h.DropMapArtwork(old);
            }
            if(__instance.transform.Find("Front/icon") is RectTransform icon)
            {
                // MapItem adds its transparent-edge offset to the incoming anchor. Undo that
                // addition only on a previously owned card whose native result is still intact.
                if(h.mapAnchors.TryGetValue(id,out var prior)&&prior.Owned&&!prior.Foreign&&prior.Icon==icon&&
                    ReferenceEquals(prior.Item,__instance)&&icon.anchoredPosition==prior.Adjusted)
                    icon.anchoredPosition=prior.Origin;
                h.mapAnchors[id]=new MapInit{Item=__instance,Icon=icon,Origin=icon.anchoredPosition};
            }
        });
        __state=held;
    }
    private static void CaptureNativeMapArtwork(MapItem __instance)=>Guard(h=>
    {
        if(!h.mapAnchors.TryGetValue(__instance.GetInstanceID(),out var init)||init.Icon==null||
           init.Icon.GetComponent<MeshRenderer>() is not MeshRenderer renderer||renderer.sharedMaterial is not Material material)return;
        init.Adjusted=init.Icon.anchoredPosition;
        init.Native=new MapArtwork{Icon=init.Icon,Renderer=renderer,Material=material,Native=material.mainTexture,
            NativeTiling=material.mainTextureScale,NativeOffset=material.mainTextureOffset,
            NativePosition=init.Adjusted,NativeScale=init.Icon.localScale};
    });
    // Harmony finalizers run after all postfixes, including the market's identity restoration.
    private static void EnterMapArtwork(MapItem __instance,string? __state,Exception? __exception)=>Guard(h=>
    {
        try
        {
            if(__instance==null)return;
            if(__exception!=null){h.mapAnchors.Remove(__instance.GetInstanceID());return;}
            if(h.mapAnchors.TryGetValue(__instance.GetInstanceID(),out var init))
            {
                init.Foreign=init.Native is {} snapshot&&!OwnsMapTarget(snapshot);
                init.Native=null;
            }
            h.TrackMapCard(__instance);
        }
        finally{if(!string.IsNullOrEmpty(__state))h.player.Stop(__state!);}
    });
    private void TrackMapCard(MapItem item)
    {
        int id=item.GetInstanceID();
        mapCandidates[id]=item;
        var watch=item.GetComponent<MapCardVisibility>()??item.gameObject.AddComponent<MapCardVisibility>();
        watch.Item=item;watch.Id=id;
        awaitingMap.Add(id);FindMapArtwork(item);
    }
    internal static void ForgetMapCard(int id,MapItem item)
    {
        var h=current;
        if(h==null||!h.mapCandidates.TryGetValue(id,out var known)||!ReferenceEquals(known,item))return;
        if(h.mapArt.TryGetValue(id,out var binding))h.DropMapArtwork(binding);
        h.mapCandidates.Remove(id);h.mapAnchors.Remove(id);h.awaitingMap.Remove(id);h.changedMapOwners.Remove(id);
    }
    internal static void CardVisible(MapItem item)=>Guard(h=>{
        if(item==null)return;
        int id=item.GetInstanceID();
        if(h.mapArt.TryGetValue(id,out var b)&&b.Failed)b.Retry=true;
        if(h.awaitingMap.Contains(id))h.FindMapArtwork(item);
    });
    private string MapSignature(ScopeRef scope,string subject)=>string.Join("\n",
        media.PersonalAssets(scope,PresentationSlot.MapNodeArtwork,subject).Select(media.ScenerySignature));
    private static void BeforeMapArtFrame(MapItem __instance,out MapAnimationWrite __state)
    {
        __state=default;var h=current;
        // MapItem advances its cursor only when its 0.2 s animation interval elapses (build 25641160).
        if(h==null||h.mapArt.Count==0||__instance==null||!__instance.NeedUp||__instance.animationTimeCounter+Time.deltaTime<.2f||
            !h.mapArt.TryGetValue(__instance.GetInstanceID(),out var b)||!h.MapStillHere(b)||
            b.Material==null||!ReferenceEquals(b.Renderer.sharedMaterial,b.Material)||__instance.AnimatedStateSprites==null||
            __instance.AnimIndex<0||__instance.AnimIndex>=__instance.AnimatedStateSprites.Count||b.Material.mainTexture!=(b.Written??b.Native))return;
        __state=new MapAnimationWrite{Bound=b,Frame=__instance.AnimatedStateSprites[__instance.AnimIndex],Previous=b.Material.mainTexture};
    }
    private static void AfterMapArtFrame(MapAnimationWrite __state)
    {
        if(__state.Bound is not MapArtwork b||__state.Frame==null||current is not NativeMediaSignals h)return;
        if(b.Item==null||!h.mapArt.TryGetValue(b.Item.GetInstanceID(),out var registered)||!ReferenceEquals(registered,b)||
            !h.MapStillHere(b)||!ReferenceEquals(b.Renderer.sharedMaterial,b.Material)||b.Material.mainTexture!=__state.Frame||
            b.Material.mainTexture==__state.Previous)return;
        // The game's cursor and timing advance normally. Keep its newest real frame for immediate release.
        b.Native=__state.Frame;
        b.NativeWrites++;
        if(b.Written!=null){b.Material.mainTexture=b.Written;b.RestoredFrames++;}
    }
    private static string MapIdentity(MapItem item)=>item?.node?.data!=null&&item.node.data.TryGetValue("Id",out var id)?id:"";
    private void FindMapArtwork(MapItem? item)
    {
        if(item==null||MapIdentity(item) is not {Length:>0} subject)return;
        int id=item.GetInstanceID();
        if(mapArt.ContainsKey(id)||mapAnchors.TryGetValue(id,out var init)&&init.Foreign||
            changedMapOwners.TryGetValue(id,out var foreign)&&ReferenceEquals(foreign.Item,item)&&ReferenceEquals(foreign.Node,item.node))
        {awaitingMap.Remove(id);return;}
        var page=item.GetComponentInParent<MapSelectUI>(true);
        var shown=UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI");
        var adventures=scopes.OfKind(ScopeKind.Adventure);
        if(!owner.HasLocalPlayer||adventures.Count!=1||page==null||shown!=null&&!ReferenceEquals(shown,page))return;
        if(item.transform.Find("Front/icon") is not RectTransform icon||!icon.gameObject.activeSelf)return;
        if(MapSignature(adventures[0],subject).Length==0){awaitingMap.Remove(id);return;}
        if(icon.GetComponent<MeshRenderer>() is not MeshRenderer renderer||renderer.material is not Material material||material.mainTexture==null)return;
        awaitingMap.Remove(id);
        if(mapAnchors.TryGetValue(id,out var origin))origin.Owned=true;
        var b=new MapArtwork{Id=id,Item=item,Node=item.node,Page=page,Subject=subject,Scope=adventures[0],Icon=icon,Renderer=renderer,Material=material,
            Native=material.mainTexture,NativePosition=icon.anchoredPosition,NativeScale=icon.localScale,
            NativeTiling=material.mainTextureScale,NativeOffset=material.mainTextureOffset};
        mapArt[id]=b;
        LoadMapArtwork(b);
    }
    private bool MapStillHere(MapArtwork b)=>owner.HasLocalPlayer&&scopes.IsLive(b.Scope)&&b.Item!=null&&b.Icon!=null&&b.Icon.gameObject.activeSelf&&b.Renderer!=null&&b.Page!=null&&
        (UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI") is not {} page||ReferenceEquals(page,b.Page))&&
        b.Item.transform.IsChildOf(b.Page.transform)&&ReferenceEquals(b.Item.node,b.Node)&&MapIdentity(b.Item)==b.Subject;
    private void LoadMapArtwork(MapArtwork b)
    {
        if(!MapStillHere(b))return;
        string signature=MapSignature(b.Scope,b.Subject);
        if(!b.Retry&&signature==b.Signature)return;
        b.Retry=false;b.Failed=false;
        if(b.Loading.Length!=0)player.Stop(b.Loading);
        b.Signature=signature;
        if(signature.Length==0){DropMapArtwork(b);return;}
        string lease=b.Loading="map-art/"+(++serial);b.Binding=lease;
        Diag.For(log,"gui.map.binding")?.Write(("scope",b.Scope.InstanceId),("id",b.Subject),("binding",lease),("source","Prepare"));
        // Keep the last valid artwork while a new source loads. For a cold asynchronous
        // request hide only the placeholder renderer. The frame, title and hit target stay live.
        if(b.Written==null&&!b.Renderer.forceRenderingOff){b.Renderer.forceRenderingOff=true;b.Concealed=true;}
        ProbeScenery(b.Scope,PresentationSlot.MapNodeArtwork,b.Subject,lease,()=>b.Loading==lease&&MapStillHere(b),(asset,sprite)=>
        {
            if(!OwnsMapTarget(b)){YieldMapArtwork(b);return;}
            var t=sprite.texture;if(t==null)throw new InvalidOperationException("地图图片已释放。");
            var rect=sprite.textureRect;
            float width=rect.width,height=rect.height,left=0,right=0,top=0,bottom=0;
            if(t.isReadable&&width==t.width&&height==t.height)
            {
                var edges=TextureTransparencyAnalyzer.AnalyzeAllEdges(t);
                left=edges.leftTransparentWidth;right=edges.rightTransparentWidth;top=edges.topTransparentHeight;bottom=edges.bottomTransparentHeight;
            }
            Vector2 origin=mapAnchors.TryGetValue(b.Item.GetInstanceID(),out var anchor)&&ReferenceEquals(b.Item,anchor.Item)?anchor.Origin:b.NativePosition;
            bool building=b.Node.data.TryGetValue("Type",out var type)&&type=="Build";
            float heightLimit=238f;
            if(building)
            {
                // MapSelectUI/BuildPrefab puts the title ribbon inside the card. Opaque paper art
                // fills its source rectangle, unlike the native drawings with transparent margins.
                var name=b.Icon.parent.Find("字体/nameTxt") as RectTransform;
                heightLimit=name==null?196f:MapArtworkBounds.BuildingHeight(origin.y,name.anchoredPosition.y,
                    name.rect.height*name.pivot.y*Math.Abs(name.localScale.y));
                OrderBuildingArtwork(b);
            }
            float scale=MapArtworkBounds.Fit(width-left-right,height-top-bottom,heightLimit);
            b.WrittenScale=new Vector3(width*scale,height*scale,b.NativeScale.z);
            b.WrittenPosition=origin+new Vector2(right-left,top-bottom)*(.5f*scale);
            b.WrittenTiling=new Vector2(width/t.width,height/t.height);b.WrittenOffset=new Vector2(rect.x/t.width,rect.y/t.height);
            string previous=b.Lease;b.Lease=lease;b.Loading="";
            b.Written=t;b.Material.mainTexture=t;b.Material.mainTextureScale=b.WrittenTiling;b.Material.mainTextureOffset=b.WrittenOffset;
            b.Icon.localScale=b.WrittenScale;b.Icon.anchoredPosition=b.WrittenPosition;
            b.Reveal();
            if(previous.Length!=0)player.Stop(previous);
            Diag.For(log,"gui.sprite.changed")?.Write(("scope",b.Scope.InstanceId),("id",b.Subject),
                ("asset",asset.Id),("binding",b.Lease),("source","Override"));
            media.Actual(b.Scope,PresentationSlot.MapNodeArtwork,b.Subject,asset.Id);
        },()=>{
            if(b.Loading!=lease)return;
            Diag.For(log,"gui.map.binding")?.Write(("scope",b.Scope.InstanceId),("id",b.Subject),("binding",lease),("source","Unavailable"));
            b.Loading="";b.Failed=true;player.Stop(lease);b.Reveal();
            if(b.Written!=null)RestoreMapArtwork(b);
            media.Actual(b.Scope,PresentationSlot.MapNodeArtwork,b.Subject,"当前原地图外观");
        },()=>{
            if(b.Loading!=lease)return;
            b.Loading="";player.Stop(lease);b.Retry=true;
            if(!MapStillHere(b))b.Reveal();
        });
    }
    private static void OrderBuildingArtwork(MapArtwork b)
    {
        // Keep the host SortingGroup (selection, hand order and drag animation) intact.
        if(b.Background!=null)return;
        var back=b.Icon.parent.Find("background")?.GetComponent<MeshRenderer>();
        var frame=b.Icon.parent.Find("rarity")?.GetComponent<MeshRenderer>();
        int order=b.Renderer.sortingOrder;
        if(back==null||frame==null||order<short.MinValue+2||
            back.sortingLayerID!=b.Renderer.sortingLayerID||frame.sortingLayerID!=b.Renderer.sortingLayerID||
            back.sortingOrder!=order||frame.sortingOrder!=order)return;
        b.Background=back;b.NativeOrder=order;
        back.sortingOrder=order-2;b.Renderer.sortingOrder=order-1;
    }
    private void DropMapArtwork(MapArtwork b)
    {
        Diag.For(log,"gui.map.released")?.Write(("scope",b.Scope.InstanceId),("id",b.Subject),("binding",b.Binding),("instance",b.Id),
            ("nativeWrites",b.NativeWrites),("restoredFrames",b.RestoredFrames));
        string lease=b.Lease,pending=b.Loading;b.Lease=b.Loading="";
        if(pending.Length!=0)player.Stop(pending);
        b.Reveal();RestoreMapArtwork(b);
        if(mapArt.TryGetValue(b.Id,out var live)&&ReferenceEquals(live,b))mapArt.Remove(b.Id);
        if(lease.Length!=0)player.Stop(lease);
    }
    private void RestoreMapArtwork(MapArtwork b)
    {
        if(!ReferenceEquals(b.Background,null))
        {
            if(b.Background!=null&&b.Background.sortingOrder==b.NativeOrder-2)b.Background.sortingOrder=b.NativeOrder;
            if(b.Renderer!=null&&b.Renderer.sortingOrder==b.NativeOrder-1)b.Renderer.sortingOrder=b.NativeOrder;
            b.Background=null;
        }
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
        b.Written=null;
        if(b.Lease.Length!=0){string old=b.Lease;b.Lease="";player.Stop(old);}
    }
    private static MaterialPropertyBlock? mapProperties;
    private static bool OverridesArtwork(Renderer renderer)
    {
        if(!renderer.HasPropertyBlock())return false;
        var block=mapProperties??=new MaterialPropertyBlock();
        renderer.GetPropertyBlock(block,0);
        if(block.isEmpty)renderer.GetPropertyBlock(block);
        bool overridden=block.HasTexture("_MainTex")||block.HasVector("_MainTex_ST");
        block.Clear();
        return overridden;
    }
    private static bool OwnsMapTarget(MapArtwork b)
    {
        bool written=b.Written!=null;
        return b.Icon!=null&&b.Renderer!=null&&b.Material!=null&&!OverridesArtwork(b.Renderer)&&ReferenceEquals(b.Renderer.sharedMaterial,b.Material)&&
            (ReferenceEquals(b.Background,null)||(b.Background!=null&&b.Background.sortingOrder==b.NativeOrder-2&&b.Renderer.sortingOrder==b.NativeOrder-1))&&
            b.Material.mainTexture==(written?b.Written:b.Native)&&
            b.Material.mainTextureScale==(written?b.WrittenTiling:b.NativeTiling)&&
            b.Material.mainTextureOffset==(written?b.WrittenOffset:b.NativeOffset)&&
            b.Icon.localScale==(written?b.WrittenScale:b.NativeScale)&&
            b.Icon.anchoredPosition==(written?b.WrittenPosition:b.NativePosition);
    }
    private void YieldMapArtwork(MapArtwork b)
    {
        Diag.For(log,"gui.sprite.changed")?.Write(("scope",b.Scope.InstanceId),("id",b.Subject),("binding",b.Binding),("source","External"));
        if(mapAnchors.TryGetValue(b.Id,out var init))init.Foreign=true;
        changedMapOwners[b.Item.GetInstanceID()]=(b.Item,b.Node,b.Scope,b.Subject,b.Signature);
        media.Actual(b.Scope,PresentationSlot.MapNodeArtwork,b.Subject,"当前原地图外观");
        DropMapArtwork(b);
    }
    private void RefreshMapArtwork(bool changed)
    {
        var page=UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI");
        if(changed)foreach(var p in changedMapOwners.ToArray())
            if(!scopes.IsLive(p.Value.Scope)||MapSignature(p.Value.Scope,p.Value.Subject)!=p.Value.Signature)changedMapOwners.Remove(p.Key);
        foreach(var b in mapArt.Values.ToArray())
        {
            if(!MapStillHere(b)){DropMapArtwork(b);awaitingMap.Add(b.Id);continue;}
            if(!OwnsMapTarget(b)){YieldMapArtwork(b);continue;}
            if(changed&&b.Failed)b.Retry=true;
            if(changed||b.Retry)LoadMapArtwork(b);
        }
        if(!ReferenceEquals(page,scannedMap))
        {
            scannedMap=page;
            if(page!=null)foreach(var item in page.GetComponentsInChildren<MapItem>(true))TrackMapCard(item);
        }
        if(changed)foreach(int id in mapCandidates.Keys)awaitingMap.Add(id);
        foreach(int id in awaitingMap.ToArray())
        {
            if(!mapCandidates.TryGetValue(id,out var item)){awaitingMap.Remove(id);continue;}
            if(item==null){ForgetMapCard(id,item!);continue;}
            FindMapArtwork(item);
        }
    }
    private void ProbeScenery(ScopeRef scope,PresentationSlot slot,string subject,string lease,Func<bool> alive,Action<MediaService.Asset,Sprite> ready,Action? failed=null,Action? superseded=null)
    {
        var options=media.PersonalAssets(scope,slot,subject);
        var original=options.Select(media.ScenerySignature).ToArray();
        void Next(int i)
        {
            if(!alive()){superseded?.Invoke();return;}
            if(i>=options.Length){failed?.Invoke();return;}
            var source=options[i];
            player.Probe(source,lease,ok=>
            {
                if(!alive()){superseded?.Invoke();return;}
                if(!media.PersonalAssets(scope,slot,subject).Select(media.ScenerySignature).SequenceEqual(original,StringComparer.Ordinal)){superseded?.Invoke();return;}
                if(ok&&player.SpriteFor(source) is Sprite sprite)
                {
                    try
                    {
                        var pixels=sprite.textureRect;
                        if(pixels.width>0&&pixels.height>0&&(!sprite.packed||sprite.packingRotation==SpritePackingRotation.None))
                        {ready(source,sprite);return;}
                    }
                    catch(Exception error){Diag.For(log, "presentation.scenery-source-unavailable")?.Write(("slot", slot), ("id", source.Id), ("reason", error.GetType().Name));}
                }
                Next(i+1);
            },slot==PresentationSlot.MapNodeArtwork);
        }
        Next(0);
    }
}

internal static class MapArtworkBounds
{
    internal static float Fit(float width,float height,float heightLimit)=>
        Math.Min(1f,Math.Min(160f/Math.Max(1f,width),heightLimit/Math.Max(1f,height)));
    internal static Vector3 FightFrame(int width,int height,float z)
    {
        float scale=Fit(width,height,238);
        return new Vector3(width*scale,height*scale,z);
    }
    internal static float BuildingHeight(float center,float labelCenter,float lowerExtent)
    {
        float space=labelCenter-lowerExtent-center-8f;
        return space>0?Math.Min(238f,space*2f):196f;
    }
}

internal sealed class MapCardVisibility : MonoBehaviour
{
    internal MapItem? Item;
    internal int Id;
    private void OnDestroy(){if(!ReferenceEquals(Item,null))NativeMediaSignals.ForgetMapCard(Id,Item!);}
    private void OnEnable(){if(Item!=null)NativeMediaSignals.CardVisible(Item);}
}
