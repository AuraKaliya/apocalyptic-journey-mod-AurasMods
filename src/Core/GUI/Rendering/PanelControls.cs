using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private Transform? SettingsArt(string path)=>nativeSlots.SettingsSession.Template(path);
    private const string NativeCheck="Screen Setting/Back/窗口设置/togglegroup/窗口/Check";
    private const string NativeSlider="Volume Setting/Back/音乐音量/slider/";
    private static readonly Color PanelGold=new(.94f,.84f,.61f);
    private static readonly Color PanelInk=new(.045f,.035f,.14f,.99f);
    private void StylePanel(ViewComponent node,HorizontalOrVerticalLayoutGroup layout,Image background,bool settings)
    {
        if(node.Resource=="settings.caption")
        {
            background.color=Color.clear;layout.padding=new RectOffset(2,4,1,1);layout.spacing=3;
            return;
        }
        if(node.Kind==ComponentKind.Column)
        {
            NativeImage(background,settings?SettingsArt("Screen Setting/Back"):DialogTemplate()?.Find("Content/Background"),PanelInk);
            layout.padding=new RectOffset(13,13,11,11);layout.spacing=6;
        }
        else if(node.Kind==ComponentKind.Scroll)
        {
            layout.padding=new RectOffset(4,4,4,6);layout.spacing=settings?6:5;
            background.color=new Color(.023f,.02f,.105f,.57f);
        }
        else
        {
            bool field=node.Resource=="settings.row";
            background.color=field?new Color(.18f,.15f,.29f,.56f):Color.clear;
            layout.padding=field?new RectOffset(11,9,7,7):new RectOffset(0,0,1,1);
            layout.spacing=8;
            layout.childAlignment=TextAnchor.MiddleLeft;
            layout.childForceExpandHeight=false;
        }
    }
    private void DrawSection(GameObject obj,ViewComponent node,ViewTheme theme,LayoutElement size,bool settings)
    {
        bool heading=node.Resource=="settings.heading";
        size.minWidth=0;size.preferredWidth=0;
        size.minHeight=size.preferredHeight=heading?54:43;
        var plate=obj.AddComponent<Image>();plate.raycastTarget=false;
        NativeImage(plate,settings?SettingsArt("Screen Setting/description"):null,
            heading?new Color(.17f,.12f,.24f,.85f):Color.clear);
        var label=Node("Label",obj.transform);
        Rect(label,new ViewRect(0,0,1,1,15,3,-10,-2));Text(label,node.Text,theme,false);
        var text=label.GetComponent<TMP_Text>();
        NativeType(text,null,heading?29:23,17);text.fontStyle=FontStyles.Bold;
        text.color=PanelGold;text.textWrappingMode=TextWrappingModes.NoWrap;
        text.overflowMode=TextOverflowModes.Ellipsis;
        if(plate.sprite==null)
        {
            Decoration(obj,"Marker",new ViewRect(0,.19f,0,.81f,2,0,6,0),PanelGold);
            Decoration(obj,"Underline",new ViewRect(0,0,1,0,2,0,-2,1),new Color(.75f,.61f,.37f,.64f));
        }
    }
    private static void StyleBody(TMP_Text label,ViewComponent node,LayoutElement size,bool settings)
    {
        bool hint=node.Resource=="settings.hint";
        bool name=node.Resource=="settings.name";
        size.minWidth=0;size.preferredWidth=0;
        size.minHeight=hint?22:name?27:settings?31:32;
        label.textWrappingMode=TextWrappingModes.Normal;
        label.fontSize=hint?18:name?23:21;
        label.color=hint?new Color(.8f,.78f,.82f):name?PanelGold:new Color(.94f,.903f,.81f);
        label.margin=new Vector4(3,0,3,0);
        // Keep TMP's measured preferred height. The enclosing list fits wrapped lines, even after an in-place edit.
        label.gameObject.AddComponent<FloatingCaptionLayout>().Caption=label;
    }
    private void StyleAction(ViewComponent node,Button button,Image fill,TMP_Text label,LayoutElement size)
    {
        size.minWidth=0;size.preferredWidth=0;size.preferredHeight=size.minHeight;
        FocusTint(button);
        if(IsCategory(node))
        {
            size.minHeight=size.preferredHeight=52;
            NativeType(label,null,22,17);label.textWrappingMode=TextWrappingModes.NoWrap;
            Decoration(button.gameObject,"Selection",new ViewRect(0,.11f,0,.89f,1,0,5,0),PanelGold);
            return;
        }
        bool toggle=node.Resource is "settings.toggle.on" or "settings.toggle.off";
        if(toggle)
        {
            fill.color=new Color(.23f,.19f,.33f);
            var box=Decoration(button.gameObject,"Check",new ViewRect(0,.5f,0,.5f,12,-13,38,13),PanelGold);
            NativeImage(box,SettingsArt(NativeCheck),PanelGold);
            if(node.Resource=="settings.toggle.on")
            {
                var mark=Decoration(button.gameObject,"Checkmark",new ViewRect(0,.5f,0,.5f,4,-12,49,25),new Color(.44f,.29f,.21f));
                NativeImage(mark,SettingsArt(NativeCheck+"/Checkmark"),new Color(.46f,.27f,.17f));
                if(mark.sprite==null)Rect(mark.gameObject,new ViewRect(0,.5f,0,.5f,16,-9,34,9));
            }
            else if(box.sprite==null)
                Decoration(button.gameObject,"Empty",new ViewRect(0,.5f,0,.5f,15,-10,35,10),PanelInk);
            label.margin=new Vector4(42,0,5,0);
        }
        else
        {
            NativeImage(fill,DialogTemplate()?.Find("Buttons/Confirm/Normal/Background"),new Color(.31f,.245f,.37f));
            label.margin=new Vector4(9,2,9,2);
        }
        label.color=PanelGold;label.fontSize=21;
        label.textWrappingMode=TextWrappingModes.Normal;
        button.gameObject.AddComponent<FloatingCaptionLayout>().Caption=label;
    }
    private void StyleInput(TMP_InputField field,Image background,LayoutElement size,GameObject viewport)
    {
        size.minWidth=0;size.preferredWidth=0;size.preferredHeight=size.minHeight;
        background.color=new Color(.048f,.038f,.145f);
        var frame=Decoration(field.gameObject,"Frame",new ViewRect(0,0,1,0,0,0,0,2),PanelGold);
        var slider=SettingsArt(NativeSlider+"frame");
        if(slider!=null)
        {
            Stretch(frame.gameObject);NativeImage(frame,slider,Color.clear);
        }
        Rect(viewport,new ViewRect(0,0,1,1,10,0,-9,0));
        field.textComponent.textWrappingMode=TextWrappingModes.NoWrap;
        field.customCaretColor=true;field.caretColor=PanelGold;
        field.selectionColor=new Color(.63f,.45f,.26f,.61f);
        FocusTint(field);
    }
    private void StyleSlider(ViewSlider slider,Image area,Image rail,Image handle,GameObject travel)
    {
        area.color=Color.clear;
        Rect(rail.gameObject,new ViewRect(0,.5f,1,.5f,0,-15,0,15));
        NativeImage(rail,SettingsArt(NativeSlider+"Background"),new Color(.17f,.14f,.27f));
        var gauge=Decoration(area.gameObject,"Fill",new ViewRect(0,.5f,1,.5f,0,-15,0,15),PanelGold);
        NativeImage(gauge,SettingsArt(NativeSlider+"Fill Area/Fill"),PanelGold);
        slider.fillRect=gauge.rectTransform;
        var frame=Decoration(area.gameObject,"Frame",new ViewRect(0,.5f,1,.5f,0,-15,0,15),Color.clear);
        NativeImage(frame,SettingsArt(NativeSlider+"frame"),Color.clear);
        Rect(travel,new ViewRect(0,.5f,1,.5f,13,-16,-13,16));travel.transform.SetAsLastSibling();
        handle.rectTransform.sizeDelta=new Vector2(30,0);
        NativeImage(handle,SettingsArt(NativeSlider+"Handle Slide Area/Handle"),PanelGold);
        handle.preserveAspect=true;FocusTint(slider);
    }

    // Borrow a native sprite, never its entire atlas. One frame source per job step. Cache only for this mounted window.
    private void DrawNativePortrait(Widget widget,ViewTheme theme)
    {
        var node=widget.Data;
        var obj=widget.Object;
        var binding=widget.Binding;
        var key=(binding.View.Id,binding.Context.Scope);
        var tree=mounted[key];
        var picture=Node("Portrait",obj.transform);Stretch(picture);
        var image=picture.AddComponent<Image>();image.raycastTarget=false;image.preserveAspect=true;image.enabled=false;
        void Apply(Sprite sprite)
        {
            tree.Portraits[node.Resource]=sprite;
            image.sprite=sprite;image.enabled=true;
        }
        if(tree.Portraits.TryGetValue(node.Resource,out var existing)&&existing!=null){Apply(existing);return;}
        if(!Api.Content.GameMedia.TryResolveAddress("game:sprite/"+node.Resource,out _,out string folder))
        {Text(obj,node.Text,theme,true);return;}
        var poses=new[]{"Dict","Map","Idle"};
        int index=0;
        bool LivePortrait()=>obj!=null&&!widget.Retired&&mounted.TryGetValue(key,out var live)&&live==tree&&
            live.Widgets.TryGetValue(node.Key,out var current)&&current==widget;
        bool Load()
        {
            string pose=poses[index++];
            try
            {
                var sprite=ResourceLoader.LoadAll<Sprite>(folder.TrimEnd('/')+"/"+pose)?.FirstOrDefault(s=>s!=null);
                if(sprite!=null){Apply(sprite);return true;}
            }
            catch(Exception ex){Diag.For(log,"view.media-unavailable")?.Write(("resource",node.Resource),("pose",pose),("reason",ex.GetBaseException()));}
            if(index<poses.Length)return false;
            Text(obj,node.Text,theme,true);return true;
        }
        if(!FrameWork.Enqueue("view.portrait/"+obj.GetInstanceID(),Load,LivePortrait))Text(obj,node.Text,theme,true);
    }
}
