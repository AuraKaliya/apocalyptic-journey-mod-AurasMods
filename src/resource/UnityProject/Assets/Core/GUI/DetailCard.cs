#nullable disable
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // A card keeps the original action as its only Selectable. All visual siblings
    // are passive and share the same measured bounds in the editor and the host.
    public sealed class DetailCard : VerticalLayoutGroup
    {
        public string Kind {get; private set;}
        CommonTheme art;
        Image fill,arrow;
        public static bool IsCard(string key)=>key is "detail.subject" or "detail.material" or "detail.candidate";
        public void Setup(string key,Image surface,CommonTheme theme)
        {
            Kind=key;art=theme;fill=surface;
            surface.raycastTarget=false;
            SetSelected(false);
        }
        void SetSelected(bool selected)
        {
            DetailSurface.Paint(fill,art,selected?"CandidateSelected":Kind=="detail.candidate"?"Candidate":"SubtleSheet");
        }

        public void BindCell(RectTransform child,int index,string resource,bool selected)
        {
            bool candidate=Kind=="detail.candidate",role=Kind=="detail.subject";
            if(index==1 && child.TryGetComponent<DetailPicture>(out _))return;
            bool action=child.Find("Busy")!=null;
            var label=child.GetComponentInChildren<TMP_Text>(true);
            if(index==0)
            {
                SetSelected(candidate&&selected);
                if(!candidate&&art!=null&&action&&!child.Find("EntryArrow"))
                {
                    arrow=DetailSurface.Layer(art,"ToolEntry",child);
                    arrow.name="EntryArrow";
                }
            }
            if(!label)return;
            label.enableAutoSizing=false;
            label.alignment=TextAlignmentOptions.MidlineLeft;
            label.fontSize=index==0?(role?28:candidate?25:21):role&&index==2?22:candidate?20:18;
            label.fontStyle=index==0&&role?FontStyles.Bold:FontStyles.Normal;
            label.margin=Vector4.zero;
            label.textWrappingMode=TextWrappingModes.Normal;
            label.overflowMode=TextOverflowModes.Ellipsis;
            label.color=index==0&&(role||selected)||resource=="detail.pending"?new Color32(255,229,161,255):
                resource=="detail.current"?new Color32(115,224,195,255):
                index==0||role&&index==2?new Color32(241,237,223,255):new Color32(200,194,216,255);
            if(index==3)label.alignment=TextAlignmentOptions.MidlineRight;
            if(candidate&&index==3&&art!=null&&resource is "detail.current" or "detail.pending")
            {
                label.margin=new Vector4(24,0,0,0);
                if(child.Find("StateMark"))return;
                var mark=DetailSurface.Layer(art,resource=="detail.current"?"CurrentMark":"SelectedLozenge",child);
                mark.name="StateMark";
                DetailSurface.Anchor(mark.rectTransform,0,.5f,0,.5f,0,-10,24,10);
                mark.preserveAspect=true;
            }
        }

        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            SetLayoutInputForAxis(0,0,1,0);
        }
        public override void CalculateLayoutInputVertical()
        {
            bool candidate=Kind=="detail.candidate",role=Kind=="detail.subject";
            float height=candidate?150:role?480:240;
            float Measure(RectTransform item,float w,float normal)
            {
                var caption=item.GetComponentInChildren<TMP_Text>(true);
                if(!caption||!caption.font)return 0;
                return Mathf.Max(0,Mathf.Ceil(caption.GetPreferredValues(caption.text,Mathf.Max(8,w),Mathf.Infinity).y)-normal);
            }
            float width=rectTransform.rect.width;
            if(rectChildren.Count>0)
                height+=Measure(rectChildren[0],candidate?width-318:width-(role?88:62),role?56:candidate?46:28);
            SetLayoutInputForAxis(height,height,0,1);
        }
        public override void SetLayoutHorizontal()=>Place(0);
        public override void SetLayoutVertical()=>Place(1);
        void Place(int axis)
        {
            float w=rectTransform.rect.width,h=rectTransform.rect.height;
            bool candidate=Kind=="detail.candidate",role=Kind=="detail.subject";
            float pic=candidate?Mathf.Clamp(w*.24f,66,132):0;
            float right=candidate?Mathf.Clamp(w*.19f,88,108):Mathf.Min(172,w*.38f);
            void Cell(int index,float x,float top,float width,float height)
            {
                if(index>=rectChildren.Count)return;
                var r=rectChildren[index];
                if(index==0&&r.Find("Label") is RectTransform caption)
                {
                    SetChildAlongAxis(r,axis,0,axis==0?w:h);
                    if(axis==1)
                    {
                        DetailSurface.Anchor(caption,0,1,1,1,x,-top-height,x+width-w,-top);
                        if(arrow)DetailSurface.Anchor(arrow.rectTransform,1,1,1,1,-42,-(role?51:h-23),-24,-(role?30:h-44));
                    }
                }
                else SetChildAlongAxis(r,axis,axis==0?x:top,Mathf.Max(1,axis==0?width:height));
            }
            if(candidate)
            {
                float left=pic+38;
                Cell(0,left,20,w-left-right-44,h-82);
                Cell(1,14,14,pic,h-28);
                Cell(2,left,h-62,w-left-right-30,38);
                Cell(3,w-right-24,8,right,h-16);
            }
            else if(role)
            {
                Cell(0,24,8,w-84,h-416);
                Cell(1,16,h-402,w-32,312);
                Cell(2,24,h-86,w-56-right,80);
                Cell(3,w-right-24,h-86,right,80);
            }
            else
            {
                Cell(0,18,175,w-62,h-206);
                Cell(1,8,8,w-16,164);
                Cell(2,18,h-35,w-62,28);
            }
        }
    }

    // The image lease stays on the media widget. This adaptor only describes how
    // much of a still fits inside its slot. Large previews always use contain.
    [ExecuteAlways]
    public sealed class DetailPicture : MonoBehaviour
    {
        string mode;
        Image graphic;
        public void Setup(Image surface,CommonTheme theme,string kind)
        {
            mode=kind;surface.raycastTarget=false;
            if(!TryGetComponent<RectMask2D>(out _))gameObject.AddComponent<RectMask2D>();
            if(theme==null)return;
            bool large=kind is "preview" or "portrait";
            DetailSurface.Paint(surface,theme,large?"Candidate":"SubtleSheet");
            var dial=DetailSurface.Layer(theme,"AstralDial",transform);
            dial.preserveAspect=true;
            dial.color=new Color(1,.91f,.76f,large?.12f:.22f);
            DetailSurface.Anchor(dial.rectTransform,0,0,1,1,6,6,-6,-6);
            if(large)
            {
                var border=DetailSurface.Layer(theme,"PortraitFrame",transform);
                DetailSurface.Anchor(border.rectTransform,0,0,1,1,0,0,0,0);
            }
            else if(kind=="detail.subject")
            {
                var fade=DetailSurface.Layer(theme,"PortraitFade",transform);
                DetailSurface.Anchor(fade.rectTransform,0,0,1,0,0,0,0,68);
            }
        }
        public void Fit(Image image)
        {
            graphic=image;graphic.raycastTarget=false;
            if(mode is "preview" or "portrait")
            {
                graphic.preserveAspect=true;
                if(mode=="portrait")graphic.rectTransform.pivot=new Vector2(.5f,0);
                var border=transform.Find("PortraitFrame");
                if(border)border.SetAsLastSibling();
                return;
            }
            if(mode=="detail.subject")
            {
                var fade=transform.Find("PortraitFade");
                if(fade)fade.SetAsLastSibling();
            }
            Resize();
        }
        void OnRectTransformDimensionsChange(){if(graphic)Resize();}
        void Resize()
        {
            if(!graphic||!graphic.sprite||mode is "preview" or "portrait")return;
            var box=((RectTransform)transform).rect;
            if(box.width<=1||box.height<=1)return;
            var rect=graphic.sprite.rect;
            float scale=Mathf.Max(box.width/rect.width,box.height/rect.height);
            bool landscape=mode=="detail.material";
            scale*=landscape?1:mode=="detail.subject"?1.2f:1.7f;
            var art=graphic.rectTransform;
            art.anchorMin=art.anchorMax=new Vector2(.5f,1);art.pivot=new Vector2(.5f,1);
            art.sizeDelta=rect.size*scale;
            art.anchoredPosition=new Vector2(0,landscape?(art.sizeDelta.y-box.height)*.15f:0);
            graphic.preserveAspect=true;
        }
    }
}
