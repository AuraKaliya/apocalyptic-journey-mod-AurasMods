#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

namespace Aura.Core.Presentation
{
    /// <summary>Shared by the live settings page and its Unity gallery. Child controls retain their own events.</summary>
    [DisallowMultipleComponent]
    public sealed class ToolCardSurface : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        const int Gap=8, Lead=16, Icon=32, CaptionGap=12, FieldInset=12, RestoreWidth=44;
        static readonly Color Idle=new Color32(24,22,53,255);
        static readonly Color Raised=new Color32(35,31,66,255);
        static readonly Color Ivory=new Color32(244,224,174,255);
        public const int HeaderHeight=72;
        Image? surface;
        Image? corners;
        GameObject? summary;
        CommonTheme? art;
        bool open,over;

        static Image Decoration(CommonTheme art,string id,Transform parent,float left,float right,float height,float y)
        {
            var image=art.Layer(id,parent);
            var size=image.GetComponent<LayoutElement>()??image.gameObject.AddComponent<LayoutElement>();
            size.ignoreLayout=true;
            var rect=image.rectTransform;
            rect.anchorMin=Vector2.up;rect.anchorMax=Vector2.one;
            rect.offsetMin=new Vector2(left,y-height);
            rect.offsetMax=new Vector2(-right,y);
            return image;
        }
        void Attach(Image background,CommonTheme? theme)
        {
            surface=background;art=theme;
            surface.raycastTarget=true;
            if(theme!=null)
            {
                surface.type=Image.Type.Sliced;
                surface.color=Color.white;
                corners=Decoration(theme,"ToolCardCorners",transform,0,0,24,0);
            }
            Paint();
        }

        void Paint()
        {
            if(!surface)return;
            if(art==null){surface.color=over||open?Raised:Idle;return;}
            surface.sprite=art.Sprite(open?"ToolCardOpen":over?"ToolCardRaised":"ToolCardFace");
            if(corners)corners.gameObject.SetActive(open);
        }
        public void SetOpen(bool expanded)
        {
            if(open==expanded)return;
            open=expanded;
            if(summary)summary.SetActive(!expanded);
            Paint();
        }
        public void OnPointerEnter(PointerEventData e){over=true;Paint();}
        public void OnPointerExit(PointerEventData e){over=false;Paint();}
        void OnDisable(){if(over){over=false;Paint();}}

        public static bool Panel(string role,HorizontalOrVerticalLayoutGroup layout,Image background,CommonTheme? theme)
        {
            if(role!="tool.card"&&role!="tool.header"&&role!="tool.identity"&&role!="tool.actions"&&
                role!="tool.details")return false;
            background.color=Color.clear;
            background.raycastTarget=false;
            layout.childControlWidth=layout.childControlHeight=true;
            layout.childForceExpandWidth=role=="tool.card"||role=="tool.details";
            layout.childForceExpandHeight=false;
            layout.reverseArrangement=false;
            layout.childAlignment=role is "tool.actions" or "tool.header"?TextAnchor.MiddleRight:TextAnchor.MiddleLeft;
            layout.spacing=role switch{"tool.header"=>16,"tool.identity"=>CaptionGap,"tool.actions"=>Gap,"tool.details"=>5,_=>0};
            layout.padding=role switch
            {
                "tool.header"=>new RectOffset(Lead,8,9,9),
                "tool.details"=>new RectOffset(Lead+Icon+CaptionGap-FieldInset,4,4,4),
                _=>new RectOffset()
            };
            if(role=="tool.card")layout.gameObject.AddComponent<ToolCardSurface>().Attach(background,theme);
            if(role=="tool.details"&&theme!=null)
            {
                background.sprite=theme.Sprite("ToolCardWell");
                background.type=Image.Type.Sliced;
                background.color=Color.white;
                Decoration(theme,"ToolCardDivider",layout.transform,Lead+Icon+CaptionGap,Lead,12,0);
            }
            return true;
        }

        static LayoutElement Size(GameObject cell,float width)
        {
            if(!cell.TryGetComponent<LayoutElement>(out var size))size=cell.AddComponent<LayoutElement>();
            size.layoutPriority=4;
            size.minWidth=size.preferredWidth=width;
            size.flexibleWidth=width==0?1:0;
            size.flexibleHeight=0;
            return size;
        }

