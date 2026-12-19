using System;
using Aura.Core.Api.Presentation;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private long departureSequence;
    private void InstallCardDeparture()
    {
        // In 27493125 a hand card may wait before burning. FightUI also creates a
        // disabled, short-lived visual card and calls the effect directly.
        Hook(typeof(CardItem),"$Rougamo_LeaveHandWithBurnEffect",nameof(FreezeBurn),null);
        Hook(typeof(CardItem),"$Rougamo_EffectOfBurnCard",nameof(FreezeBurn),nameof(AfterBurn));
        Hook(typeof(CardItem),"$Rougamo_EffectOfThrowCard",null,nameof(AfterThrow));
        Hook(typeof(CardItem),"$Rougamo_Init",nameof(ReusingCard),null);
    }
    private static bool Departing(Transform face)=>face.TryGetComponent<CardDeparture>(out var exit)&&exit.Active;
    private static void ReusingCard(CardItem __instance)=>Guard(_=>
    {
        if(__instance!=null&&__instance.TryGetComponent<CardDeparture>(out var exit))exit.Finish();
    });
    private static void FreezeBurn(CardItem __instance)=>Guard(h=>
    {
        if(__instance!=null&&__instance.cardcontainer!=null)h.LeaveCard(__instance.transform);
    });
    private static void AfterThrow(CardItem __instance)=>Guard(h=>
    {
        if(__instance!=null&&__instance.hasDone&&__instance.cardcontainer!=null)h.LeaveCard(__instance.transform);
    });
    private static void AfterBurn(CardItem __instance)=>Guard(h=>
    {
        if(__instance!=null&&__instance.TryGetComponent<CardDeparture>(out var exit)&&exit.Active)
        {
            exit.FollowBurn();
            h.Transition("card.burn",exit.Trace);
        }
    });

    private void LeaveCard(Transform face)
    {
        if(!face.gameObject.activeInHierarchy||Departing(face))return;
        var frame=face.Find("Front/FrontBack");
        var icon=face.Find("Front/icon");
        Binding? At(Transform? node,PresentationSlot slot)=>
            node!=null&&bound.TryGetValue((node.GetInstanceID(),slot),out var b)&&b.Node==node?b:null;
        var art=At(icon,PresentationSlot.CardArtwork);
        var edge=At(frame,PresentationSlot.CardFrame);
        var foil=At(frame,PresentationSlot.CardMaterial);
        if(art==null&&edge==null&&foil==null)return;
        var exit=face.GetComponent<CardDeparture>()??face.gameObject.AddComponent<CardDeparture>();
        string? trace=Diag.Owner(log)?.MetricsEnabled==true?"card-exit/"+(++departureSequence):null;
        exit.Trace=trace;
        // The original textures must stay leased while CardBurn reads them.
        // Stop the foil before the native code copies the last visible base texture.
        void Close(Binding? binding)
        {
            if(binding==null||!ReferenceEquals(binding.Exit,exit))return;
            binding.Exit=null;
            if(bound.TryGetValue(binding.Key,out var active)&&binding==active)Release(binding,true);
        }
        exit.Begin(()=>
        {
            try{Close(foil);}
            finally{try{Close(edge);}finally{Close(art);}}
            Diag.Owner(log)?.Measure("card.exit.end",1,0);
            Transition("card.end",trace);
        },art?.Restore!=null||edge?.Restore!=null||foil?.Restore!=null);
        if(art!=null)art.Exit=exit;
        if(edge!=null)edge.Exit=exit;
        if(foil!=null){foil.Exit=exit;ClearVisual(foil,true);}
        exit.Protect(icon,art?.WrittenTexture,frame,edge?.WrittenTexture);
        Diag.Owner(log)?.Measure("card.exit.start",1,0);
        Transition("card.start",trace);
    }
}

// Lifetime follows the visual root. CardItem.enabled is also false while merely
// dragging or displaying a remote play and cannot own the resource lifetime.
internal sealed class CardDeparture : MonoBehaviour
{
    private Action? release;
    internal string? Trace;
    private bool themed;
    private BurnProgress? burn;
    internal bool Active=>release!=null;
    internal void Begin(Action onEnd,bool themed)
    {
        if(Active)return;
        release=onEnd;this.themed=themed;
    }
    private (MeshRenderer? Renderer,Texture? Texture) art,frame;
    internal void Protect(Transform? icon,Texture? texture,Transform? edge,Texture? border)
    {
        art=(texture!=null?icon?.GetComponent<MeshRenderer>():null,texture);
        frame=(border!=null?edge?.GetComponent<MeshRenderer>():null,border);
    }
    // A pending face flip still invokes SetCardStyle from its completion and kill
    // callbacks. Let the game run InitScript and update costs, then protect only
    // our own textures on the same card, same lease and same material.
    internal Action? BeforeRepaint()
    {
        if(!Active||art.Texture==null&&frame.Texture==null)return null;
        var owner=release;
        static Action? Keep((MeshRenderer? Renderer,Texture? Texture) layer)
        {
            var renderer=layer.Renderer;
            var texture=layer.Texture;
            if(renderer==null||texture==null)return null;
            var material=renderer.sharedMaterial;
            if(material==null||material.mainTexture!=texture)return null;
            return ()=>{if(renderer!=null&&material!=null&&renderer.sharedMaterial==material&&texture!=null)
                material.mainTexture=texture;};
        }
        var a=Keep(art);var b=Keep(frame);
        return ()=>{if(ReferenceEquals(owner,release)){a?.Invoke();b?.Invoke();}};
    }
    internal void FollowBurn()
    {
        if(themed&&Active)burn=BurnProgress.Capture(transform);
    }
    private void LateUpdate()=>burn?.Synchronize();
    private void OnDisable()=>Finish();
    private void OnDestroy()=>Finish();
    internal void Finish()
    {
        var done=release;release=null;burn=null;themed=false;art=frame=default;Trace=null;
        done?.Invoke();
    }
}

// The host advances the face, frame and paper but 27493125 installs a fifth
// CardBurn material on the enchantment without tweening its _Fade.
internal sealed class BurnProgress
{
    private readonly MeshRenderer source,seal;
    private readonly Material driver,follower;
    private float last;
    private bool detached;
    private BurnProgress(MeshRenderer source,MeshRenderer seal,Material driver,Material follower)
    {
        this.source=source;this.seal=seal;this.driver=driver;this.follower=follower;last=follower.GetFloat("_Fade");
    }
    internal static BurnProgress? Capture(Transform root)
    {
        var source=root.Find("Front/icon")?.GetComponent<MeshRenderer>();
        var seal=root.Find("Front/Icons/Ench/Item")?.GetComponent<MeshRenderer>();
        if(source==null||seal==null||!seal.gameObject.activeInHierarchy)return null;
        var driver=source.sharedMaterial;var follower=seal.sharedMaterial;
        if(driver==null||follower==null||driver==follower||driver.shader!=follower.shader||
            !driver.HasProperty("_Fade")||!driver.HasProperty("_startY")||!driver.HasProperty("_canvasScale"))return null;
        return new BurnProgress(source,seal,driver,follower);
    }
    internal void Synchronize()
    {
        if(detached)return;
        if(source==null||seal==null||!driver||!follower||source.sharedMaterial!=driver||seal.sharedMaterial!=follower||
            follower.GetFloat("_Fade")!=last){detached=true;return;}
        float fade=driver.GetFloat("_Fade");
        if(fade==last)return;
        follower.SetFloat("_Fade",fade);
        last=fade;
    }
}
