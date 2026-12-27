#nullable enable
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    internal sealed class FloatingCaptionLayout:MonoBehaviour,ILayoutElement
    {
        internal TMP_Text Caption=null!;
        public int layoutPriority=>5;
        public float minWidth=>-1;
        public float preferredWidth=>-1;
        public float flexibleWidth=>-1;
        public float minHeight=>Expand?preferredHeight:-1;
        internal bool Expand;
        public float preferredHeight{get;private set;}=-1;
        public float flexibleHeight=>-1;
        public void CalculateLayoutInputHorizontal(){}
        public void CalculateLayoutInputVertical()
        {
            float width=((RectTransform)transform).rect.width;
            if(Caption==null||Caption.font==null||width<=0){preferredHeight=-1;return;}
            if(Caption.transform!=transform&&Caption.rectTransform.rect.width>0)
                width=Mathf.Min(width,Caption.rectTransform.rect.width);
            var inset=Caption.margin;
            float usable=Mathf.Max(1,width-inset.x-inset.z);
            preferredHeight=Mathf.Ceil(Caption.GetPreferredValues(Caption.text,usable,Mathf.Infinity).y+inset.y+inset.w)+8;
        }
    }

    // The centre field owns both draft actions. During an edit it borrows the
    // two end caps without shrinking the number or firing a step operation.
    public sealed class DetailStepper : MonoBehaviour
    {
        RectTransform? editor;
        public bool IsEditing=>editor!=null;
        public void Edit(RectTransform field,RectTransform viewport,bool editing)
        {
            if(!editing&&editor!=field||transform.childCount<3||field.parent!=transform)return;
            editor=editing?field:null;
            transform.GetChild(0).gameObject.SetActive(!editing);
            transform.GetChild(2).gameObject.SetActive(!editing);
            if(field.TryGetComponent<LayoutElement>(out var cell))
                cell.minWidth=cell.preferredWidth=editing?216:112;
            if(!TryGetComponent<HorizontalLayoutGroup>(out _))
                field.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,editing?216:112);
            viewport.offsetMin=new Vector2(editing?62:10,0);
            viewport.offsetMax=new Vector2(editing?-62:-10,0);
        }
        public static void AnchorDraft(RectTransform part,bool accept)
        {
            part.anchorMin=part.anchorMax=new Vector2(accept?0:1,.5f);
            part.sizeDelta=new Vector2(52,52);
            part.anchoredPosition=new Vector2(accept?26:-26,0);
        }
        // A revision can replace the field without replacing the row.
        public void Rebind(Transform field)
        {
            if(ReferenceEquals(editor,null)||editor==field)return;
            editor=null;
            transform.GetChild(0).gameObject.SetActive(true);
        }
    }

    // Keep the input, its draft and the value sent to the provider strictly numeric.
    // Only the unfocused face of an explicitly selected unlimited option changes.
    [DisallowMultipleComponent]
    public sealed class StepLimitDisplay : MonoBehaviour,ISelectHandler,IDeselectHandler
    {
        Graphic? symbol;
        CanvasGroup? number;
        bool selected,focused,editing;
        public static void Set(Selectable field,Graphic value,bool unlimited)
        {
            if(!field.TryGetComponent<StepLimitDisplay>(out var display))
            {
                if(!unlimited)return;
                display=field.gameObject.AddComponent<StepLimitDisplay>();
                display.focused=EventSystem.current&&EventSystem.current.currentSelectedGameObject==field.gameObject;
                var glyph=display.symbol=Instantiate(value,value.transform.parent,false);
                glyph.name="UnlimitedValue";
                glyph.raycastTarget=false;
                if(glyph is TMP_Text tmp)tmp.text="∞";
                else if(glyph is Text text)text.text="∞";
                display.number=value.TryGetComponent<CanvasGroup>(out var visibility)?visibility:value.gameObject.AddComponent<CanvasGroup>();
            }
            display.selected=unlimited;
            display.Refresh();
        }
        public void Edit(bool active){editing=active;Refresh();}
        public void OnSelect(BaseEventData data){focused=true;Refresh();}
        public void OnDeselect(BaseEventData data){focused=false;Refresh();}
        void OnDisable(){focused=false;Refresh();}
        void Refresh()
        {
            if(!symbol||!number)return;
            bool show=selected&&!focused&&!editing;
            number.alpha=show?0:1;
            symbol.gameObject.SetActive(show);
        }
    }

    // The preview and live renderer use the same layout passes. Never rebuild controls on resize.
    public sealed class DetailLayout : VerticalLayoutGroup
    {
        public int ContentLimit;
        public const int FormWidth=1120;
        public bool Sheet,Log,FooterHint;
        internal bool FixedNavigation;
        public CommonTheme? Art;

        // Short values must not drift to the far edge of a full-width form. Columns
        // share a start position. Narrow rows may shrink the caption or stack.
        public static void AlignField(LayoutElement cell,int index,bool options)
        {
            var layout=cell.GetComponentInParent<DetailLayout>(true);
            if(!layout||!layout.Sheet)return;
            if(index==0)
            {
                cell.minWidth=0;cell.preferredWidth=layout.Log?276:272;cell.flexibleWidth=0;
            }
            else if(options)
            {
                cell.minWidth=300;cell.preferredWidth=388;cell.flexibleWidth=0;
            }
        }

        public override void SetLayoutHorizontal()
        {
            float width=rectTransform.rect.width;
            int inset=width<960?12:24;
            padding.left=padding.right=padding.top=padding.bottom=inset;
            for(int i=0;i<rectChildren.Count;i++)
            {
                var child=rectChildren[i];
                float available=Mathf.Max(0,width-2*inset);
                float limit=i==1?ContentLimit:0;
                if(i==1&&child.TryGetComponent<Image>(out _)&&child.TryGetComponent<DetailPicture>(out _))
                    limit=1440;
                float w=limit<=0?available:Mathf.Min(available,limit);
                SetChildAlongAxis(child,0,(width-w)*.5f,w);
            }
        }

        public override void SetLayoutVertical()
        {
            if(rectChildren.Count<2){base.SetLayoutVertical();return;}
            float hh=Mathf.Max(72,LayoutUtility.GetPreferredHeight(rectChildren[0]));
            float footer=rectChildren.Count>2?Mathf.Max(56,LayoutUtility.GetPreferredHeight(rectChildren[2])):FooterHint?56:0;
            float y=padding.top+hh+spacing;
            float bottom=rectTransform.rect.height-padding.bottom-footer;
            float h=Mathf.Max(0,bottom-y-(footer>0?spacing:0));
            float fit=Sheet?Mathf.Min(h,Log?604:584):h;
            if(Log&&rectChildren[1].TryGetComponent<DetailPanes>(out var panes))
                fit=Mathf.Clamp(panes.BodyHeight,fit,h);
            if(rectChildren[1].TryGetComponent<DetailPicture>(out _))fit=Mathf.Min(810,h);
            SetChildAlongAxis(rectChildren[0],1,padding.top,hh);
            float offset=Log?Mathf.Min(h-fit,Mathf.Max(0,h-604)*.44f):(h-fit)*.44f;
            if(Log&&FixedNavigation)
            {
                // The rail stays put when switching between short forms and scrolling lists.
                offset=0;fit=h;
            }
            SetChildAlongAxis(rectChildren[1],1,y+offset,fit);
            if(rectChildren.Count>2)SetChildAlongAxis(rectChildren[2],1,bottom,footer);
            bool hint=rectChildren.Count<3||rectChildren[2].TryGetComponent<DetailFooter>(out _)&&rectTransform.rect.width>=1300;
            if(Hint)Hint.alpha=hint?1:0;
        }
        internal CanvasGroup? Hint;

        public void Configure(string layout,string body,bool split,Image surface,CommonTheme? art)
        {
            Art=art;
            Sheet=body=="detail.sheet"||layout=="Form"&&split;
            Log=Sheet&&split;
            FooterHint=Sheet||layout is "Objects" or "Resources"||body=="gui.inventory";
            ContentLimit=layout switch{"Form"=>Log?1428:FormWidth,"Objects"=>1536,"Resources"=>1680,_=>0};
            childControlHeight=childControlWidth=childForceExpandWidth=true;
            childForceExpandHeight=false;
            childAlignment=TextAnchor.UpperCenter;
            spacing=16;
            DetailSurface.Frame(this,surface,art);
            surface.raycastTarget=true;
        }

        public static void Tile(HorizontalOrVerticalLayoutGroup group,Image surface)
        {
            group.padding=new RectOffset(12,12,12,12);
            group.spacing=10;
            group.childForceExpandHeight=false;
            surface.sprite=null;
            surface.color=new Color32(29,26,60,255);
        }

        public static void MeasureCaption(GameObject owner,TMP_Text label,bool expand=false)
        {
            var measurement=owner.AddComponent<FloatingCaptionLayout>();
            measurement.Caption=label;measurement.Expand=expand;
        }

        public static int ImageHeight(RectTransform item,bool roster)
        {
            if(item.GetComponentInParent<DetailGridLayout>()!=null)return roster?248:148;
            return item.GetComponentInParent<DetailLayout>()!=null?320:180;
        }

        public static void HeaderCell(LayoutElement cell,int index,int count,bool compactClose)
        {
            cell.layoutPriority=6;
            bool title=index==count-2;
            cell.flexibleWidth=title?1:0;
            cell.minWidth=cell.preferredWidth=title?0:index==count-1&&compactClose?64:168;
            cell.minHeight=Mathf.Max(title?72:compactClose?64:52,cell.minHeight);
            cell.preferredHeight=title?-1:compactClose?64:52;
        }

        public static bool IsTileAction(Transform action)=>
            action.parent!=null&&action.parent.parent!=null&&action.parent.parent.TryGetComponent<DetailGridLayout>(out _);

        public static void TileAction(Image fill,TMP_Text label)
        {
            fill.sprite=null;
            fill.type=Image.Type.Simple;
            fill.color=new Color32(45,39,73,255);
            label.fontSize=21;
            label.margin=new Vector4(8,5,8,5);
            label.textWrappingMode=TextWrappingModes.Normal;
            label.overflowMode=TextOverflowModes.Overflow;
            label.alignment=TextAlignmentOptions.Center;
        }

        public static void ToolCell(LayoutElement cell,int index,int count)
        {
            cell.layoutPriority=6;
            bool expand=index==count-2;
            cell.flexibleWidth=expand?1:0;
            cell.minWidth=cell.preferredWidth=expand?0:index==count-1?168:304;
            cell.minHeight=Mathf.Max(50,cell.minHeight);
            cell.preferredHeight=-1;
        }

        public static void NumberCell(LayoutElement cell,int index)
        {
            cell.layoutPriority=6;
            cell.flexibleWidth=0;
            var step=cell.transform.parent.GetComponent<DetailStepper>();
            if(index==1&&step)step.Rebind(cell.transform);
            // Reconcile one child at a time. The retired input may still occupy index 2
            // until its successor has been placed, so only touch the arriving cap here.
            if(step&&index is 0 or 2)cell.gameObject.SetActive(!step.IsEditing);
            cell.minWidth=cell.preferredWidth=index==1?(step&&step.IsEditing?216:112):index==3?108:52;
            cell.minHeight=cell.preferredHeight=52;
        }
    }

    /// <summary>Measure the text at its assigned width, then share the tallest height within each row only.</summary>
    public sealed class DetailGridLayout : LayoutGroup
    {
        public int Limit=3, Minimum=280;
        public int Gap=16;
        public static int PageSize(Vector2 canvas,bool subjects)
        {
            int gap=subjects?24:16;
            float width=Mathf.Min(canvas.x-76,subjects?1536:1680);
            int count=Mathf.Clamp(Mathf.FloorToInt((width+gap)/((subjects?340:300)+gap)),1,subjects?3:4);
            float available=canvas.y-(subjects?468:316);
            return count*Mathf.Clamp(Mathf.FloorToInt((available+gap)/((subjects?480:240)+gap)),1,subjects?3:6);
        }
        int columns=1;
        readonly List<float> heights=new List<float>();
        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            SetLayoutInputForAxis(0,0,1,0);
        }
        public override void SetLayoutHorizontal()
        {
            float available=Mathf.Max(0,rectTransform.rect.width);
            columns=Mathf.Clamp(Mathf.FloorToInt((available+Gap)/(Minimum+Gap)),1,Mathf.Max(1,Limit));
            float width=(available-(columns-1)*Gap)/columns;
            for(int i=0;i<rectChildren.Count;i++)
                SetChildAlongAxis(rectChildren[i],0,(i%columns)*(width+Gap),width);
        }
        public override void CalculateLayoutInputVertical()
        {
            heights.Clear();
            for(int i=0;i<rectChildren.Count;i++)
            {
                if(i%columns==0)heights.Add(0);
                int row=i/columns;
                heights[row]=Mathf.Max(heights[row],LayoutUtility.GetPreferredHeight(rectChildren[i]));
            }
            float height=Mathf.Max(0,heights.Count-1)*Gap;
            foreach(float row in heights)height+=row;
            SetLayoutInputForAxis(height,height,0,1);
        }
        public override void SetLayoutVertical()
        {
            float y=0;
            for(int i=0;i<rectChildren.Count&&i/columns<heights.Count;i++)
            {
                float height=heights[i/columns];
                SetChildAlongAxis(rectChildren[i],1,y,height);
                if(i%columns==columns-1)y+=height+Gap;
            }
        }
    }

    // Keep both lists visible when there is no room for readable side-by-side columns.
    public sealed class DetailPanes : LayoutGroup
    {
        public float Ratio=.4f;
        public bool Portrait;
        public float BodyHeight {get;private set;}
        public int Gap=16;
        bool vertical;
        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            SetLayoutInputForAxis(0,0,1,0);
        }
        public override void CalculateLayoutInputVertical()
        {
            BodyHeight=0;
            foreach(var child in rectChildren)
                if(child.TryGetComponent<ScrollRect>(out var list)&&list.content)
                    BodyHeight=Mathf.Max(BodyHeight,LayoutUtility.GetPreferredHeight(list.content));
            SetLayoutInputForAxis(80,80,1,1);
        }
        public override void SetLayoutHorizontal()
        {
            float w=rectTransform.rect.width;
            vertical=w<840||w*Mathf.Min(Ratio,1-Ratio)<250;
            Place(0,w,!vertical);
        }
        public override void SetLayoutVertical()
        {
            Place(1,rectTransform.rect.height,vertical);
            foreach(var child in rectChildren)
                if(child.TryGetComponent<PreferenceScroll>(out var indicator))indicator.Measure();
        }
        void Place(int axis,float available,bool split)
        {
            float limit=Mathf.Max(0,available);
            float first=split?Mathf.Max(0,(limit-Gap)*Ratio):limit;
            for(int i=0;i<rectChildren.Count;i++)
            {
                float start=split&&i!=0?first+Gap:0;
                SetChildAlongAxis(rectChildren[i],axis,start,i==0?first:Mathf.Max(0,limit-start));
            }
        }
    }
}