        // Retained views reapply these assignments after inserting, removing or reordering individual cells.
        public static bool Cell(string role,GameObject cell,int index,bool hasDisclosure=false,bool isSwitch=false)
        {
            switch(role)
            {
                case "settings.caption":
                    if(!cell.GetComponentInParent<ToolCardSurface>(true))return false;
                    var parent=cell.transform.parent;
                    if(parent.TryGetComponent<VerticalLayoutGroup>(out var caption))caption.padding.left=0;
                    if(cell.TryGetComponent<TMP_Text>(out var text))
                    {
                        text.margin=Vector4.zero;
                        text.fontSize=index==0?23:18;
                    }
                    return false;
                case "settings.row":
                    if(!isSwitch||!cell.GetComponentInParent<ToolCardSurface>(true))return false;
                    if(cell.transform.parent.TryGetComponent<HorizontalOrVerticalLayoutGroup>(out var row))
                        row.padding.right=4;
                    Size(cell,108);
                    return true;
                case "tool.card":
                    var section=Size(cell,0);
                    if(index==0)section.minHeight=HeaderHeight;
                    return true;
                case "tool.header":
                    // -1 delegates the command group's width to its actual visible controls.
                    var header=Size(cell,index==0?0:-1);
                    if(index==0)
                    {
                        header.minHeight=52;
                        // A search result can expose a field without replacing the existing identity.
                        var layout=cell.GetComponent<HorizontalOrVerticalLayoutGroup>();
                        layout.padding.right=hasDisclosure?30:0;
                    }
                    return true;
                case "tool.identity":
                    if(index==2)
                    {
                        // A real bound button occupies just the information area, above the icon and caption.
                        // No event forwarding to a sibling, and no hit area over the switch or editor.
                        var hit=(RectTransform)cell.transform;
                        Size(cell,0).ignoreLayout=true;
                        hit.anchorMin=Vector2.zero;hit.anchorMax=Vector2.one;
                        hit.offsetMin=hit.offsetMax=Vector2.zero;
                        if(!cell.TryGetComponent<ToolDisclosureLayout>(out var arrow))
                            arrow=cell.AddComponent<ToolDisclosureLayout>();
                        arrow.Title=hit.parent.GetChild(1).GetComponentInChildren<TMP_Text>(true);
                        return true;
                    }
                    var icon=Size(cell,index==0?Icon:0);
                    if(index==0)icon.minHeight=icon.preferredHeight=Icon;
                    if(index==1&&cell.GetComponentInParent<ToolCardSurface>(true) is {} owner)
                    {
                        owner.summary=cell.transform.childCount>1?cell.transform.GetChild(1).gameObject:null;
                        if(owner.summary)owner.summary.SetActive(!owner.open);
                    }
                    return true;
                case "tool.actions":
                    if(index==2)
                    {
                        // Keep the source keys in their original order. The optional reset uses a
                        // leading inset so neither the gear nor the switch moves on a value change.
                        var reset=(RectTransform)cell.transform;
                        reset.parent.GetComponent<HorizontalOrVerticalLayoutGroup>().padding.left=
                            cell.activeSelf?RestoreWidth+Gap:0;
                        if(!cell.activeSelf)return true;
                        Size(cell,RestoreWidth).ignoreLayout=true;
                        reset.anchorMin=reset.anchorMax=new Vector2(0,.5f);
                        reset.sizeDelta=new Vector2(RestoreWidth,RestoreWidth);
                        reset.anchoredPosition=new Vector2(RestoreWidth*.5f,0);
                        return true;
                    }
                    if(!cell.activeSelf)return true;
                    if(index==1)
                    {
                        var control=Size(cell,108);
                        control.minHeight=control.preferredHeight=CommonSkin.Standard;
                        var track=cell.transform.Find("Track");
                        if(track!=null)track.localScale=Vector3.one;
                    }
                    return true;
                default:return false;
            }
        }

