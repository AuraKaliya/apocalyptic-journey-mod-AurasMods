#nullable disable
using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
#if UNITY_EDITOR
    // Fit the simulated face to its final slot, including when the display aspect changes.
    [ExecuteAlways]
    public sealed class StudioProofSlot : MonoBehaviour
    {
        RectTransform face;
        public void Show(RectTransform card)
        {
            face=card;
            OnRectTransformDimensionsChange();
        }
        void OnRectTransformDimensionsChange()
        {
            if(!face)return;
            var slot=((RectTransform)transform).rect.size;
            var size=face.rect.size;
            if(size.x>0&&size.y>0)
                face.localScale=Vector3.one*Mathf.Clamp01(Mathf.Min((slot.x-4)/size.x,(slot.y-4)/size.y));
        }
    }
#endif

    // Both the native overlay and editor use this sizing pass. Decorative children never own input.
    internal sealed class CollectionSurface : MonoBehaviour, IPointerClickHandler, IPointerDownHandler, IPointerUpHandler
    {
        internal string Style;
        Button ActiveButton()
        {
            if(Style!="Tile"&&Style!="Picked"&&!StudioCollection.Candidate(transform))return null;
            var button=GetComponentInChildren<Button>();
            return button&&button.interactable?button:null;
        }
        public void OnPointerDown(PointerEventData data){var btn=ActiveButton();if(btn)btn.OnPointerDown(data);}
        public void OnPointerUp(PointerEventData data){var btn=ActiveButton();if(btn)btn.OnPointerUp(data);}
        public void OnPointerClick(PointerEventData data)
        {
            if(data.button!=PointerEventData.InputButton.Left)return;
            var button=ActiveButton();
            if(button&&button.interactable)button.OnPointerClick(data);
        }
    }

    internal static class StudioCollection
    {
        internal static bool Applies(string key)=>key!=null&&key.StartsWith("gui.collection/",StringComparison.Ordinal);
        static string Key(Transform t)=>t.name.StartsWith("Studio.",StringComparison.Ordinal)?t.name.Substring(7):t.name;
        internal static bool Candidate(Transform t)=>Key(t).StartsWith("Candidate/",StringComparison.Ordinal);
        static bool Tile(string style)=>style=="Tile"||style=="Picked";
        internal static void Configure(string key,HorizontalOrVerticalLayoutGroup row,Image surface)
        {
            string style=key.Split('/')[1];
            var go=row.gameObject;
            if(!go.TryGetComponent<CollectionSurface>(out var slot))slot=go.AddComponent<CollectionSurface>();
            slot.Style=style;
            if(row.transform.parent&&row.transform.parent.GetComponentInParent<ScrollRect>(true) is {} scroll&&scroll.content==row.transform.parent)
            {
                // A scroll content fitter cannot infer the height of a row of weighted cells.
                var keyName=Key(row.transform);
                var span=keyName.StartsWith("Candidate/",StringComparison.Ordinal)?130:
                    keyName.StartsWith("Feature/",StringComparison.Ordinal)?48:56;
                var height=go.GetComponent<LayoutElement>()??go.AddComponent<LayoutElement>();
                height.minHeight=height.preferredHeight=span;height.flexibleHeight=0;height.layoutPriority=20;
            }
            if(style is "Trace" or "TraceOn" or "Finding")
            {
                var fixedHeight=go.GetComponent<LayoutElement>()??go.AddComponent<LayoutElement>();
                if(go.transform.parent && !go.transform.parent.GetComponent<CollectionSurface>())
                {fixedHeight.minHeight=fixedHeight.preferredHeight=style=="Finding"?114:42;fixedHeight.layoutPriority=17;}
            }
            if(style=="Notice"||style=="Actions"||Key(go.transform)=="BookFooter"||style=="Diff"||style=="QueueRow")
            {
                var size=go.GetComponent<LayoutElement>()??go.AddComponent<LayoutElement>();
                size.minHeight=size.preferredHeight=style=="Notice"?76:style=="Diff"?62:style=="QueueRow"?68:52;
                size.layoutPriority=16;
            }
            if(!go.GetComponent<CommandRow>())go.AddComponent<CommandRow>();
            int pad=style switch{"Stage"=>22,"Hero"=>28,"Sheet"=>19,"Dialog"=>28,"Info"=>16,"Trial"=>12,"Finding"=>8,"Picked" or "Tile"=>7,_=>0};
            row.padding=new RectOffset(pad,pad,pad,pad);
            row.childAlignment=TextAnchor.MiddleCenter;
            row.spacing=Tile(style)?3:style=="Actions"?4:style=="Line"?8:style=="Tight"?3:style=="Trial"?7:style=="Trace"||style=="TraceOn"?5:12;
            row.childControlHeight=row.childControlWidth=true;
            row.childForceExpandHeight=row is HorizontalLayoutGroup;
            row.childForceExpandWidth=row is VerticalLayoutGroup;
            surface.color=style switch
            {
                "Stage"=>new Color32(31,27,61,255),"Hero"=>new Color32(38,31,70,255),"Picked"=>new Color32(80,62,78,255),
                "Dialog"=>new Color32(27,23,52,255),"Sheet" or "Info"=>new Color32(21,18,47,248),
                "Trial"=>new Color32(21,18,47,248),"TraceOn"=>new Color32(72,52,77,255),
                "Trace"=>new Color32(29,25,55,235),"Finding"=>new Color32(41,30,55,255),
                "Diff"=>new Color32(33,28,60,255),"Warn"=>new Color32(53,33,48,245),
                "Tile"=>new Color32(22,18,49,100),_=>Color.clear
            };
            surface.raycastTarget=Tile(style)||Candidate(go.transform);
        }

        internal static void Measure(string key,GameObject child,LayoutElement layout,int index,bool label)
        {
            var parts=key.Split('/');
            var spans=parts[2].Split(',');
            if(index>=spans.Length||!int.TryParse(spans[index],NumberStyles.Integer,CultureInfo.InvariantCulture,out int span))return;
            bool row=child.transform.parent.TryGetComponent<HorizontalLayoutGroup>(out _);
            layout.layoutPriority=22;
            layout.minWidth=layout.minHeight=layout.preferredWidth=layout.preferredHeight=0;
            layout.flexibleWidth=layout.flexibleHeight=0;
            if(row){layout.minWidth=layout.preferredWidth=Mathf.Max(0,span);layout.flexibleWidth=Mathf.Max(0,-span);}
            else{layout.minHeight=layout.preferredHeight=Mathf.Max(0,span);layout.flexibleHeight=Mathf.Max(0,-span);}
            var id=Key(child.transform);
            if(label&&child.TryGetComponent<TMP_Text>(out var text))
            {
                bool major=id.StartsWith("Title/",StringComparison.Ordinal);
                bool heading=id.StartsWith("Head/",StringComparison.Ordinal);
                bool center=id.StartsWith("Center/",StringComparison.Ordinal);
                bool old=id.StartsWith("Old/",StringComparison.Ordinal);
                bool fresh=id.StartsWith("New/",StringComparison.Ordinal);
                bool note=id.StartsWith("Hint/",StringComparison.Ordinal);
                bool failure=id.StartsWith("Error/",StringComparison.Ordinal)||id.StartsWith("Loss/",StringComparison.Ordinal);
                bool alarm=id.StartsWith("Warn/",StringComparison.Ordinal);
                text.textWrappingMode=TextWrappingModes.Normal;
                text.overflowMode=TextOverflowModes.Ellipsis;
                text.enableAutoSizing=true;
                text.fontSizeMax=text.fontSize=major?33:heading?24:center?23:note?18:21;
                text.fontSizeMin=major?21:16;
                text.margin=new Vector4(6,1,6,1);
                text.fontStyle=major||heading||center?FontStyles.Bold:FontStyles.Normal;
                text.alignment=center||old||fresh||failure||id=="WornTitle"||id=="TrialTitle"||id=="WornStyle"||id=="TrialStyle"||id=="ListSize"||id=="BubbleSize"?TextAlignmentOptions.Center:TextAlignmentOptions.MidlineLeft;
                text.color=failure?new Color32(255,143,154,255):alarm||old?new Color32(255,181,116,255):fresh?new Color32(107,228,206,255):
                    major||heading||center?new Color32(255,222,149,255):note?new Color32(197,186,216,255):new Color32(246,238,225,255);
            }
        }

        internal static void Skin(RectTransform window,Func<string,Sprite> art)
        {
            FrameStrip playback=null;
            foreach(var strip in window.GetComponentsInChildren<FrameStrip>(true))
                if(strip.transform.parent&&Key(strip.transform.parent)=="EmojiList"&&strip.IsPlaying){playback=strip;break;}
            foreach(var region in window.GetComponentsInChildren<CollectionSurface>(true))
            {
                var root=region.transform;
                string style=region.Style;
                var key=Key(root);
                if(key.StartsWith("FrameTile/",StringComparison.Ordinal)&&int.TryParse(key.Substring(10),out int frameIndex))
                {
                    var bar=root.Find("Playing");
                    if(playback)
                    {
                        var progress=bar?bar.GetComponent<Image>():StudioLayout.Decor(root,"Playing",null);
                        progress.rectTransform.anchorMin=new Vector2(.1f,.95f);progress.rectTransform.anchorMax=new Vector2(.9f,.98f);
                        progress.color=new Color32(118,246,206,255);
                        playback.Watch(frameIndex,progress);
                    }
                    else if(bar)bar.GetComponent<Image>().enabled=false;
                }
                if((style=="Info"||style=="Sheet"||style=="Dialog"||style=="Hero"||style=="Trial")&&root.TryGetComponent<Image>(out var sheet))
                {
                    sheet.sprite=art(style=="Hero"?"MoonlitSky":"SubtleSheet");
                    sheet.type=style=="Hero"?Image.Type.Simple:Image.Type.Sliced;
                    sheet.color=Color.white;
                }
                if(style=="Stage"&&!root.Find("StarChart"))
                {
                    var dial=StudioLayout.Decor(root,"StarChart",art("AstralDial"));
                    dial.color=new Color(1,.91f,.85f,.18f);dial.preserveAspect=true;
                    dial.rectTransform.anchorMin=new Vector2(.14f,.09f);dial.rectTransform.anchorMax=new Vector2(.86f,.91f);
                    dial.transform.SetAsFirstSibling();
                }
                if(style=="CardBack"&&!root.Find("VioletBack"))
                {
                    var back=StudioLayout.Decor(root,"VioletBack",art("VioletBack"));
                    back.rectTransform.anchorMin=new Vector2(.13f,.18f);
                    back.rectTransform.anchorMax=new Vector2(.87f,.88f);
                    back.preserveAspect=true;
                    back.transform.SetAsFirstSibling();
                }
                if(Tile(style))
                {
                    var rim=root.Find("SelectedRim");
                    if(!rim&&style=="Picked")
                    {
                        var border=StudioLayout.Decor(root,"SelectedRim",art("WindowFrame"));
                        border.type=Image.Type.Sliced; border.pixelsPerUnitMultiplier=2;
                        rim=border.transform;
                    }
                    if(rim)rim.gameObject.SetActive(style=="Picked");
                }
            }
        }
    }
}
