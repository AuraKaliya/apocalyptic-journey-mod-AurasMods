using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // These are the model snapshots exported by the isolated Content tests.
        // Never load a game assembly, profile or service to populate the editor.
        static Dictionary<string,StudioPart> ReadModel(string name,out StudioPart root)
        {
            return ParseModel(File.ReadAllText(Path.Combine(Output,name+".json")),out root);
        }
        static Dictionary<string,StudioPart> ParseModel(string json,out StudioPart root)
        {
            var parts=JsonUtility.FromJson<StudioSample>(json).Items;
            var map=parts.ToDictionary(item=>item.Key);
            foreach(var part in parts)part.Children=part.ChildKeys.Select(key=>map[key]).ToArray();
            root=parts[0];
            return map;
        }

        static void ReviewPanel(StudioPart part,HorizontalOrVerticalLayoutGroup layout,Image fill,LayoutElement size,bool directory,CommonTheme theme)
        {
            if(ToolCardSurface.Panel(part.Resource,layout,fill,theme))return;
            if(part.Kind=="Scroll")
            {
                size.flexibleHeight=1;
                if(directory)
                {
                    layout.padding=new RectOffset(4,4,4,6);
                    layout.spacing=8;
                    fill.color=new Color(.023f,.02f,.105f,.57f);
                }
                var scroll=fill.GetComponent<ScrollRect>();
                scroll.scrollSensitivity=46;
                scroll.movementType=ScrollRect.MovementType.Clamped;
                fill.raycastTarget=true;
            }
            if(part.Key is "Rail" or "Content" && directory)
            {
                layout.padding=new RectOffset(16,16,16,16);
                layout.spacing=8;
                layout.childAlignment=TextAnchor.UpperLeft;
                fill.color=new Color32(22,19,56,255);
            }
            if(part.Resource=="settings.caption")
            {
                layout.padding=new RectOffset(2,4,1,1);
                layout.spacing=3;
            }
            if(part.Resource is "settings.row" or "settings.resource" or "gui.stepper")
            {
                bool number=part.Resource=="gui.stepper";
                layout.padding=number?new RectOffset():new RectOffset(12,12,6,6);
                layout.spacing=number?0:8;
                layout.childAlignment=TextAnchor.MiddleLeft;
                layout.childForceExpandWidth=false;
                if(number)layout.gameObject.AddComponent<DetailStepper>();
            }
        }

        static bool ReviewCell(StudioPart part,StudioPart child,GameObject item,int index)
        {
            if(ToolCardSurface.Cell(part.Resource,item,index,
                child.Resource=="tool.identity"&&child.Children.Any(c=>c.Resource=="tool.disclosure"),
                child.Role=="Switch"))return true;
            var size=item.GetComponent<LayoutElement>();
            if(part.Resource=="gui.stepper"){DetailLayout.NumberCell(size,index);return true;}
            if(part.Resource is not ("settings.row" or "settings.resource"))return false;
            bool number=child.Resource=="gui.stepper";
            size.layoutPriority=3;
            size.minWidth=size.preferredWidth=number?(child.Children.Length==4?324:216):
                index==0?0:child.Role=="Switch"?108:child.Resource=="tool.restore"?40:80;
            size.flexibleWidth=number||child.Resource=="tool.restore"?0:index==0?3:1;
            DetailLayout.AlignField(size,index,child.Resource=="settings.segments");
            return true;
        }

        static bool ReviewLabel(StudioPart part,RectTransform rect,TMP_Text label,LayoutElement size,List<Object> temporary,CommonTheme theme)
        {
            bool category=part.Role=="Category";
            if(category)
            {
                var graphic=rect.GetComponent<Image>();
                graphic.color=new Color(.085f,.072f,.18f,.88f);
                label.alignment=TextAlignmentOptions.MidlineLeft;
                label.margin=new Vector4(41,4,6,4);
                label.fontSize=22;
                size.minHeight=size.preferredHeight=52;
                if(part.Resource.StartsWith("settings.category/",StringComparison.Ordinal))
                    SetIcon(rect.Find("Icon"),part.Resource.Substring("settings.category/".Length),temporary);
                else rect.Find("Icon").gameObject.SetActive(false);
                HighlightCategory(rect,part.Selected);
                return true;
            }
            if(part.Resource is "settings.name" or "settings.hint" ||part.Key=="ReturnHint")
            {
                bool hint=part.Resource=="settings.hint";
                label.fontSize=hint?19:part.Key=="ReturnHint"?22:23;
                label.color=hint?new Color(.80f,.78f,.82f):part.Key=="ReturnHint"?new Color(.94f,.90f,.81f):Gold;
                label.margin=new Vector4(3,0,3,0);
                label.alignment=TextAlignmentOptions.MidlineLeft;
                size.minHeight=size.preferredHeight=hint?22:part.Key=="ReturnHint"?31:27;
                return true;
            }
            string glyph=part.Resource;
            if(rect.parent.TryGetComponent<DetailStepper>(out _)&&part.Kind=="Button")
                glyph=part.Role=="Choice"?"tool.limit":part.Text is "−" or "-"?"tool.decrease":"tool.increase";
            if(part.Kind=="Button"&&glyph.StartsWith("tool.",StringComparison.Ordinal)&&!rect.parent.TryGetComponent<DetailStepper>(out _))
            {
                ToolCardSurface.Symbol(rect.GetComponent<Image>(),label,glyph,part.Selected,theme);
                return true;
            }
            return false;
        }

        static void HighlightCategory(Transform tab,bool selected)
        {
            if(tab.TryGetComponent<CommonSkin>(out var skin))skin.Paint(selected,false,false,false,false);
            tab.Find("Selection").gameObject.SetActive(selected);
            tab.Find("Frame").GetComponent<CanvasGroup>().alpha=selected?1:.54f;
            var color=selected?new Color(1,.91f,.65f):new Color(.865f,.82f,.85f);
            if(tab.Find("Label").TryGetComponent<TMP_Text>(out var label))label.color=color;
            var copy=tab.Find("Label").GetComponentInChildren<Text>(true);
            if(copy)copy.color=color;
        }
    }
}