        public static Graphic Symbol(Image background,TMP_Text label,string role,bool expanded,CommonTheme? theme)
        {
            background.color=Color.clear;
            background.raycastTarget=true;
            bool entry=role is "tool.entry" or "tool.launch";
            bool choice=role=="tool.limit";
            label.gameObject.SetActive(entry||choice);
            if(role is "tool.increase" or "tool.decrease")
                background.color=new Color32(52,45,77,190);
            float width=44;
            if(entry||choice)
            {
                label.fontSize=entry?21:20;
                label.alignment=entry?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.Midline;
                label.margin=entry?new Vector4(3,0,28,0):new Vector4(19,0,1,0);
                label.rectTransform.anchorMin=Vector2.zero;
                label.rectTransform.anchorMax=Vector2.one;
                label.rectTransform.offsetMin=label.rectTransform.offsetMax=Vector2.zero;
                width=choice?94:Mathf.Clamp((label.font!=null?label.GetPreferredValues(label.text).x:label.text.Length*21)+40,84,180);
                label.enableAutoSizing=true;
                label.fontSizeMax=label.fontSize;
                label.fontSizeMin=choice?14:17;
                label.textWrappingMode=TextWrappingModes.NoWrap;
            }
            var size=Size(background.gameObject,width);
            size.minHeight=size.preferredHeight=44;
            if(role=="tool.launch")background.gameObject.AddComponent<ToolEntryArea>();
            if(theme!=null&&role is "tool.entry" or "tool.launch" or "tool.gear" or "tool.restore" or "tool.disclosure")
            {
                var face=role switch
                {
                    "tool.gear"=>ControlFace.ToolGear,"tool.restore"=>ControlFace.ToolRestore,
                    "tool.disclosure"=>ControlFace.ToolDisclosure,_=>ControlFace.ToolEntry
                };
                return theme.Bind(background,face,expanded).FeedbackTarget;
            }
            var item=new GameObject("ToolGlyph",typeof(RectTransform),typeof(CanvasRenderer)){layer=background.gameObject.layer};
            item.transform.SetParent(background.transform,false);
            var mark=item.AddComponent<ToolCardMark>();
            var rect=mark.rectTransform;
            rect.sizeDelta=new Vector2(28,28);
            if(entry||role=="tool.disclosure")
            {
                rect.anchorMin=rect.anchorMax=new Vector2(1,.5f);
                rect.anchoredPosition=new Vector2(-14,0);
            }
            mark.Role=role;
            mark.color=role is "tool.restore" or "tool.disclosure"?new Color32(200,189,171,255):Ivory;
            mark.raycastTarget=false;
            if(role=="tool.disclosure")Point(mark,expanded);
            if(choice)
            {
                rect.anchorMin=rect.anchorMax=new Vector2(0,.5f);
                rect.anchoredPosition=new Vector2(11,0);
                Limit(mark,expanded);
            }
            return mark;
        }

        public static void Limit(Graphic mark,bool selected)
        {
            mark.color=selected?new Color32(80,216,176,255):new Color32(174,153,129,255);
            ((ToolCardMark)mark).Selected=selected;
            mark.SetVerticesDirty();
        }

