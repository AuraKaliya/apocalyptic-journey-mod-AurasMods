using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

internal sealed partial class OpeningDirectorCanvas:MonoBehaviour
{
    internal sealed class Actor
    {
        private readonly FightManager fight;
        private readonly StatusManager body;
        private readonly object physical;
        private readonly string id;
        private SpriteRenderer? renderer;
        internal Sprite? Sprite;
        internal bool FlipX,FlipY;
        internal readonly bool Friendly;
        internal Actor(FightManager fight,StatusManager body,bool friendly)
        {this.fight=fight;this.body=body;id=body.InstanceId;physical=body.fatherObject;Friendly=friendly;}
        internal bool ReadCurrent()
        {
            if(body==null||body.CurHp<=0||!fight.statuses.TryGetValue(id,out var now)||!ReferenceEquals(now,body)||
                !ReferenceEquals(body.fatherObject,physical))return false;
            // Borrow the live body, never a snapshot taken before the selected idle was bound.
            if(renderer==null)renderer=body.transform.Find("body")?.GetComponent<SpriteRenderer>();
            Sprite=renderer!=null?renderer.sprite:null;
            if(renderer==null){FlipX=FlipY=false;return true;}
            var scale=renderer.transform.lossyScale;
            FlipX=renderer.flipX^(scale.x<0);FlipY=renderer.flipY^(scale.y<0);
            return true;
        }
    }
    private IReadOnlyList<Actor> actors=Array.Empty<Actor>();
    private Func<bool>? current;
    private Action<string>? finish;
    private Image portrait=null!,top=null!,bottom=null!;
    private Texture2D? silhouetteTexture;
    private Sprite? silhouette;
    private EventSystem? eventSystem;
    private GameObject? previousFocus,blockerFocus;
    private float started,delay,enter,hold,exit,gap,deadline,barRatio;

