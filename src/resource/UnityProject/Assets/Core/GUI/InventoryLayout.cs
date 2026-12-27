#nullable disable
using System;
using Aura.Core.Api.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Aura.Core.Presentation
{
    // Detail sheet with a stable coordinate system. Redraws retain the same inputs and art leases.
    public sealed class InventoryLayout : LayoutGroup
    {
        const int Width=1680, Height=826;
        public override void CalculateLayoutInputVertical()=>SetLayoutInputForAxis(0,0,1,1);
        public override void SetLayoutHorizontal()=>Arrange();
        public override void SetLayoutVertical()=>Arrange();
        void Arrange()
        {
            var room=rectTransform.rect;
            float scale=Mathf.Min(room.width/Width,room.height/Height);
            if(scale<=0)return;
            float x=(room.width-Width*scale)*.5f,y=(room.height-Height*scale)*.5f;
            foreach(var rect in rectChildren)
            {
                if(!rect.TryGetComponent<InventoryPosition>(out var tile))continue;
                var cell=tile.Data;
                if(cell==null)continue;
                rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
                rect.localScale=new Vector3(scale,scale,1);
                rect.sizeDelta=new Vector2(cell.W,cell.H);
                rect.anchoredPosition=new Vector2(x+cell.X*scale,-y-cell.Y*scale);
            }
        }
        static readonly Color32 gold=new(250,223,150,255),white=new(244,238,230,255),
            dim=new(201,195,218,255),mint=new(96,235,206,255),night=new(10,7,41,255);
        public static void Illustrate(RectTransform rect,Sprite sprite)
        {
            var part=rect.Find("InventoryArt");
            if(!part||!sprite)return;
            rect.GetComponent<InventoryPosition>().Show(sprite);
        }
        static void Position(RectTransform r,int x,int y,int w,int h)
        {
            r.anchorMin=r.anchorMax=new Vector2(0,1);
            r.sizeDelta=new Vector2(w,h);
            r.anchoredPosition=new Vector2(x+r.pivot.x*w,-y-(1-r.pivot.y)*h);
        }
        static RectTransform Make(RectTransform parent,string name,int x,int y,int w,int h)
        {
            var obj=new GameObject(name,typeof(RectTransform));
            obj.layer=parent.gameObject.layer;
            var r=(RectTransform)obj.transform;r.SetParent(parent,false);
            Position(r,x,y,w,h);return r;
        }
        public static void Bind(RectTransform r,InventoryCell c,CommonTheme theme,Action<string,string> send,Func<long> generation=null)
        {
            int w=c.W,h=c.H;
            r.gameObject.AddComponent<InventoryPosition>().Data=c;
            if(c.Kind=="Column")return;
            if(c.AllowInspect&&send!=null)
                r.gameObject.AddComponent<InventoryInspect>().Setup(send,generation);
            if(c.DragGroup!="")
            {
                var drag=r.gameObject.AddComponent<InventoryDrag>();
                drag.Setup(send,generation);
            }
            var label=r.GetComponentInChildren<TMP_Text>(true);
            if(c.Kind=="ConfirmedInput")
            {
                foreach(var text in r.GetComponentsInChildren<TMP_Text>(true))
                    if(text.name=="Value"){text.alignment=TextAlignmentOptions.Midline;text.margin=Vector4.zero;}
                return;
            }
            if(!label||c.Kind is "Search" or "Input"||c.Style=="Section")return;
            if(c.Kind=="Button"&&c.Style is "" or "Danger" or "Segment" or "Primary" or "Less" or "More")
            {
                label.enableAutoSizing=true;label.fontSizeMax=c.Style is "Less" or "More"?31:22;
                label.fontSizeMin=15;label.textWrappingMode=TextWrappingModes.NoWrap;
                label.overflowMode=TextOverflowModes.Ellipsis;
                if(c.Style is "Less" or "More")label.margin=Vector4.zero;
                return;
            }
            label.raycastTarget=false;
            var plate=r.GetComponent<Image>();
            if(plate&&c.Kind=="Button")
            {
                plate.sprite=null;plate.color=Color.clear;
                foreach(Transform child in r)
                    if(child.name is "ButtonRim" or "ToolEntry" or "Selection" or "Choice")child.gameObject.SetActive(false);
            }
            Image Block(string name,int x,int y,int width,int height,Color32 color,string layer=null)
            {
                var image=Make(r,name,x,y,width,height).gameObject.AddComponent<Image>();
                if(layer!=null&&theme!=null)DetailSurface.Paint(image,theme,layer);
                image.color=color;image.raycastTarget=false;return image;
            }
            void Caption(string name,int x,int y,int width,int height,string value,int size,Color32 color,
                bool left=false,bool wrap=false)
            {
                if(string.IsNullOrEmpty(value)&&!c.IsTile)return;
                var text=Make(r,name,x,y,width,height).gameObject.AddComponent<TextMeshProUGUI>();
                if(label.font)text.font=label.font;
                text.raycastTarget=false;text.richText=false;
                text.color=color;text.text=value;text.margin=Vector4.zero;
                text.fontSize=size;text.enableAutoSizing=true;text.fontSizeMin=Mathf.Max(14,size-5);text.fontSizeMax=size;
                text.alignment=left?TextAlignmentOptions.MidlineLeft:TextAlignmentOptions.Midline;
                text.textWrappingMode=wrap?TextWrappingModes.Normal:TextWrappingModes.NoWrap;
                text.overflowMode=TextOverflowModes.Ellipsis;
                if(c.Style!="ScrollText")return;
                text.alignment=TextAlignmentOptions.TopLeft;
                text.enableAutoSizing=false;
                text.overflowMode=TextOverflowModes.Overflow;
                // The editor supplies its local preview font after this layout has been bound.
                float needed=text.font?Mathf.Ceil(text.GetPreferredValues(value,width,Mathf.Infinity).y):height;
                if(text.font&&needed<=height)return;
                var clip=Make(r,"Viewport",x,y,width,height);
                clip.gameObject.AddComponent<RectMask2D>();
                var hit=clip.gameObject.AddComponent<Image>();hit.color=Color.clear;
                var content=text.rectTransform;
                content.SetParent(clip,false);
                content.pivot=new Vector2(0,1);
                Position(content,0,0,width,Mathf.CeilToInt(needed));
                var scroll=clip.gameObject.AddComponent<ScrollRect>();
                scroll.horizontal=false;scroll.vertical=true;scroll.scrollSensitivity=40;
                scroll.movementType=ScrollRect.MovementType.Clamped;
                scroll.viewport=clip;scroll.content=content;
            }
            void Art(int x,int y,int width,int height)
            {
                if(c.Art==""&&!c.IsTile)return;
                Block("InventoryArt",x,y,width,height,new Color32(255,255,255,0));
            }
            void Panel(string id)
            {
                var image=Block("Surface",0,0,w,h,Color.white,id);
                image.transform.SetAsFirstSibling();
            }
            void Portrait(int side)
            {
                int y=(h-side)/2;
                Block("PortraitRim",18,y,side,side,gold,"ButtonFace");
                Art(20,y+2,side-4,side-4);
            }
            // Text components may sit on the prefab root, so keep the owning Graphic alive.
            label.text="";
            switch(c.Style)
            {
                case "Panel":Panel("SubtleSheet");break;
                case "Rule":Block("Line",0,0,w,h,new Color32(145,133,177,90));break;
                case "Bar":Block("Fill",0,0,w,h,new Color32(151,137,195,255));break;
                case "Card":case "Mini":case "Large":
                    r.gameObject.AddComponent<CardDisplay>().Create(c,label,theme);break;
                case "Icon":Art(0,0,w,h);break;
                case "Row":case "ReadOnlyRow":
                    if(c.Style=="Row")Panel("Candidate");
                    else Block("Rule",0,h-1,w,1,new Color32(120,112,150,110));
                    Portrait(56);
                    Caption("Title",104,0,w/4-28,h,c.Text,22,white,true);
                    break;
                case "Entry":
                    Caption("Title",18,0,228,h,c.Text,21,white,true);
                    Caption("State",246,0,w-255,h,c.Note,19,dim);
                    Block("Rule",0,h-1,w,1,new Color32(116,107,148,130));break;
                case "Preset":
                    Panel(c.Selected?"CandidateSelected":"Candidate");
                    Art(15,15,66,66);
                    Caption("Title",102,10,w-124,38,c.Text,23,white,true);
                    Caption("Scope",102,49,w-124,32,c.Note,18,dim,true);break;
                case "Line":
                    Caption("Grip",1,0,26,h,"⁝",25,dim);
                    Art(34,7,50,50);
                    Caption("Title",98,0,w-100,h,c.Text,20,white,true);
                    Block("Rule",0,h-1,w,1,new Color32(100,91,129,134));break;
                case "Bench":
                    Panel("CandidateSelected");Art(14,12,80,80);
                    Caption("Title",108,0,146,h,c.Text,21,gold,true);break;
                case "Preview":
                    Panel("Sheet");Art(30,12,112,112);
                    Caption("Title",168,11,240,48,c.Text,24,gold,true);break;
                case "Relic":case "Slot":case "Vacant":
                    bool slot=c.Style!="Relic";
                    if(slot)Block("Socket",27,14,116,116,new Color32(160,145,196,130),"FocusCorners");
                    Art((w-88)/2,slot?28:12,88,88);
                    Caption("Title",2,h-44,w-4,40,c.Text,20,white);
                    Block("Taken",w-58,80,32,30,new Color32(11,60,60,255),"ButtonFace").enabled=c.Badge!="";
                    Caption("Mark",w-58,80,32,30,c.Badge,22,mint);
                    break;
                case "Link":
                    Caption("Title",0,0,w,h,c.Text,c.Text.Length==1?32:20,gold);break;
                default:
                    Caption("Text",0,0,w,h,c.Text,c.Size,c.Style is "Gold" or "Right"?gold:c.Style=="Mint"?mint:c.Style=="Muted"?dim:white,
                        c.Style!="Center"&&c.Style!="Right"&&c.Style!="Mint",c.Style is "Wrap" or "ScrollText");break;
            }
            if(c.Kind=="Button"&&(c.Selected||c.Style is "Card" or "Line" or "Slot" or "Bench" or "Relic"))
            {
                var margin=c.Style=="Card"?6:2;
                var halo=Block("Selected",-margin,-margin,w+margin*2,h+margin*2,Color.white,"FocusCorners");
                halo.enabled=c.Selected;
                if(c.Art!=""||c.IsTile)
                {
                    var highlight=r.gameObject.AddComponent<InventoryHighlight>();
                    highlight.Halo=halo;
                    highlight.Refresh();
                }
            }
        }


        internal static void PatchMetric(RectTransform rect,InventoryCell cell)
        {
            var anchor=rect.GetComponent<InventoryPosition>();
            var old=anchor.Data;anchor.Data=cell;
            if(cell.Style=="Bar")
                ((RectTransform)rect.Find("Fill")).sizeDelta=new Vector2(cell.W,cell.H);
            else if(cell.Text!=old.Text)rect.Find("Text").GetComponent<TMP_Text>().text=cell.Text;
            if(old.Y!=cell.Y||old.H!=cell.H)LayoutRebuilder.MarkLayoutForRebuild(rect);
        }

        // Keep every optional slot alive. A badge, tag or illustration can appear after the first draw.
        public static void PatchTile(RectTransform r,InventoryCell next)
        {
            var position=r.GetComponent<InventoryPosition>();
            var old=position.Data;
            position.Data=next;
            void Set(string part,string value)
            {
                var child=r.Find(part);
                if(child)child.GetComponent<TMP_Text>().text=value;
            }
            if(r.TryGetComponent<CardDisplay>(out var card))card.Refresh(old,next);
            else
            {
                if(old==null||old.Text!=next.Text)Set("Title",next.Text);
                if(old==null||old.Badge!=next.Badge)
                {
                    var badge=r.Find("Taken");
                    if(badge)badge.GetComponent<Image>().enabled=next.Badge!="";
                    Set("Mark",next.Badge);
                }
            }
            if(old==null||old.Selected!=next.Selected||!old.SameTarget(next))
                if(r.TryGetComponent<InventoryHighlight>(out var mark))mark.Refresh();
            if(old==null||old.X!=next.X||old.Y!=next.Y)LayoutRebuilder.MarkLayoutForRebuild(r);
        }

        public static void ClearTile(RectTransform r)
        {
            var anchor=r.GetComponent<InventoryPosition>();
            anchor.Show(null);
            anchor.Data=null;
            if(r.TryGetComponent<CardDisplay>(out var card)){card.Clear();return;}
            foreach(var part in new[]{"Title","Cost","Rank","Description","Tag","Count","Mark"})
            {
                var child=r.Find(part);
                if(child)child.GetComponent<TMP_Text>().text="";
            }
        }
    }
    public sealed class InventoryPosition:MonoBehaviour
    {
        public InventoryCell Data;
        internal void Show(Sprite sprite)
        {
            var art=transform.Find("InventoryArt");
            if(!art)return;
            var image=art.GetComponent<Image>();
            image.preserveAspect=true;image.sprite=sprite;image.color=sprite?Color.white:Color.clear;
        }
    }
    // Only an explicit right click inspects a candidate. Hover and focus never change selection.
    public sealed class InventoryInspect:MonoBehaviour,IPointerClickHandler,IPointerDownHandler
    {
        Action<string,string> send;
        Func<long> generation;
        long? press;
        int pointer;
        internal void Setup(Action<string,string> dispatch,Func<long> version){send=dispatch;generation=version;}
        public void OnPointerDown(PointerEventData e){pointer=e.pointerId;press=e.button==PointerEventData.InputButton.Right?generation?.Invoke()??0:null;}
        void OnDisable()=>press=null;
        public void OnPointerClick(PointerEventData e)
        {
            var down=press;press=null;
            if(e.button!=PointerEventData.InputButton.Right||pointer!=e.pointerId||e.dragging||down!=(generation?.Invoke()??0))return;
            e.Use();Inspect();
        }
        public void Inspect()
        {
            var cell=GetComponent<InventoryPosition>().Data;
            if(!isActiveAndEnabled||cell==null||!cell.AllowInspect||!cell.Enabled)return;
            send?.Invoke(cell.Key,InventoryCell.InspectAction);
        }
    }
    public sealed class InventoryHighlight:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,ISelectHandler,IDeselectHandler,IPointerDownHandler,IPointerUpHandler
    {
        internal Image Halo;
        bool over,focused,pressed;
        internal void Refresh(bool related=false)
        {
            var cell=GetComponent<InventoryPosition>().Data;
            if(cell==null||!Halo)return;
            Halo.enabled=cell.Enabled&&(cell.Selected||over||focused||related);
            Halo.color=pressed?new Color(1,.75f,.4f,.82f):focused||cell.Selected&&cell.Style!="Line"?Color.white:
                new Color(1,1,1,over?.67f:.34f);
        }
        public void OnPointerDown(PointerEventData e){pressed=e.button==PointerEventData.InputButton.Left;Refresh();}
        public void OnPointerUp(PointerEventData e){pressed=false;Refresh();}
        public void OnPointerEnter(PointerEventData e){over=true;Show(true);}
        public void OnPointerExit(PointerEventData e){over=false;Show(focused);}
        public void OnSelect(BaseEventData e){focused=true;Show(true);}
        public void OnDeselect(BaseEventData e){focused=false;Show(over);}
        void OnDisable()
        {
            bool previous=over||focused;
            over=focused=pressed=false;
            if(previous&&transform.parent&&transform.parent.gameObject.activeInHierarchy)Show(false);
        }
        void Show(bool visible)
        {
            if(!transform.parent||!TryGetComponent<InventoryPosition>(out var anchor))return;
            var from=anchor.Data;
            if(from==null)return;
            foreach(Transform part in transform.parent)
            {
                if(!part.TryGetComponent<InventoryPosition>(out var peer)||peer.Data==null)continue;
                var cell=peer.Data;
                if(!part.TryGetComponent<InventoryHighlight>(out var mark)||!mark.Halo)continue;
                bool related=from.Art!=""&&cell.Art==from.Art&&cell.ArtKind==from.ArtKind;
                mark.Refresh(visible&&related);
            }
        }
    }
    // A drop carries only a live source key. The host still verifies the mounted page and group.
    public sealed class InventoryDrag:MonoBehaviour,IPointerDownHandler,IBeginDragHandler,IDragHandler,IEndDragHandler,IDropHandler
    {
        Action<string,string> send;
        CanvasGroup opacity;
        Func<long> generation;
        long? started;
        long? pressed;
        int pointer;
        InventoryCell source;
        InventoryCell cell=>GetComponent<InventoryPosition>().Data;
        float before;
        internal void Setup(Action<string,string> dispatch,Func<long> version)
        {send=dispatch;generation=version;}
        public void OnPointerDown(PointerEventData data)
        {
            if(data.button!=PointerEventData.InputButton.Left||started.HasValue)return;
            pointer=data.pointerId;
            pressed=generation?.Invoke()??0;
            source=cell;
        }
        public void OnBeginDrag(PointerEventData data)
        {
            data.eligibleForClick=false;
            if(data.button!=PointerEventData.InputButton.Left||pointer!=data.pointerId||
                pressed!=(generation?.Invoke()??0)||source==null||!source.SameTarget(cell))return;
            started=pressed;pressed=null;
            if(!TryGetComponent(out opacity))opacity=gameObject.AddComponent<CanvasGroup>();
            before=opacity.alpha;opacity.alpha=.55f;
        }
        public void OnDrag(PointerEventData data){}
        void Cancel(){if(started.HasValue&&opacity)opacity.alpha=before;pressed=started=null;source=null;}
        void OnDisable()=>Cancel();
        public void OnEndDrag(PointerEventData data){if(data.pointerId==pointer)Cancel();}
        public void OnDrop(PointerEventData data)
        {
            var src=data.pointerDrag?data.pointerDrag.GetComponent<InventoryDrag>():null;
            if(src&&src!=this&&src.isActiveAndEnabled&&src.transform.parent==transform.parent&&
                src.pointer==data.pointerId&&data.button==PointerEventData.InputButton.Left&&
                src.started==(generation?.Invoke()??0)&&src.started==(src.generation?.Invoke()??0)&&
                cell!=null&&src.source!=null&&src.source.SameTarget(src.cell)&&cell.DragGroup==src.cell.DragGroup)
            {
                var key=src.cell.Key;
                src.Cancel();
                send?.Invoke(cell.Key,key);
            }
        }
    }
}