        public static void Point(Graphic mark,bool expanded)
        {
            mark.rectTransform.localRotation=Quaternion.Euler(0,0,expanded?180:0);
            mark.GetComponentInParent<ToolCardSurface>(true)?.SetOpen(expanded);
        }
    }

    // Retain the original button, action generation, focus and help. Only an entry
    // without a disclosure, reset or switch can own the rest of its header.
    [ExecuteAlways,DisallowMultipleComponent]
    internal sealed class ToolEntryArea : MonoBehaviour,ILayoutSelfController
    {
        public void SetLayoutHorizontal(){}
        public void SetLayoutVertical()
        {
            if(!transform.parent||transform.parent.parent is not RectTransform row)return;
            var rect=(RectTransform)transform;
            var min=rect.InverseTransformPoint(row.TransformPoint(row.rect.min));
            var max=rect.InverseTransformPoint(row.TransformPoint(row.rect.max));
            GetComponent<Image>().raycastPadding=new Vector4(min.x-rect.rect.xMin,min.y-rect.rect.yMin,
                rect.rect.xMax-max.x,rect.rect.yMax-max.y);
        }
    }

    /// <summary>The hit area fills the identity. Place the mark next to the measured title after layout.</summary>
    [ExecuteAlways,DisallowMultipleComponent]
    internal sealed class ToolDisclosureLayout : MonoBehaviour,ILayoutSelfController
    {
        internal TMP_Text? Title;
        public void SetLayoutHorizontal() { }
        public void SetLayoutVertical()
        {
            var hit=(RectTransform)transform;
            var arrow=(RectTransform)hit.Find("ToolGlyph");
            if(!arrow)return;
            RectTransform title;
            float textWidth;
#if UNITY_EDITOR
            // The interactive clone drops unbound TMP components before activation. Its Text rect
            // already includes the left margin. The saved gallery retains the disabled TMP label.
            if((!Title||!Title.enabled)&&hit.parent.childCount>1&&
                hit.parent.GetChild(1).GetComponentInChildren<Text>(true) is {} sample)
            {
                title=sample.rectTransform;
                textWidth=sample.preferredWidth;
            }
            else
#endif
            {
                if(Title==null)return;
                title=Title.rectTransform;
                textWidth=Title.margin.x+(Title.font!=null?Title.preferredWidth:0);
            }
            var end=new Vector2(title.rect.xMin+textWidth,title.rect.center.y);
            Vector2 local=hit.InverseTransformPoint(title.TransformPoint(end));
            local.x=Mathf.Min(local.x+17,hit.rect.xMax-14);
            arrow.localPosition=local;
        }
    }

    internal sealed class ToolCardMark : MaskableGraphic
    {
        internal string Role="";
        internal bool Selected;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            void Line(Vector2 from,Vector2 to)
            {
                int start=mesh.currentVertCount;
                var half=Vector2.Perpendicular(to-from).normalized*1.25f;
                mesh.AddVert(from+half,color,Vector2.zero);
                mesh.AddVert(to+half,color,Vector2.zero);
                mesh.AddVert(to-half,color,Vector2.zero);
                mesh.AddVert(from-half,color,Vector2.zero);
                mesh.AddTriangle(start,start+1,start+2);
                mesh.AddTriangle(start,start+2,start+3);
            }
            if(Role is "tool.increase" or "tool.decrease")
            {
                Line(new Vector2(-8,0),new Vector2(8,0));
                if(Role=="tool.increase")Line(new Vector2(0,-8),new Vector2(0,8));
                return;
            }
            if(Role=="tool.limit")
            {
                var top=Vector2.up*6;
                var right=Vector2.right*6;
                Line(top,right);Line(right,-top);Line(-top,-right);Line(-right,top);
                if(Selected)
                {
                    Line(Vector2.left*4,Vector2.right*4);
                    Line(Vector2.down*4,Vector2.up*4);
                }
                return;
            }
            if(Role is "tool.entry" or "tool.launch")
            {
                Line(new Vector2(-4,7),new Vector2(3.8f,-.8f));
                Line(new Vector2(-4,-7),new Vector2(3.8f,.8f));
                return;
            }
            if(Role=="tool.disclosure")
            {
                Line(new Vector2(-7,3.5f),new Vector2(.85f,-4.35f));
                Line(new Vector2(7,3.5f),new Vector2(-.85f,-4.35f));
                return;
            }
            if(Role=="tool.gear")
            {
                // Eight teeth with a circular centre. One mesh, independent of font glyph coverage.
                for(int i=0;i<=32;i++)
                {
                    float angle=(i-.5f)*Mathf.PI/16;
                    var ray=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                    mesh.AddVert(ray*4.4f,color,Vector2.zero);
                    mesh.AddVert(ray*(i%4<2?12.5f:9.3f),color,Vector2.zero);
                    if(i==0)continue;
                    int last=i*2;
                    mesh.AddTriangle(last-2,last-1,last);
                    mesh.AddTriangle(last,last-1,last+1);
                }
                return;
            }
            Vector2 Tip(int step)
            {
                var angle=(15*step-135)*Mathf.Deg2Rad;
                return 8*new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
            }
            for(int step=0;step<19;step++)Line(Tip(step),Tip(step+1));
            Line(new Vector2(-8,9),new Vector2(-8,2));
            Line(new Vector2(-9,2),new Vector2(-2,2));
        }
    }
}