    internal void Configure(IReadOnlyList<Actor> cast,BattleOpeningDefinition choice,Func<bool> original,Action<string> release)
    {
        actors=cast;current=original;finish=release;bool compact=cast.Count>8;
        delay=choice.StartDelaySeconds;barRatio=choice.LetterboxRatio;enter=compact?.25f:.35f;hold=compact?.15f:.45f;
        exit=compact?.25f:.35f;gap=compact?.05f:.10f;
        var canvas=gameObject.AddComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.overrideSorting=true;canvas.sortingOrder=32740;
        var group=gameObject.AddComponent<CanvasGroup>();group.interactable=true;group.blocksRaycasts=true;gameObject.AddComponent<GraphicRaycaster>();
        var blocker=CreateImage("Backdrop",new Color(.025f,.03f,.04f,.94f));blocker.raycastTarget=true;
        blockerFocus=blocker.gameObject;
        var full=blocker.rectTransform;full.anchorMin=Vector2.zero;full.anchorMax=Vector2.one;full.offsetMin=Vector2.zero;full.offsetMax=Vector2.zero;
        portrait=CreateImage("NativePortrait",Color.white);portrait.useSpriteMesh=true;portrait.preserveAspect=true;portrait.enabled=false;
        top=CreateImage("Top",Color.black);bottom=CreateImage("Bottom",Color.black);
        Bar(top.rectTransform,true);Bar(bottom.rectTransform,false);
        started=Time.unscaledTime;deadline=started+Mathf.Clamp(3+cast.Count*.85f,12,30);
    }
    private void OnEnable()
    {
        eventSystem=EventSystem.current;
        if(eventSystem==null||blockerFocus==null)return;
        previousFocus=eventSystem.currentSelectedGameObject;eventSystem.SetSelectedGameObject(blockerFocus);
    }
    private Image CreateImage(string id,Color color)
    {
        var go=new GameObject(id,typeof(RectTransform),typeof(Image));go.transform.SetParent(transform,false);
        var image=go.GetComponent<Image>();image.color=color;image.raycastTarget=false;return image;
    }
    private static void Bar(RectTransform r,bool above)
    {
        float y=above?1:0;r.anchorMin=new Vector2(0,y);r.anchorMax=new Vector2(1,y);
        r.pivot=new Vector2(.5f,y);r.sizeDelta=Vector2.zero;r.anchoredPosition=Vector2.zero;
    }
    private static bool Skip()
    {
        var keys=Keyboard.current;var pad=Gamepad.current;
        return keys!=null&&(keys.escapeKey.wasPressedThisFrame||keys.spaceKey.wasPressedThisFrame||keys.enterKey.wasPressedThisFrame||keys.numpadEnterKey.wasPressedThisFrame)||
            Mouse.current?.leftButton.wasPressedThisFrame==true||pad!=null&&(pad.buttonSouth.wasPressedThisFrame||pad.startButton.wasPressedThisFrame);
    }
    private void Update()
    {
        if(finish==null)return;
        try
        {
            if(current?.Invoke()!=true){End("OriginalWindowEnded");return;}
            float now=Time.unscaledTime,elapsed=now-started;
            if(now>=deadline){End("TimedOut");return;}
            if(elapsed>=.3f&&Skip()){End("PlayerSkipped");return;}
            if(elapsed<delay)return;
            float duration=enter+hold+exit+gap;int index=Mathf.FloorToInt((elapsed-delay)/duration);
            if(index>=actors.Count){End("Completed");return;}
            float age=elapsed-delay-index*duration;
            Draw(actors[index],age);
        }
        catch(Exception){End("RenderOrInputUnavailable");}
    }
    private void Draw(Actor actor,float age)
    {
        var rect=(RectTransform)transform;float width=rect.rect.width,height=rect.rect.height;
        if(width<=0||height<=0)return;
        if(!actor.ReadCurrent()){portrait.enabled=false;top.rectTransform.sizeDelta=bottom.rectTransform.sizeDelta=Vector2.zero;return;}
        var sprite=actor.Sprite;
        if(sprite==null){if(silhouette==null)silhouette=CreateSilhouette();sprite=silhouette;}
        float open=Mathf.SmoothStep(0,1,age/enter);
        float closing=Mathf.SmoothStep(0,1,(age-enter-hold)/exit);
        float h=Mathf.Min(height*barRatio,Mathf.Max(0,(height-21)*.5f));
        top.rectTransform.sizeDelta=bottom.rectTransform.sizeDelta=new Vector2(0,h*open*(1-closing));
        portrait.enabled=age<enter+hold+exit;
        if(!portrait.enabled)return;
        portrait.sprite=sprite;portrait.color=actor.Friendly?new Color(.88f,.95f,1,1):new Color(1,.84f,.82f,1);
        var size=sprite.bounds.size;float faceH=Mathf.Max(1,height-2*h-20);
        float faceW=faceH*size.x/Mathf.Max(.0001f,size.y);
        var p=portrait.rectTransform;p.sizeDelta=new Vector2(faceW,faceH);p.localScale=new Vector3(actor.FlipX?-1:1,actor.FlipY?-1:1,1);
        float outside=Mathf.Max(width*.65f,(width+faceW)*.5f+10),from=actor.Friendly?outside:-outside,to=-from;
        float focus=width*(actor.Friendly?-1f/6:1f/6);
        p.anchoredPosition=new Vector2(age<enter?Mathf.Lerp(from,focus,open):Mathf.Lerp(focus,to,closing),0);
    }
    private void End(string reason)
    {var callback=finish;finish=null;callback?.Invoke(reason);}
    private void OnDisable()
    {
        try
        {
            if(portrait!=null)portrait.sprite=null;
            if(eventSystem!=null&&ReferenceEquals(eventSystem,EventSystem.current)&&ReferenceEquals(eventSystem.currentSelectedGameObject,blockerFocus))
                eventSystem.SetSelectedGameObject(previousFocus!=null&&previousFocus.activeInHierarchy?previousFocus:null);
        }
        finally{End("OriginalCanvasDisabled");}
    }
    private void OnDestroy()
    {
        End("OriginalCanvasDestroyed");
        if(silhouette!=null)Object.Destroy(silhouette);
        if(silhouetteTexture!=null)Object.Destroy(silhouetteTexture);
    }
}
