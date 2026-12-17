using System;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    // Reuse the host's passive visual resources. No copied behaviours, persistent listeners or save callbacks.
    private GameObject? dialogTemplate;
    private Transform? DialogTemplate()
    {
        if(dialogTemplate==null)
        {
            try{dialogTemplate=ResourceLoader.Load<GameObject>("UI/ModalWindow",false);}
            catch(Exception e){Diag.For(log,"gui.native.unavailable")?.Write(("surface","ModalWindow"),("reason",e.GetBaseException().Message));}
        }
        return dialogTemplate!=null?dialogTemplate.transform:null;
    }
    private static void NativeImage(Image image,Transform? source,Color fallback)
    {
        var original=source!=null?source.GetComponent<Image>():null;
        if(original==null||original.sprite==null){image.color=fallback;return;}
        image.sprite=original.sprite;image.type=original.sprite.border!=Vector4.zero?Image.Type.Sliced:original.type;
        image.color=original.color;image.pixelsPerUnitMultiplier=original.pixelsPerUnitMultiplier;
    }
    private void ButtonSurface(Image fill,bool primary,bool destructive,Image? focus)
    {
        var template=DialogTemplate();
        var source=template?.Find(primary?"Buttons/Confirm/Normal/Background":"Buttons/Cancel/Normal/Background");
        var frame=template?.Find("Content/Background");
        var surface=fill.gameObject.AddComponent<ActionSurface>();
        surface.Bind(fill,focus,source,frame,destructive);
    }

    // The game's button has transparent gutters and no slice border. Long actions use a nine-slice frame.
    private sealed class ActionSurface:MonoBehaviour
    {
        private Image fill=null!;
        private Image? focus;
        private Transform? button,frame;
        private bool danger;
        private bool? wide;
        internal void Bind(Image image,Image? line,Transform? normal,Transform? large,bool destructive)
        {
            fill=image;focus=line;button=normal;frame=large;danger=destructive;
            Apply();
        }
        private void OnEnable()=>Apply();
        private void OnRectTransformDimensionsChange()=>Apply();
        private void Apply()
        {
            if(fill==null)return;
            var rect=fill.rectTransform.rect;
            bool stretch=frame!=null&&(rect.width>=312||rect.height>80);
            if(wide==stretch)return;
            wide=stretch;
            NativeImage(fill,stretch?frame:button,new Color(.31f,.245f,.37f));
            if(danger)fill.color*=new Color(1,.7f,.73f);
            if(focus!=null)Rect(focus.gameObject,stretch
                ?ViewRect.Fill:new ViewRect(.10f,.19f,.90f,.81f));
        }
    }
    private static Image Decoration(GameObject parent,string key,ViewRect position,Color color)
    {
        var child=Node(key,parent.transform);Rect(child,position);
        var image=child.AddComponent<Image>();image.color=color;image.raycastTarget=false;
        return image;
    }
    private static void NativeType(TMP_Text label,Transform? source,float size,float min)
    {
        if(source!=null&&source.GetComponent<TMP_Text>() is {} sample&&sample.font!=null)
        {
            label.font=sample.font;label.fontSharedMaterial=sample.fontSharedMaterial;
            label.color=sample.color;
        }
        else if(label.font==null&&TMP_Settings.defaultFontAsset!=null)label.font=TMP_Settings.defaultFontAsset;
        label.isOrthographic=true;
        label.fontSize=size;label.enableAutoSizing=true;label.fontSizeMin=min;label.fontSizeMax=size;
    }
    private static void FocusTint(Selectable button)
    {
        var colors=button.colors;
        colors.normalColor=new Color(.84f,.81f,.82f);
        colors.highlightedColor=colors.selectedColor=Color.white;
        colors.pressedColor=new Color(.68f,.61f,.55f);
        colors.disabledColor=new Color(.55f,.55f,.58f,.72f);
        colors.fadeDuration=.075f;button.colors=colors;
    }
    private void StyleDialog(Image background,Image emblem,TMP_Text title,string text)
    {
        var template=DialogTemplate();
        NativeImage(background,template?.Find("Content/Background"),PanelInk);
        NativeImage(emblem,template?.Find("Content/Title Bar/Icon"),PanelGold);
        emblem.preserveAspect=true;
        NativeType(title,template?.Find("Content/Title Bar/Title"),36,26);
        title.text=text;title.richText=false;title.color=PanelGold;
        title.textWrappingMode=TextWrappingModes.Normal;title.overflowMode=TextOverflowModes.Overflow;
    }

    private void DrawDialog(ChoiceRequest request,Func<string,bool> submit)
    {
        var template=DialogTemplate();
        var parts=common.Create(CommonBindings.ConfirmDialog.Asset,modal!.transform,t=>new CommonBindings.ConfirmDialog(t));
        var root=parts?.Root.gameObject??Node("Dialog",modal.transform);
        var window=(RectTransform)root.transform;
        window.anchorMin=window.anchorMax=window.pivot=Vector2.one*.5f;
        window.anchoredPosition=Vector2.zero;
        var available=((RectTransform)modal.transform).rect.size;
        float width=available.x>0?Mathf.Min(826,available.x*.89f):826;
        var theme=new ViewTheme();
        TMP_Text Label(GameObject parent,string name,string value,ViewRect box,bool center)
        {
            var obj=Node(name,parent.transform);Rect(obj,box);Text(obj,value,theme,center);
            return obj.GetComponent<TMP_Text>();
        }
        var background=parts?.Background??root.AddComponent<Image>();
        var emblem=parts?.Emblem??Decoration(root,"Emblem",new ViewRect(0,1,0,1,30,-53,56,-29),PanelGold);
        var title=parts?.Title??Label(root,"Title",request.Title,new ViewRect(0,1,1,1,70,-70,-30,-12),false);
        StyleDialog(background,emblem,title,request.Title);
        // Awake prepares TMP font metrics. Activate in this call, before the Canvas can draw or accept input.
        root.SetActive(true);
        float head=title.font==null?78:Mathf.Max(78,Mathf.Ceil(title.GetPreferredValues(title.text,width-100,Mathf.Infinity).y)+22);
        Rect(title.gameObject,new ViewRect(0,1,1,1,70,-head+8,-30,-12));
        var divider=parts?.Divider??Decoration(root,"Divider",ViewRect.Fill,new Color(.79f,.65f,.4f,.62f));
        Rect(divider.gameObject,new ViewRect(0,1,1,1,28,-head-1,-28,-head+1));
        var body=parts?.Message??Label(root,"Description",request.DialogMessage!,ViewRect.Fill,true);
        NativeType(body,template?.Find("Content/Content/Text"),28,21);
        body.richText=false;body.text=request.DialogMessage!;body.textWrappingMode=TextWrappingModes.Normal;
        body.lineSpacing=9;body.color=new Color(.965f,.927f,.85f);
        float content=body.font==null?126:Mathf.Ceil(body.GetPreferredValues(body.text,width-60,Mathf.Infinity).y)+14;
        float limit=available.y>0?available.y*.91f:900;
        window.sizeDelta=new Vector2(width,Mathf.Min(limit,Mathf.Max(322,head+118+content)));
        var box=new ViewRect(0,0,1,1,30,108,-30,-head-10);
        if(head+118+content<=limit)Rect(body.gameObject,box);
        else
        {
            var viewport=Node("MessageViewport",root.transform);Rect(viewport,box);
            viewport.AddComponent<RectMask2D>();viewport.AddComponent<Image>().color=Color.clear;
            var message=body.rectTransform;message.SetParent(viewport.transform,false);
            message.pivot=new Vector2(.5f,1);
            Rect(body.gameObject,new ViewRect(0,1,1,1,0,-content,0,0));
            var scroll=viewport.AddComponent<ScrollRect>();
            scroll.horizontal=false;scroll.viewport=(RectTransform)viewport.transform;scroll.content=message;
            scroll.movementType=ScrollRect.MovementType.Clamped;scroll.scrollSensitivity=46;
        }
        Button ActionButton(int index)
        {
            var option=request.Options[index];
            var part=index==0?parts?.Cancel:parts?.Confirm;
            var obj=part?.Root.gameObject??Node("Option/"+option.Id,root.transform);
            float span=Mathf.Min(274,width*.45f);
            Rect(obj,index==0?new ViewRect(.5f,0,.5f,0,-span,24,-10,94):new ViewRect(.5f,0,.5f,0,10,24,span,94));
            string source=index==0?"Buttons/Cancel/Normal/":"Buttons/Confirm/Normal/";
            var image=part?.Background??obj.AddComponent<Image>();
            if(part==null||common.Theme==null)ButtonSurface(image,index==1,index==1&&request.Destructive,part?.Focus);
            var button=obj.AddComponent<BoundButton>();button.targetGraphic=image;
            FocusTint(button);
            var label=part?.Label??Label(obj,"Label",option.Label,new ViewRect(0,0,1,1,16,5,-16,-5),true);
            NativeType(label,template?.Find(source+"Text"),26,18);
            label.text=option.Label;label.richText=false;label.textWrappingMode=TextWrappingModes.Normal;
            label.color=index==1&&request.Destructive?new Color(1,.72f,.59f):PanelGold;
            if(part!=null)common.Theme?.Bind(image,index==0?ControlFace.Ordinary:
                request.Destructive?ControlFace.Danger:ControlFace.Primary);
            var feedback=ControlFeedback.Mount(button,part?.Focus,part?.Selection,part?.Busy,log);
            feedback.Refresh();
            button.onClick.AddListener(()=>
            {
                if(!modalArmed||!feedback.TryActivate())return;
                bool success=submit("Option/"+option.Id);
                if(feedback!=null)feedback.Complete(success);
            });
            obj.AddComponent<ViewCancel>().CancelChoice=()=>{
                if(backFrame==Time.frameCount||!request.CanCancel)return;
                backFrame=Time.frameCount;submit("Cancel");
            };
            return button;
        }
        var first=ActionButton(0);var second=ActionButton(1);
        first.navigation=new Navigation{mode=Navigation.Mode.Explicit,selectOnRight=second};
        second.navigation=new Navigation{mode=Navigation.Mode.Explicit,selectOnLeft=first};
        ControlFeedback.Open(window);
        EventSystem.current?.SetSelectedGameObject(first.gameObject);
    }
}
