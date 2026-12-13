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
    private void DrawDialog(ChoiceRequest request,Action<string> submit)
    {
        var template=DialogTemplate();
        var root=Node("Dialog",modal!.transform);
        var window=(RectTransform)root.transform;
        window.anchorMin=window.anchorMax=Vector2.one*.5f;
        var available=((RectTransform)modal.transform).rect.size;
        window.sizeDelta=new Vector2(available.x>0?Mathf.Min(826,available.x*.89f):826,322);
        var background=root.AddComponent<Image>();
        NativeImage(background,template?.Find("Content/Background"),new Color(.045f,.038f,.15f,.996f));
        var gold=new Color(.94f,.82f,.56f);
        var theme=new ViewTheme();
        TMP_Text Label(GameObject parent,string name,string value,ViewRect box,string path,float size,bool center)
        {
            var obj=Node(name,parent.transform);Rect(obj,box);Text(obj,value,theme,center);
            var label=obj.GetComponent<TMP_Text>();
            NativeType(label,template?.Find(path),size,18);
            label.textWrappingMode=TextWrappingModes.Normal;
            return label;
        }
        var emblem=Decoration(root,"Emblem",new ViewRect(0,1,0,1,30,-53,56,-29),gold);
        NativeImage(emblem,template?.Find("Content/Title Bar/Icon"),gold);emblem.preserveAspect=true;
        var title=Label(root,"Title",request.Title,new ViewRect(0,1,1,1,70,-70,-30,-12),"Content/Title Bar/Title",32,false);
        title.color=gold;
        Decoration(root,"Divider",new ViewRect(0,1,1,1,28,-79,-28,-77),new Color(.79f,.65f,.4f,.62f));
        var body=Label(root,"Description",request.DialogMessage!,new ViewRect(0,0,1,1,30,108,-30,-88),"Content/Content/Text",27,true);
        body.lineSpacing=12;body.color=new Color(.965f,.927f,.85f);
        Button ActionButton(int index)
        {
            var option=request.Options[index];
            var obj=Node("Option/"+option.Id,root.transform);
            float span=Mathf.Min(253,window.sizeDelta.x*.45f);
            Rect(obj,index==0?new ViewRect(.5f,0,.5f,0,-span,24,-10,94):new ViewRect(.5f,0,.5f,0,10,24,span,94));
            string source=index==0?"Buttons/Cancel/Normal/":"Buttons/Confirm/Normal/";
            var image=obj.AddComponent<Image>();
            NativeImage(image,template?.Find(source+"Background"),new Color(.29f,.22f,.34f));
            var button=obj.AddComponent<Button>();button.targetGraphic=image;
            FocusTint(button);
            var label=Label(obj,"Label",option.Label,new ViewRect(0,0,1,1,16,5,-16,-5),source+"Text",26,true);
            label.color=index==1&&request.Destructive?new Color(1,.69f,.55f):gold;
            button.onClick.AddListener(()=>submit("Option/"+option.Id));
            obj.AddComponent<ViewCancel>().CancelChoice=()=>{
                if(backFrame==Time.frameCount||!request.CanCancel)return;
                backFrame=Time.frameCount;submit("Cancel");
            };
            return button;
        }
        var first=ActionButton(0);var second=ActionButton(1);
        first.navigation=new Navigation{mode=Navigation.Mode.Explicit,selectOnRight=second};
        second.navigation=new Navigation{mode=Navigation.Mode.Explicit,selectOnLeft=first};
        EventSystem.current?.SetSelectedGameObject(first.gameObject);
    }
}
