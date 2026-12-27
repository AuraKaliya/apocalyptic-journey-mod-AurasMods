#nullable disable
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // Keep the native action and its input feedback. The cover only draws non-interactive layers.
    public sealed class SelectionCard:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,ISelectHandler,IDeselectHandler
    {
        TMP_Text heading,summary,credit;
        SceneFrame glyph,check;
        SelectionCover background;
        bool hover,focus,selected,available;
        string motif;
        static RectTransform Rect(string name,Transform parent)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(LayoutElement));
            go.layer=parent.gameObject.layer;go.transform.SetParent(parent,false);
            go.GetComponent<LayoutElement>().ignoreLayout=true;
            return (RectTransform)go.transform;
        }
        static void Set(RectTransform r,float l,float y,float width,float h,bool right=false)
        {
            r.anchorMin=new Vector2(right?1:0,1);r.anchorMax=new Vector2(right||width<0?1:0,1);
            r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(l,-y);
            r.sizeDelta=new Vector2(width<0?width-l:width,h);
        }
        internal static void Attach(GameObject go,bool picked,string icon)
        {
            if(go.TryGetComponent<SelectionCard>(out _))return;
            var original=go.GetComponentInChildren<TMP_Text>(true);if(!original)return;
            var card=go.AddComponent<SelectionCard>();card.motif=icon;
            // The common button may re-enable its caption when it gains focus.
            original.gameObject.SetActive(false);
            var parent=Rect("Cover",go.transform);parent.anchorMin=Vector2.zero;parent.anchorMax=Vector2.one;
            parent.offsetMin=parent.offsetMax=Vector2.zero;
            card.background=parent.gameObject.AddComponent<SelectionCover>();card.background.raycastTarget=false;
            TMP_Text Label(string name,int size,int lines,int x,int y,int right,int height)
            {
                var r=Rect(name,parent);Set(r,x,y,-right,height);
                var t=r.gameObject.AddComponent<TextMeshProUGUI>();t.font=original.font;t.fontSize=size;t.richText=false;t.raycastTarget=false;
                t.alignment=TextAlignmentOptions.MidlineLeft;t.textWrappingMode=lines==1?TextWrappingModes.NoWrap:TextWrappingModes.Normal;
                t.maxVisibleLines=lines;t.overflowMode=TextOverflowModes.Ellipsis;
                return t;
            }
            if(icon=="Catalog")
            {
                card.background.Compact=true;
                card.heading=Label("Title",23,1,17,6,135,36);
                card.credit=Label("Category",17,1,0,7,16,33);
                card.credit.rectTransform.anchorMin=new Vector2(1,1);
                card.credit.rectTransform.anchoredPosition=new Vector2(-130,-7);
                card.credit.rectTransform.sizeDelta=new Vector2(114,33);
                card.credit.alignment=TextAlignmentOptions.MidlineRight;
                card.summary=Label("Description",19,1,17,40,15,32);
                card.Refresh(original.text,picked,!go.TryGetComponent<Selectable>(out var button)||button.interactable);
                return;
            }
            var glyph=Rect("Icon",parent);Set(glyph,17,14,29,29);
            card.glyph=glyph.gameObject.AddComponent<SceneFrame>();card.glyph.raycastTarget=false;
            var check=Rect("Selected",parent);Set(check,-38,16,22,22,true);
            card.check=check.gameObject.AddComponent<SceneFrame>();card.check.raycastTarget=false;
            card.check.Bind(SceneFrame.Kind.Glyph,false,"Check");
            card.heading=Label("Title",23,1,57,8,53,38);
            card.summary=Label("Scope",18,2,18,42,14,46);
            card.credit=Label("Source",16,1,18,87,14,26);
            card.Refresh(original.text,picked,!go.TryGetComponent<Selectable>(out var control)||control.interactable);
        }
        internal void Refresh(string text,bool picked,bool enabledState)
        {
            string[] parts=text.Split('\n');
            heading.text=parts[0];summary.text=parts.Length>1?parts[1]:"";credit.text=parts.Length>2?parts[2]:"";
            if(background.Compact)
            {
                bool single=summary.text.Length==0;
                Set(heading.rectTransform,17,single?20:6,credit.text.Length==0?-17:-135,36);
                Set(credit.rectTransform,-130,single?21:7,114,33,true);
            }
            selected=picked;available=enabledState;Paint();
        }
        void Paint()
        {
            if(!background)return;
            bool hot=available&&(hover||focus);
            background.Picked=selected;background.Hot=hot;background.Available=available;background.SetVerticesDirty();
            heading.color=SceneFrame.Tint(!available?0xa4a1bb:hot?0xffefc6:selected?0xffdc8c:0xede6ff);
            summary.color=SceneFrame.Tint(available?0xdcd7ed:0xaba3bc);
            credit.color=SceneFrame.Tint(hot?0xffe0a3:0xb9b2d5);
            if(background.Compact)
            {
                credit.color=SceneFrame.Tint(hot?0xffde87:0xe0bf89);
                summary.color=SceneFrame.Tint(available?0xc0bbd7:0xeee5d3);
                return;
            }
            glyph.Bind(SceneFrame.Kind.Glyph,false,motif);
            glyph.canvasRenderer.SetColor(!available?Color.gray:hot?Color.white:new Color(.92f,.92f,.94f));
            check.gameObject.SetActive(selected);
        }
        public void OnPointerEnter(PointerEventData e){hover=true;Paint();}
        public void OnPointerExit(PointerEventData e){hover=false;Paint();}
        public void OnSelect(BaseEventData e){focus=true;Paint();}
        public void OnDeselect(BaseEventData e){focus=false;Paint();}
        void OnDisable(){hover=focus=false;}
    }

    [ExecuteAlways,RequireComponent(typeof(CanvasRenderer))]
    internal sealed class SelectionCover:MaskableGraphic
    {
        internal bool Hot,Picked,Available,Compact;
        public SelectionCover(){useLegacyMeshGeneration=false;}
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();var r=rectTransform.rect;float w=r.width,h=r.height;if(w<80||h<60)return;
            void Vertex(float x,float y,int color)=>vh.AddVert(new Vector3(r.xMin+x,r.yMax-y),SceneFrame.Tint(color),Vector2.zero);
            void Plate(float inset,int top,int low)
            {
                int start=vh.currentVertCount;
                float a=inset,b=w-inset,c=h-inset,d=8-inset;
                Vertex(a+d,a,top);Vertex(b,a,top);Vertex(b,c-d,low);Vertex(b-d,c,low);Vertex(a,c,low);Vertex(a,a+d,top);
                for(int i=1;i<5;i++)vh.AddTriangle(start,start+i,start+i+1);
            }
            void Diamond(float x,float y,float size,int tone)
            {
                int n=vh.currentVertCount;
                Vertex(x,y-size,tone);Vertex(x+size,y,tone);Vertex(x,y+size,tone);Vertex(x-size,y,tone);
                vh.AddTriangle(n,n+1,n+2);vh.AddTriangle(n,n+2,n+3);
            }
            Plate(0,Hot?0xffe9ac:Picked?0xe4bd70:0x554d78,Picked?0xa78047:0x353054);
            Plate(Hot||Picked?2:1,!Available?0x222039:Hot?0x484064:Picked?0x373054:0x282346,Picked?0x242042:0x191731);
            if(Compact)return;
            Diamond(w-27,27,14,Picked?0xf5cb80:0x766e95);
            Diamond(w-27,27,12,Picked?0x265451:0x211c38);
            Diamond(w-74,11,2,0x685478);Diamond(w-57,28,1,0x9e805c);Diamond(9,h-9,2,Picked?0xc9a463:0x5b5079);
        }
    }
}
