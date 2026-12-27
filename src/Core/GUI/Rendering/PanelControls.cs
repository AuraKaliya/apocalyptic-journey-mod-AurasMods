using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.GUI;
using Aura.Core.Hosting;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private static bool UsesPanelControls(ViewHost.Instance? binding)=>
        binding?.Root.Resource==GuiControls.WorkspaceLayout||
        binding?.View.Definition.Mount.Surface==ViewSurface.FloatingDetail||
        binding?.View.Definition.WindowKind==GuiWindowKind.MapWindow;

    // Applied on both initial mount and keyed replacement. Width is allocated before TMP measures wrapped heights.
    private static void SizePanelChild(ViewComponent parent,GameObject item,ViewComponent child,int index)
    {
        if(StudioLayout.IsRegion(parent.Resource))
        {
            StudioLayout.Cell(parent.Resource,item,index,child.Kind==ComponentKind.Text,child.Text);
            return;
        }
        if(ToolCardSurface.Cell(parent.Resource,item,index,
            child.Resource=="tool.identity"&&child.Children.Any(c=>c.Resource=="tool.disclosure"),
            child.ActionRole==GuiActionRole.Switch))return;
        if(IsSettingsRow(parent)){SizeSettingsCell(item,child,index);return;}
        bool cell=parent.Kind==ComponentKind.Row&&parent.Resource==GuiControls.TableLayout;
        if(!cell&&(parent.Kind!=ComponentKind.Column||parent.Resource!=GuiControls.WorkspaceLayout))return;
        if(!item.TryGetComponent<LayoutElement>(out var size))size=item.AddComponent<LayoutElement>();
        size.layoutPriority=Math.Max(size.layoutPriority,4);
        if(cell)
        {
            size.minWidth=size.preferredWidth=0;
            size.flexibleWidth=1;
        }
        else
        {
            size.flexibleHeight=index==1?1:0;
            if(index==1&&(child.Kind==ComponentKind.SplitColumns||StudioLayout.IsRegion(child.Resource)||child.Kind is ComponentKind.Diagram or ComponentKind.PixelCanvas))size.minHeight=size.preferredHeight=48;
        }
    }
    private Transform? SettingsArt(string path)=>nativeSlots.SettingsSession.Template(path);
    private const string NativeCheck="Screen Setting/Back/窗口设置/togglegroup/窗口/Check";
    private const string NativeSlider="Volume Setting/Back/音乐音量/slider/";
    private static readonly Color PanelGold=new(.94f,.84f,.61f);
    private static readonly Color PanelInk=new(.045f,.035f,.14f,.99f);
    private void StylePanel(ViewComponent node,HorizontalOrVerticalLayoutGroup layout,Image background,bool settings)
    {
        if(ToolCardSurface.Panel(node.Resource,layout,background,
            node.Resource is "tool.card" or "tool.details"?common.Theme:null))
        {
            if(layout is AdaptiveSettingsRow tool)
            {
                tool.ToolHeader=node.Resource=="tool.header";
                tool.ToolActions=node.Resource=="tool.actions";
            }
            return;
        }
        if(node.Resource=="settings.caption")
        {
            background.color=Color.clear;layout.padding=new RectOffset(2,4,1,1);layout.spacing=3;
            return;
        }
        if(node.Kind==ComponentKind.Column)
        {
            NativeImage(background,settings?SettingsArt("Screen Setting/Back"):DialogTemplate()?.Find("Content/Background"),PanelInk);
            layout.padding=settings?new RectOffset(16,16,16,16):new RectOffset(13,13,11,11);
            layout.spacing=settings?8:6;
        }
        else if(node.Kind==ComponentKind.Scroll)
        {
            layout.padding=new RectOffset(4,4,4,6);layout.spacing=settings?8:5;
            background.color=new Color(.023f,.02f,.105f,.57f);
        }
        else
        {
            bool field=node.Resource is "settings.row" or "settings.resource";
            background.color=Color.clear;
            layout.padding=field?new RectOffset(12,12,6,6):new RectOffset(0,0,1,1);
            layout.spacing=8;
            if(layout is AdaptiveSettingsRow adaptive)
            {
                adaptive.ResourceSelector=node.Resource=="settings.resource";
                adaptive.childForceExpandWidth=false;
            }
            layout.childAlignment=TextAnchor.MiddleLeft;
            layout.childForceExpandHeight=false;
        }
    }
    private void DrawSection(GameObject obj,ViewComponent node,ViewTheme theme,LayoutElement size,CommonControls.Parts? parts)
    {
        bool heading=node.Resource=="settings.heading";
        size.minWidth=size.preferredWidth=0;
        size.minHeight=size.preferredHeight=heading?56:48;
        var plate=parts?.Background??obj.AddComponent<Image>();plate.raycastTarget=false;
        if(heading&&(parts==null||common.Theme==null))
        {
            NativeImage(plate,DialogTemplate()?.Find("Content/Background"),PanelInk);
            if(plate.sprite!=null)plate.color*=new Color(.74f,.71f,.80f);
        }
        else plate.color=Color.clear;
        var label=parts?.Caption?.gameObject??Node("Label",obj.transform);
        if(parts==null)Rect(label,new ViewRect(0,0,1,1,16,4,-12,-4));
        Text(label,node.Text,theme,false);
        var text=label.GetComponent<TMP_Text>();
        NativeType(text,null,heading?32:26,heading?26:22);
        text.fontStyle=heading?FontStyles.Bold:FontStyles.Normal;
        text.color=heading?PanelGold:new Color32(215,194,158,255);
        text.textWrappingMode=TextWrappingModes.Normal;text.overflowMode=TextOverflowModes.Overflow;
        if(parts!=null)common.Theme?.Bind(plate,heading?ControlFace.Heading:ControlFace.Section);
        obj.AddComponent<FloatingCaptionLayout>().Caption=text;
    }
    private static void StyleBody(TMP_Text label,ViewComponent node,LayoutElement size,bool settings)
    {
        bool hint=node.Resource=="settings.hint";
        bool name=node.Resource=="settings.name";
        size.minWidth=0;size.preferredWidth=0;
        size.minHeight=hint?22:name?27:settings?31:32;
        label.textWrappingMode=TextWrappingModes.Normal;
        label.fontSize=hint?19:name?23:22;
        label.color=hint?new Color(.8f,.78f,.82f):name?PanelGold:new Color(.94f,.903f,.81f);
        label.margin=new Vector4(3,0,3,0);
        // Keep TMP's measured preferred height. The enclosing list fits wrapped lines, even after an in-place edit.
        label.gameObject.AddComponent<FloatingCaptionLayout>().Caption=label;
    }
    private ControlFeedback StyleAction(ViewComponent node,Button button,Image fill,TMP_Text label,
        LayoutElement size,CommonControls.Parts? parts,Widget? widget)
    {
        size.minWidth=size.preferredWidth=0;
        size.minHeight=size.preferredHeight=node.ControlSize switch
        {
            GuiControlSize.Compact=>CommonSkin.Small,GuiControlSize.Large=>CommonSkin.Large,_=>CommonSkin.Standard
        };
        label.textWrappingMode=TextWrappingModes.Normal;
        label.overflowMode=TextOverflowModes.Overflow;
        label.fontSize=node.ControlSize switch {GuiControlSize.Compact=>22,GuiControlSize.Large=>26,_=>24};
        label.color=PanelGold;
        if(node.Resource=="diagram.group"||node.Resource.StartsWith("diagram.item/",StringComparison.Ordinal))
        {
            bool heading=node.Resource=="diagram.group";
            DiagramPaletteStyle.Apply(button.gameObject,heading?"":node.Resource.Substring("diagram.item/".Length),heading,node.Selected);
            if(heading&&widget!=null)widget.Toggle=expanded=>DiagramPaletteStyle.Point(button.gameObject,expanded);
            var palette=ControlFeedback.Mount(button,parts?.Focus,parts?.Selection,parts?.Busy,log);
            palette.Refresh(node.Selected,node.Waiting);
            return palette;
        }
        string glyph=node.ControlSlot switch
        {
            ViewComponent.Slot.Decrease=>"tool.decrease",ViewComponent.Slot.Increase=>"tool.increase",
            ViewComponent.Slot.Unlimited=>"tool.limit",_=>node.Resource
        };
        var art=parts!=null?common.Theme:null;
        if(art!=null&&glyph is "tool.limit" or "tool.decrease" or "tool.increase")
        {
            var face=glyph=="tool.limit"?ControlFace.Check:glyph=="tool.increase"?ControlFace.Increase:ControlFace.Decrease;
            art.Bind(fill,face,node.Selected);
            var stepFeedback=ControlFeedback.Mount(button,parts?.Focus,log:log);
            stepFeedback.Refresh(node.Selected,node.Waiting);
            return stepFeedback;
        }
        if(glyph is "tool.disclosure" or "tool.restore" or "tool.gear" or "tool.entry" or "tool.launch" or "tool.limit" or "tool.decrease" or "tool.increase")
        {
            var symbol=ToolCardSurface.Symbol(fill,label,glyph,node.Selected,art);
            if(widget!=null&&glyph=="tool.disclosure")widget.Toggle=show=>ToolCardSurface.Point(symbol,show);
            if(widget!=null&&glyph=="tool.limit")widget.Toggle=selected=>ToolCardSurface.Limit(symbol,selected);
            var glyphFeedback=ControlFeedback.Mount(button,parts?.Focus,parts?.Selection,parts?.Busy,log,
                kind:FeedbackKind.Checkbox,frame:symbol,label:label.gameObject.activeSelf?label:null);
            glyphFeedback.Refresh(node.Selected,node.Waiting);
            return glyphFeedback;
        }
        bool standalone=node.ActionRole==GuiActionRole.Switch&&!button.transform.parent.TryGetComponent<AdaptiveSettingsRow>(out _)&&
            !button.transform.parent.TryGetComponent<LabeledControlRow>(out _);
        if(node.ActionRole!=GuiActionRole.Switch||standalone)
            DetailLayout.MeasureCaption(button.gameObject,label);
        var kind=FeedbackKind.Button;
        var frame=parts?.Frame;
        switch(node.ActionRole)
        {
            case GuiActionRole.Category:
            case GuiActionRole.Segment:
                bool category=node.ActionRole==GuiActionRole.Category;
                kind=category?FeedbackKind.Tab:FeedbackKind.Segment;
                size.minHeight=size.preferredHeight=CommonSkin.Standard;
                if(category)label.fontSize=22;
                if(parts==null)NativeImage(fill,DialogTemplate()?.Find("Content/Background"),PanelInk);
                else fill.color=category?new Color(.085f,.072f,.18f,.88f):new Color(.065f,.053f,.14f,.95f);
                label.margin=new Vector4(10,4,10,4);
                art?.Bind(fill,category?ControlFace.Category:ControlFace.Segment,node.Selected);
                break;
            case GuiActionRole.Switch:
                kind=FeedbackKind.Switch;
                fill.color=Color.clear;
                label.gameObject.SetActive(standalone);
                if(standalone)
                {
                    label.alignment=TextAlignmentOptions.MidlineLeft;
                    label.margin=new Vector4(10,4,120,4);
                }
                size.minWidth=size.preferredWidth=standalone?180:108;
                art?.Bind(fill,ControlFace.Switch,node.Selected);
                break;
            case GuiActionRole.CheckBox:
                kind=FeedbackKind.Checkbox;
                fill.color=Color.clear;
                if(art!=null)art.Bind(fill,ControlFace.Check,node.Selected);
                else frame=StyleCheckBox(node,button,label,parts?.Toggle,widget);
                break;
            default:
                FocusTint(button);
                if(button.transform.parent.TryGetComponent<DetailCard>(out _))
                {
                    art?.Bind(fill,ControlFace.DetailEntry,node.Selected);
                    break;
                }
                if(DetailLayout.IsTileAction(button.transform))
                {
                    DetailLayout.TileAction(fill,label);
                    break;
                }
                bool primary=node.ActionRole is GuiActionRole.Primary or GuiActionRole.Danger;
                if(StudioLayout.IsCommand(button.transform.parent))
                {
                    bool danger=node.ActionRole==GuiActionRole.Danger;
                    if(art!=null&&!StudioLayout.Light(button.transform.parent))
                        art.Bind(fill,danger?ControlFace.Danger:primary?ControlFace.Primary:ControlFace.Ordinary,node.Selected);
                    StudioLayout.Command(fill,label,node.Resource,danger);
                    if(danger)label.color=new Color(1,.73f,.64f);
                    break;
                }
                if(art!=null)
                {
                    var face=node.ControlSlot==ViewComponent.Slot.Close?ControlFace.Close:
                        node.ControlSlot==ViewComponent.Slot.Back?ControlFace.DetailBack:
                        node.Resource=="detail.selection/Catalog"?ControlFace.DetailEntry:
                        node.Resource=="detail.disclosure"?ControlFace.DetailDisclosure:
                        node.Resource=="detail.link"?ControlFace.DetailLink:node.ActionRole==GuiActionRole.Danger?
                        ControlFace.Danger:primary?ControlFace.Primary:ControlFace.Ordinary;
                    art.Bind(fill,face,node.Selected);
                    break;
                }
                ButtonSurface(fill,primary,node.ActionRole==GuiActionRole.Danger,parts?.Focus);
                if(primary)label.fontStyle=FontStyles.Bold;
                if(node.ActionRole==GuiActionRole.Danger)label.color=new Color(1,.73f,.64f);
                label.margin=new Vector4(12,3,node.Waiting?32:12,3);
                break;
        }
        var feedback=ControlFeedback.Mount(button,parts?.Focus,parts?.Selection,parts?.Busy,log,
            kind:kind,frame:frame,label:label,handle:parts?.Switch?.Handle,track:parts?.Switch?.Track,gem:parts?.Switch?.Gem);
        if(standalone)feedback.AlignSwitchRight();
        feedback.Refresh(node.Selected,node.Waiting);
        return feedback;
    }
    private Image StyleCheckBox(ViewComponent node,Button button,TMP_Text label,CommonBindings.ToggleButton? part,Widget? widget)
    {
        var box=part?.Check??Decoration(button.gameObject,"Check",new ViewRect(0,.5f,0,.5f,12,-13,38,13),PanelGold);
        NativeImage(box,SettingsArt(NativeCheck),PanelGold);
        var mark=part?.Checkmark??Decoration(button.gameObject,"Checkmark",new ViewRect(0,.5f,0,.5f,4,-12,49,25),PanelGold);
        NativeImage(mark,SettingsArt(NativeCheck+"/Checkmark"),new Color(.46f,.27f,.17f));
        if(mark.sprite==null)Rect(mark.gameObject,new ViewRect(0,.5f,0,.5f,16,-9,34,9));
        var empty=part?.Empty??Decoration(button.gameObject,"Empty",new ViewRect(0,.5f,0,.5f,15,-10,35,10),PanelInk);
        void Select(bool selected)
        {
            mark.gameObject.SetActive(selected);
            empty.gameObject.SetActive(!selected&&box.sprite==null);
        }
        Select(node.Selected);
        if(widget!=null)widget.Toggle=Select;
        label.margin=new Vector4(50,4,32,4);label.alignment=TextAlignmentOptions.MidlineLeft;
        return box;
    }
    private static void StyleInput(TMP_InputField field,Image background,LayoutElement size,GameObject viewport,bool search)
    {
        size.minWidth=size.preferredWidth=0;size.preferredHeight=size.minHeight=Mathf.Max(52,size.minHeight);
        background.color=new Color(.048f,.038f,.145f);
        field.transition=Selectable.Transition.None;
        Rect(viewport,search?new ViewRect(0,0,1,1,44,0,-48,0):new ViewRect(0,0,1,1,12,0,-12,0));
        field.textComponent.textWrappingMode=TextWrappingModes.NoWrap;
        field.customCaretColor=true;field.caretColor=PanelGold;field.caretWidth=2;
        field.selectionColor=new Color(.63f,.45f,.26f,.61f);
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
        var tree=mounted[key];tree.Illustrated=true;
        var picture=Node("Portrait",obj.transform);Stretch(picture);
        var image=picture.AddComponent<Image>();image.raycastTarget=false;image.preserveAspect=true;image.enabled=false;
        if(node.Appearance==null){Text(obj,node.Text,theme,true);return;}
        var result=appearances.ResolveAppearance(binding.Owner,binding.Context.Scope,node.Appearance);
        if(!result.IsSuccess||result.Value.FrameFolders.Count==0)
        {Text(obj,node.Text,theme,true);return;}
        Media.AppearanceSprites.Fit(image,node.Appearance);
        var poses=result.Value.FrameFolders;
        int index=0;
        bool LivePortrait()=>obj!=null&&!widget.Retired&&mounted.TryGetValue(key,out var live)&&live==tree&&
            live.Widgets.TryGetValue(node.Key,out var current)&&current==widget;
        bool Load()
        {
            var sprite=tree.Portraits.Borrow(appearances,poses[index++],resourceRevision(),log,still:true).FirstOrDefault();
            if(sprite!=null){image.sprite=sprite;image.enabled=true;return true;}
            if(index<poses.Count)return false;
            Text(obj,node.Text,theme,true);return true;
        }
        if(!FrameWork.Enqueue("view.portrait/"+obj.GetInstanceID(),Load,LivePortrait,FramePriority.Visible))Text(obj,node.Text,theme,true);
    }
}
