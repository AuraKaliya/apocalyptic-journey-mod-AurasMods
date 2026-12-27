#nullable disable
using System;
using UnityEngine.EventSystems;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // Shared between the actual window and the editor gallery. Sides yield space before the canvas.
    // Width and frame are owned by the row. Native dialog sprites include a large
    // transparent gutter and lose most of the text padding in compact rows.
    [DisallowMultipleComponent]
    public sealed class CommandRow : MonoBehaviour { }
    [DisallowMultipleComponent]
    public sealed class StudioPanes : MonoBehaviour
    {
        public void Setup()
        {
            for(int i=0;i<transform.childCount;i++)
            {
                var slot=transform.GetChild(i);
                if(!slot.TryGetComponent<ScrollRect>(out _))continue;
                bool left=i==0;
                if(!slot.TryGetComponent<StudioDivider>(out var grip))
                {
                    grip=slot.gameObject.AddComponent<StudioDivider>();
                    grip.Bind(left);
                }
                grip.Apply();
            }
        }
    }
    internal sealed class StudioDivider: MonoBehaviour
    {
        float width;
        bool left;
        ScrollRect pane;
        RectTransform thumb;
        public void Bind(bool leading)
        {
            left=leading;
            var handle=new GameObject("Resize",typeof(RectTransform),typeof(Image),typeof(StudioDrag));
            handle.layer=gameObject.layer;
            var t=(RectTransform)handle.transform;t.SetParent(transform,false);
            t.anchorMin=new Vector2(left?1:0,0);t.anchorMax=new Vector2(left?1:0,1);
            t.sizeDelta=new Vector2(10,-12);t.anchoredPosition=new Vector2(left?3:-3,0);
            handle.GetComponent<Image>().color=Color.clear;
            handle.GetComponent<StudioDrag>().Target=this;
            pane=GetComponent<ScrollRect>();
            var rail=new GameObject("ScrollPosition",typeof(RectTransform),typeof(Image));
            rail.layer=gameObject.layer;
            thumb=(RectTransform)rail.transform;thumb.SetParent(transform,false);
            thumb.pivot=new Vector2(1,1);
            thumb.anchorMin=thumb.anchorMax=Vector2.one;
            var ink=rail.GetComponent<Image>();
            ink.color=new Color32(182,158,174,184);
            ink.raycastTarget=false;
            pane.onValueChanged.AddListener(Scroll);
            Scroll(default);
        }
        void OnDestroy(){if(pane)pane.onValueChanged.RemoveListener(Scroll);}
        void Scroll(Vector2 _)
        {
            if(!thumb||!pane||!pane.content)return;
            var viewport=pane.viewport?pane.viewport:(RectTransform)transform;
            float h=viewport.rect.height,total=pane.content.rect.height,track=Math.Max(0,h-32);
            float length=total>h+1&&track>=24?Mathf.Clamp(track*h/total,24,track):0;
            thumb.sizeDelta=new Vector2(3,length);
            thumb.anchoredPosition=new Vector2(-4,-16-(track-length)*(1-Mathf.Clamp01(pane.verticalNormalizedPosition)));
        }
        internal void Resize(float x)
        {
            var parent=(RectTransform)transform.parent;
            var bounds=parent.rect;
            float w=left?x-bounds.xMin:bounds.xMax-x;
            width=Mathf.Clamp(w,left?240:284,Mathf.Max(left?240:284,Mathf.Min(476,bounds.width*.33f)));
            Apply();
        }
        internal void Apply()
        {
            if(width>0)GetComponent<LayoutElement>().preferredWidth=width;
        }
    }
    internal sealed class StudioHeading:MonoBehaviour
    {
        TMP_Text caption;
        RectTransform stroke;
        float measured;
        public void Set(TMP_Text label,RectTransform fillet)
        {
            caption=label;stroke=fillet;
            measured=0;
            if(label.font)measured=label.GetPreferredValues(label.text).x;
            else foreach(char c in label.text??"")
                measured+=label.fontSize*(c==' '?.38f:c<128?.65f:1.05f);
            Align();
        }
        void OnRectTransformDimensionsChange()=>Align();
        void Align()
        {
            if(!stroke||!caption)return;
            float start=measured+24;
            float available=caption.rectTransform.rect.width-start-16;
            stroke.anchorMin=stroke.anchorMax=new Vector2(0,.5f);
            stroke.pivot=new Vector2(0,.5f);
            stroke.sizeDelta=new Vector2(available>108?available:0,18);
            stroke.anchoredPosition=new Vector2(start,0);
        }
    }
    internal sealed class StudioDrag:MonoBehaviour,IDragHandler
    {
        internal StudioDivider Target;
        public void OnDrag(PointerEventData data)
        {
            if(data.button==PointerEventData.InputButton.Left&&RectTransformUtility.ScreenPointToLocalPointInRectangle(
                (RectTransform)Target.transform.parent,data.position,data.pressEventCamera,out var local))
                Target.Resize(local.x);
        }
    }

    public static class StudioLayout
    {
        public static bool IsRegion(string r)=>StudioCollection.Applies(r)||r=="gui.toolbar"||r=="gui.strip"||
            r=="gui.studio"||r=="gui.studioL"||r=="gui.studioR"||r=="gui.studioLR";

        public static void Apply(string key,HorizontalOrVerticalLayoutGroup row,Image surface)
        {
            if(StudioCollection.Applies(key)){StudioCollection.Configure(key,row,surface);return;}
            bool strip=key=="gui.strip",bar=key=="gui.toolbar"||strip;
            if(bar)row.gameObject.AddComponent<CommandRow>();
            else row.gameObject.AddComponent<StudioPanes>();
            surface.color=bar?(strip?new Color32(30,25,54,255):new Color32(17,14,41,255)):new Color32(10,9,29,255);
            row.padding=bar?new RectOffset(10,10,5,5):new RectOffset(4,4,4,4);
            row.childAlignment=TextAnchor.MiddleLeft;
            row.spacing=bar?9:8;
            if(!bar){row.padding=new RectOffset();surface.color=Color.clear;}
            else
            {
                var id=Key(row.transform);
                row.padding=id=="DocumentBar"?new RectOffset(60,0,3,3):new RectOffset(4,4,1,1);
                surface.color=id=="GraphTools"?new Color32(25,22,51,255):Color.clear;
                row.spacing=id=="GraphTools"?5:10;
            }
            row.childForceExpandHeight=!bar;
            row.childForceExpandWidth=false;
            row.childControlHeight=row.childControlWidth=true;
        }

        public static bool IsCommand(Transform parent)=>parent.TryGetComponent<CommandRow>(out _)||
            parent.GetComponentInParent<StudioPanes>(true)!=null;

        public static void Availability(GameObject control,bool available)
        {
            // Dim the complete control including the glyph, trim and caption. The root
            // Button owns interaction. Fading its target image alone leaves bright gold text.
            if(!control.TryGetComponent<CanvasGroup>(out var layer))
            {
                if(available)return;
                layer=control.AddComponent<CanvasGroup>();
            }
            layer.alpha=available?1:.53f;
        }

        public static void PaneList(HorizontalOrVerticalLayoutGroup layout,Image fill)
        {
            layout.padding=new RectOffset(10,10,6,12);
            layout.childAlignment=TextAnchor.UpperLeft;
            layout.spacing=4;
            fill.color=new Color32(19,16,45,255);
        }

        static string Key(Transform part)=>part.name.StartsWith("Studio.",StringComparison.Ordinal)?part.name.Substring(7):part.name;
        internal static bool Light(Transform t)=>Key(t) is "GraphTools" or "PaletteBar" or "InspectorBar" or "StudioFooter";
        public static bool UsesOwnFace(Transform t)=>t.TryGetComponent<DiagramPaletteDrag>(out _)||
            t.parent&&Light(t.parent)&&(t.Find("Busy")||t.TryGetComponent<Button>(out _));
        // Retained views insert and move their own children by index. Keep the painted background
        // outside that range, even if the first content widget is replaced during the refresh.
        sealed class BackdropLayout : LayoutElement { }

        public static int FirstContentIndex(Transform parent)
        {
            if(parent.childCount==0)return 0;
            var first=parent.GetChild(0);
            if(first.name is "WindowFrame" or "Branch" or "FieldLine")return 1;
            int offset=0;
            while(offset<parent.childCount&&parent.GetChild(offset).TryGetComponent<BackdropLayout>(out _))offset++;
            return offset;
        }

        internal static Image Decor(Transform parent,string name,Sprite sprite,bool background=false)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image),background?typeof(BackdropLayout):typeof(LayoutElement));
            go.layer=parent.gameObject.layer;
            go.transform.SetParent(parent,false);
            if(background)go.transform.SetAsFirstSibling();
            go.GetComponent<LayoutElement>().ignoreLayout=true;
            var img=go.GetComponent<Image>();
            img.sprite=sprite;img.color=Color.white;img.raycastTarget=false;
            if(sprite&&sprite.border.sqrMagnitude>0)img.type=Image.Type.Sliced;
            var t=img.rectTransform;t.anchorMin=Vector2.zero;t.anchorMax=Vector2.one;
            t.offsetMin=t.offsetMax=Vector2.zero;
            return img;
        }

        public static void Skin(RectTransform window,Func<string,Sprite> art)
        {
            if(!window.TryGetComponent<VerticalLayoutGroup>(out var layout))return;
            layout.padding=new RectOffset(26,26,15,13);
            layout.spacing=9;
            if(!window.Find("WindowFrame"))
            {
                var bg=window.GetComponent<Image>();
                bg.sprite=art("WindowField");bg.type=Image.Type.Sliced;bg.color=Color.white;
                var frame=Decor(window,"WindowFrame",art("WindowFrame")).rectTransform;
                frame.SetAsFirstSibling();
                frame.gameObject.AddComponent<RectMask2D>();
                for(int i=0;i<2;i++)
                {
                    var dial=Decor(frame,"AstralDial",art("AstralDial"));
                    dial.color=new Color(1,.9f,.85f,.11f);dial.preserveAspect=true;
                    var rt=dial.rectTransform;
                    rt.anchorMin=rt.anchorMax=new Vector2(i,i);rt.sizeDelta=Vector2.one*704;
                    rt.anchoredPosition=(i==0?1:-1)*Vector2.one*32;
                }
            }
            foreach(Transform row in window)
            {
                if(Key(row)!="StudioHeader")continue;
                var stack=row.GetComponent<VerticalLayoutGroup>();
                if(stack!=null){stack.padding=new RectOffset();stack.spacing=7;}
            }
            foreach(var pane in window.GetComponentsInChildren<StudioPanes>(true))
            {
                if(!pane.gameObject.activeSelf)continue;
                pane.Setup();
                foreach(Transform slot in pane.transform)
                {
                    if(slot.TryGetComponent<ScrollRect>(out var list))
                    {
                        var bg=list.GetComponent<Image>();
                        bg.sprite=art("SubtleSheet");bg.type=Image.Type.Sliced;bg.color=Color.white;
                    }
                    if(Key(slot)=="GraphBody" && slot.TryGetComponent<VerticalLayoutGroup>(out var body))
                    {
                        body.spacing=0;body.padding=new RectOffset(1,1,1,1);
                        slot.GetComponent<Image>().color=new Color32(77,66,97,255);
                    }
                }
            }
            foreach(var row in window.GetComponentsInChildren<CommandRow>(true))
            {
                if(Key(row.transform)!="DocumentBar")continue;
                foreach(Transform child in row.transform)
                {
                    if(Key(child) is not ("WorkTitle" or "MediaTitle")||!child.TryGetComponent<TMP_Text>(out var text))continue;
                    if(!child.TryGetComponent<StudioHeading>(out var title))title=child.gameObject.AddComponent<StudioHeading>();
                    var fillet=child.Find("TitleFillet") as RectTransform;
                    if(!fillet)fillet=Decor(child,"TitleFillet",art("TitleFillet")).rectTransform;
                    title.Set(text,fillet);
                }
                if(row.transform.Find("TitleCrest"))continue;
                var crest=Decor(row.transform,"TitleCrest",art("TitleCrest")).rectTransform;
                crest.anchorMin=crest.anchorMax=new Vector2(0,.5f);crest.sizeDelta=new Vector2(44,52);
                crest.anchoredPosition=new Vector2(24,0);
            }
            StudioFinishing.Skin(window,art);
            StudioCollection.Skin(window,art);
        }

        public static void Command(Image face,TMP_Text title,string resource,bool danger=false)
        {
            if(Light(face.transform.parent))
            {
                face.sprite=null;face.color=Color.clear;
            }
            title.textWrappingMode=TextWrappingModes.NoWrap;
            title.overflowMode=TextOverflowModes.Ellipsis;
            title.enableAutoSizing=true;
            title.fontSize=19;title.fontSizeMax=19;title.fontSizeMin=15;
            title.margin=new Vector4(7,1,7,1);
            title.color=danger?new Color32(255,159,142,255):new Color32(242,217,149,255);
            const string prefix="gui.command/";
            if(resource!=null&&resource.StartsWith(prefix,StringComparison.Ordinal))
            {
                string glyph=resource.Substring(prefix.Length);
                bool alone=glyph=="Panel";
                var icon=DiagramGlyph.Add(face.transform,glyph,new Vector2(alone?0:Light(face.transform.parent)?13:21,0),20,title.color,alone?.5f:0);
                icon.name="CommandGlyph";
                if(alone)title.gameObject.SetActive(false);
                else title.rectTransform.offsetMin=new Vector2(23,title.rectTransform.offsetMin.y);
            }
        }
        public static void Cell(string key,GameObject item,int index,bool label,string title)
        {
            if(!item.TryGetComponent<LayoutElement>(out var size))size=item.AddComponent<LayoutElement>();
            size.layoutPriority=8;
            if(StudioCollection.Applies(key)){StudioCollection.Measure(key,item,size,index,label);return;}
            if(key=="gui.toolbar"||key=="gui.strip")
            {
                string name=Key(item.transform),parent=Key(item.transform.parent);
                float measure=0;
                foreach(char c in title)measure+=c<128?12:23;
                bool symbol=item.transform.Find("CommandGlyph");
                if(symbol&&title.Length>1)measure+=24;
                size.minWidth=label?0:Mathf.Clamp(measure+20,50,114);
                size.preferredWidth=label?0:Mathf.Clamp(measure+40,76,210);
                size.flexibleWidth=label?1:0;
                if(item.TryGetComponent<TMPro.TMP_InputField>(out _))
                {
                    size.minWidth=66;size.preferredWidth=96;size.flexibleWidth=1;
                }
                else if(!label)size.minHeight=size.preferredHeight=42;
                if(label)
                {
                    var text=item.GetComponent<TMPro.TMP_Text>();
                    if(text!=null)
                    {
                        text.textWrappingMode=TMPro.TextWrappingModes.NoWrap;
                        text.overflowMode=TMPro.TextOverflowModes.Ellipsis;
                        text.color=new Color32(239,216,168,255);
                    }
                }
                if(parent=="DocumentBar"&&(name=="WorkTitle"||name=="MediaTitle")&&item.GetComponent<TMP_Text>() is {} titleLabel)
                {
                    titleLabel.fontSize=28;titleLabel.fontStyle=FontStyles.Bold;
                }
                if(parent=="DocumentBar"&&name=="ToggleEnabled")size.minWidth=size.preferredWidth=268;
                if(name=="Save"&&title=="应用")size.minWidth=size.preferredWidth=150;
                if(name=="Onion")size.minWidth=size.preferredWidth=152;
                if(name=="SaveFavorite")size.minWidth=size.preferredWidth=210;
                if(name=="Play"&&parent=="TimelineActions")size.minWidth=size.preferredWidth=146;
                if(name=="LocalOnly"){size.minWidth=size.preferredWidth=171;size.flexibleWidth=0;}
                if(parent=="DocumentBar"&&name=="Craft")size.preferredWidth=184;
                if(name=="UseTemplate")size.minWidth=size.preferredWidth=184;
                if(parent=="GraphTools"||parent=="PaletteBar"||parent=="InspectorBar"||parent=="StudioFooter")
                {
                    if(!label || name is "GraphZoom" or "StudioBack")
                    {
                        float w=name switch {"GraphZoom"=>66,"StudioBack"=>215,"B/Inspector" or "B/Palette" when title.Length==1=>36,
                            _=>Mathf.Clamp(20+title.Length*17+(symbol?24:0),36,158)};
                        size.minWidth=size.preferredWidth=w;size.flexibleWidth=0;
                    }
                    size.minHeight=size.preferredHeight=parent=="StudioFooter"?36:40;
                    if(item.GetComponentInChildren<TMP_Text>(true) is {} text)
                    {
                        text.fontSizeMax=text.fontSize=name=="StudioBack"?17:18;
                        if(name=="GraphZoom")text.alignment=TextAlignmentOptions.Midline;
                    }
                }
                return;
            }
            bool left=index==0&&key.Contains("L");
            bool right=key.EndsWith("R",System.StringComparison.Ordinal)&&index==(key.Contains("L")?2:1);
            size.minWidth=left?188:right?226:460;
            size.preferredWidth=left?280:right?320:620;
            if(item.TryGetComponent<StudioDivider>(out var divider))divider.Apply();
            size.flexibleWidth=left||right?0:1;
            size.minHeight=size.preferredHeight=80;
            size.flexibleHeight=1;
        }
    }
}
