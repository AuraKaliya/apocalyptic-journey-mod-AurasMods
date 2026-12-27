using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using Aura.Core.Hosting;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    // A preview borrows table art. Creating a live card here would execute its initialization.
    private void DrawSelectionArt(GameObject obj,TMP_Text text,LayoutElement size,SelectionArtwork artwork,Widget? widget)
    {
        var choice=widget==null?choices.Active:null;
        var owner=widget?.Binding.Owner??choice?.Owner;
        if(owner==null)return;
        var scope=widget?.Binding.Context.Scope??choice!.Parent;
        var tree=widget==null?null:mounted[(widget.Binding.View.Id,scope)];
        if(widget!=null&&IsTile(widget.Data))
        {
            BindTileArtwork(tree!,widget,artwork);
            return;
        }
        if(tree!=null)tree.Illustrated=true;
        var images=widget==null?(choiceArt??=new GuiResourceSet<string,Sprite>()):
            (widget.SelectionArt??=new GuiResourceSet<string,Sprite>());
        bool Current()=>obj!=null&&(widget==null?modal!=null&&choice==choices.Active&&choiceArt==images:
            !widget.Retired&&tree!.Widgets.TryGetValue(widget.Data.Key,out var live)&&live==widget);
        bool Load()
        {
            if(!Current())return true;
            try
            {
                var sprite=images.Get((artwork.UseTableIcon?"table/":"")+artwork.Kind+"/"+artwork.Definition+"/"+artwork.CreatorResource,_=>AcquireArtwork(owner,scope,artwork));
                if(sprite==null||!Current())return true;
                if(widget?.Data.Placement!=null)
                {
                    InventoryLayout.Illustrate((RectTransform)obj.transform,sprite);
                    return true;
                }
                if(artwork.UseTableIcon)
                {
                    StudioFinishing.Illustrate((RectTransform)obj.transform,sprite);
                    return true;
                }
                var part=Node("Illustration",obj.transform);
                var rect=(RectTransform)part.transform;
                rect.anchorMin=rect.anchorMax=new Vector2(0,.5f);
                rect.pivot=new Vector2(0,.5f);rect.anchoredPosition=new Vector2(12,0);rect.sizeDelta=new Vector2(52,52);
                var image=part.AddComponent<Image>();image.raycastTarget=false;image.preserveAspect=true;image.sprite=sprite;
                text.margin=new Vector4(72,4,widget?.Data.Waiting==true?32:12,4);
                LayoutRebuilder.MarkLayoutForRebuild((RectTransform)obj.transform);
            }
            catch(Exception error)
            {Diag.For(log,"gui.selection.image")?.Write(("subject",artwork.Definition),("reason",error.GetBaseException()));}
            return true;
        }
        if(widget?.Data.Placement==null)
        {
            size.minHeight=Mathf.Max(size.minHeight,66);
            text.alignment=TextAlignmentOptions.MidlineLeft;
        }
        FrameWork.Enqueue("gui.selection/"+obj.GetInstanceID(),Load,Current,
            widget==null?FramePriority.Interaction:FramePriority.Visible);
    }

    private ResourceLease<Sprite>? AcquireArtwork(SessionAccess owner,ScopeRef scope,SelectionArtwork artwork)
    {
        if(!owner.CheckRead(scope).IsSuccess)return null;
        if(artwork.CreatorResource is {} creative)return appearances.Resources.RecreationSprite(creative,artwork.Definition);
        if(artwork.Kind is ContentKind.Career or ContentKind.Partner)
        {
            var use=artwork.Kind==ContentKind.Career?ResourceUse.Avatar:ResourceUse.FamiliarAvatar;
            var result=appearances.ResolveAppearance(owner,scope,new CharacterAppearance(artwork.Definition,use));
            if(!result.IsSuccess||result.Value.Image is not {} name)return null;
            var source=resource(owner,name,scope);
            return source.IsSuccess?appearances.Resources.Sprite(source.Value):null;
        }
        var type=artwork.Kind switch{ContentKind.Card=>DataType.Card,ContentKind.CardPack=>DataType.CardPack,
            ContentKind.Relic=>DataType.Relic,_=>DataType.Bless};
        var row=GameConfigManager.Instance?.AllowedRow(type,artwork.Definition);
        if(row==null)return null;
        var icon=row.TryGetValue("Icon",out var path)?path:"";
        if(type==DataType.Card&&!artwork.UseTableIcon)return CardArt(scope,artwork.Definition,icon);
        if(artwork.UseTableIcon&&!appearances.Resources.AllowsProofImage(icon))return null;
        return string.IsNullOrWhiteSpace(icon)?null:appearances.Resources.TableSprite(icon);
    }
    private ResourceLease<Sprite>? CardArt(ScopeRef scope,string id,string icon)
    {
        foreach(var option in appearances.PersonalAssets(scope,PresentationSlot.CardArtwork,id))
            try{return appearances.Resources.Sprite(option.Path);}
            catch(Exception ex){Diag.For(log,"gui.selection.artwork")?.Write(("subject",id),("reason",ex.GetBaseException()));}
        return string.IsNullOrWhiteSpace(icon)?null:appearances.Resources.TableSprite(icon);
    }

    // The window holds a recent page and at most one predicted page. Neither grants permission to bind.
    private sealed class SelectionCache : IDisposable
    {
        internal const int PageSize=10;
        internal readonly ArtworkHistory<int,Sprite> History=new(PageSize,16L*1024*1024);
        internal readonly string Job;
        internal SelectionArtwork[] Hints=Array.Empty<SelectionArtwork>();
        internal bool Scheduled,Completed;
        internal int Next;
        internal SelectionCache(int id)=>Job="gui.adjacent/"+id;

        internal void Keep(string target,ResourceLease<Sprite> lease,bool predicted)
        {
            if(!lease.Active||!lease.Value||!lease.Value.texture){lease.Dispose();return;}
            var texture=lease.Value.texture;
            long bytes=UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(texture);
            if(bytes<=0)
            {
                bytes=(long)texture.width*texture.height*4;
                if(texture.mipmapCount>1)bytes+=bytes/3;
                if(texture.isReadable)bytes*=2;
            }
            History.Retain(target,texture.GetInstanceID(),lease,bytes,predicted);
        }

        public void Dispose()
        {
            FrameWork.Cancel(Job);
            History.Dispose();
        }
    }

    private void BindTileArtwork(Mounted tree,Widget widget,SelectionArtwork art)
    {
        if(widget.Data.Placement?.Style=="Card")tree.Images??=new SelectionCache(tree.Root.GetInstanceID());
        var revision=++widget.ArtRevision;
        long catalog=resourceRevision();
        var job="gui.tile/"+widget.Object.GetInstanceID();
        widget.ArtJob=job;
        bool Current()=>!widget.Retired&&widget.ArtRevision==revision&&widget.Object!=null&&
            tree.Widgets.TryGetValue(widget.Data.Key,out var active)&&active==widget&&
            views.IsCurrent(widget.Binding)&&resourceRevision()==catalog;
        bool Load()
        {
            ResourceLease<Sprite>? lease=null;
            try
            {
                if(!Current())return true;
                var scope=widget.Binding.Context.Scope;
                if(art.Kind==ContentKind.Card&&widget.Object.TryGetComponent<CardDisplay>(out var card)&&
                    widget.Binding.Owner.CheckRead(scope).IsSuccess&&GameConfigManager.Instance.AllowedRow(DataType.Card,art.Definition)!=null)
                {
                    widget.Layers?.Dispose();
                    widget.Layers=new CardLayers(card);
                    widget.Layers.Bind(appearances,scope,art.Definition,widget.Data.Placement!,
                        ex=>Diag.For(log,"gui.card.layer")?.Write(("subject",art.Definition),("reason",ex.GetBaseException())));
                }
                lease=AcquireArtwork(widget.Binding.Owner,scope,art);
                if(lease==null||!lease.Active||!lease.Value||!Current())return true;
                if(art.Kind==ContentKind.Card&&lease.Value.texture)
                    tree.Images?.History.InUse(lease.Value.texture.GetInstanceID());
                InventoryLayout.Illustrate((RectTransform)widget.Object.transform,lease.Value);
                widget.Illustration=lease;lease=null;
            }
            catch(Exception error)
            {Diag.For(log,"gui.selection.image")?.Write(("subject",art.Definition),("reason",error.GetBaseException()));}
            finally
            {
                lease?.Dispose();
                if(widget.ArtRevision==revision)
                {
                    widget.ArtJob=null;
                    if(widget.Data.Placement?.Style=="Card")tree.Images?.History.Complete(art.Definition);
                }
            }
            return true;
        }
        var priority=widget.Data.Placement?.Inspecting==true?FramePriority.Interaction:FramePriority.Visible;
        if(!FrameWork.Enqueue(job,Load,priority:priority))widget.ArtJob=null;
    }

    private static void ReleaseIllustration(Widget w,Mounted? tree,ViewComponent? previous=null)
    {
        ++w.ArtRevision;
        w.Layers?.Dispose();w.Layers=null;
        if(w.ArtJob!=null){FrameWork.Cancel(w.ArtJob);w.ArtJob=null;}
        var lease=w.Illustration;w.Illustration=null;
        if(lease==null)return;
        var old=previous??w.Data;
        if(tree!=null&&old.Placement is { Style:"Card" }&&tree.Root!=null&&old.Artwork!=null)
            (tree.Images??=new SelectionCache(tree.Root.GetInstanceID())).Keep(old.Artwork.Definition,lease,false);
        else lease.Dispose();
    }

    private void InvalidateTileImages(Mounted tree,bool rebind)
    {
        tree.Images?.Dispose();
        tree.Images=null;
        foreach(var widget in tree.Widgets.Values)
        {
            if(widget.Object==null||!IsTile(widget.Data)||widget.Data.Artwork is not {} art)continue;
            widget.Object.GetComponent<InventoryPosition>().Show(null);
            ReleaseIllustration(widget,null);
            if(rebind)BindTileArtwork(tree,widget,art);
        }
        if(rebind)PlanAdjacent(tree);
    }

    private void PlanAdjacent(Mounted tree)
    {
        if(tree.Images?.History.Pending>0)
            tree.Images.History.Prepare(tree.Widgets.Values.Where(w=>w.ArtJob!=null&&w.Data.Placement?.Style=="Card")
                .Select(w=>w.Data.Artwork!.Definition));
        var hints=tree.Instance.Components.Values.FirstOrDefault(n=>n.AdjacentArtwork.Count!=0)?.AdjacentArtwork;
        if(hints==null&&tree.Images==null)return;
        var cache=tree.Images??=new SelectionCache(tree.Root.GetInstanceID());
        var wanted=hints?.Take(SelectionCache.PageSize).ToArray()??Array.Empty<SelectionArtwork>();
        bool same=cache.Hints.Length==wanted.Length&&cache.Hints.Select((x,i)=>x.Definition==wanted[i].Definition).All(equal=>equal);
        if(same&&(cache.Scheduled||cache.Completed))return;
        FrameWork.Cancel(cache.Job);
        if(!same){cache.Next=0;cache.Completed=false;}
        cache.Hints=wanted;
        var revision=resourceRevision();
        bool Live()=>tree.Root!=null&&cache.Hints==wanted&&resourceRevision()==revision&&views.IsCurrent(tree.Instance);
        bool Step()
        {
            // A page turn can consume a prediction. Wait for its higher-priority leases before releasing leftovers.
            if(!Live()){if(cache.Hints==wanted)cache.Scheduled=false;return true;}
            if(tree.Widgets.Values.Any(w=>w.ArtJob!=null))return false;
            if(cache.Next==0)cache.History.CancelPrediction();
            if(wanted.Length==0){cache.Completed=true;cache.Scheduled=false;return true;}
            var hint=wanted[cache.Next];
            ResourceLease<Sprite>? lease=null;
            try
            {
                lease=AcquireArtwork(tree.Instance.Owner,tree.Instance.Context.Scope,hint);
                if(lease!=null&&Live()){cache.Keep(hint.Definition,lease,true);lease=null;}
            }
            catch(Exception e)
            {Diag.For(log,"gui.selection.prefetch")?.Write(("subject",hint.Definition),("reason",e.GetBaseException()));}
            finally {lease?.Dispose();}
            if(cache.Hints!=wanted)return true;
            if(!Live()){cache.Scheduled=false;return true;}
            cache.Completed=++cache.Next>=wanted.Length;
            cache.Scheduled=!cache.Completed;
            return cache.Completed;
        }
        cache.Scheduled=FrameWork.Enqueue(cache.Job,Step,priority:FramePriority.Prefetch);
    }
}
