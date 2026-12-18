#nullable disable
using System;
using Aura.Core.Api.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // The view borrows the palette and the active sprite leases. Geometry is in master
    // units, including when the same binding is used for the enlarged card.
    public sealed class CardDisplay : MonoBehaviour
    {
        CommonTheme theme;
#if UNITY_EDITOR
        public CommonTheme PreviewTheme=>theme;
#endif
        TMP_Text prototype,title,fee,description,keywords,count;
        Image frame,paper,grade,quantity,art,costWell;
        bool small;
        string[] emphasis=Array.Empty<string>();
        // Apply semantic emphasis to the already shaped glyphs. Never interpret text supplied
        // by a card pack as TMP tags or change its search string.
        void Highlight(TMP_TextInfo info)
        {
            var source=description.text;
            foreach(var word in emphasis)
            {
                int start=0;
                while((start=source.IndexOf(word,start,StringComparison.Ordinal))>=0)
                {
                    int end=start+word.Length;
                    for(int i=0;i<info.characterCount;i++)
                    {
                        var glyph=info.characterInfo[i];
                        if(glyph.index>=end)break;
                        if(!glyph.isVisible||glyph.index<start)continue;
                        var colors=info.meshInfo[glyph.materialReferenceIndex].colors32;
                        for(int corner=0;corner<4;corner++)colors[glyph.vertexIndex+corner]=amber;
                    }
                    start=end;
                }
            }
        }
        float scale;
        static readonly Color32 ivory=new(249,245,235,255),lemon=new(255,242,137,255),
            amber=new(255,205,71,255),mint=new(169,255,230,255);

        RectTransform Slot(string id,float x,float y,float w,float h)
        {
            var node=new GameObject(id,typeof(RectTransform));
            node.layer=gameObject.layer;
            var rect=(RectTransform)node.transform;
            rect.SetParent(transform,false);
            rect.anchorMin=rect.anchorMax=new Vector2(0,1);
            rect.anchoredPosition=new Vector2(x+w/2,-y-h/2)*scale;
            rect.sizeDelta=new Vector2(w,h)*scale;
            return rect;
        }
        Image Layer(string id,int x,int y,int w,int h,bool crop=false)
        {
            var slot=Slot(id,x,y,w,h);
            var image=crop?(Image)slot.gameObject.AddComponent<CardFrameImage>():slot.gameObject.AddComponent<Image>();
            image.raycastTarget=false;
            return image;
        }
        TMP_Text Text(string id,int x,int y,int w,int h,int size,int min,Color32 tint,bool wrap=false)
        {
            var t=Slot(id,x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();
            if(prototype.font)t.font=prototype.font;
            t.raycastTarget=false;t.richText=false;t.margin=Vector4.zero;
            t.color=tint;t.alignment=TextAlignmentOptions.Midline;
            t.fontSize=t.fontSizeMax=size*scale;t.fontSizeMin=min*scale;t.enableAutoSizing=true;
            t.textWrappingMode=wrap?TextWrappingModes.Normal:TextWrappingModes.NoWrap;
            t.overflowMode=TextOverflowModes.Ellipsis;
            return t;
        }
        internal void Create(InventoryCell cell,TMP_Text label,CommonTheme palette)
        {
            theme=palette;prototype=label;
            small=cell.Style=="Mini";
            scale=small?1:Mathf.Min(cell.W/196f,cell.H/296f);
            if(small)
            {
                frame=Layer("Frame",0,0,106,130);
                art=Layer("InventoryArt",7,7,92,92);
                costWell=Layer("CostWell",0,0,28,30);
                costWell.sprite=theme?.Sprite("DeckCost");
                title=Text("Title",5,99,96,25,16,13,ivory);
                fee=Text("Cost",1,0,26,29,19,13,lemon);
            }
            else
            {
                paper=Layer("Paper",0,0,196,296,true);
                art=Layer("InventoryArt",17,40,162,164);
                frame=Layer("Frame",0,0,196,296,true);
                title=Text("Title",41,5,114,29,20,14,ivory);
                fee=Text("Cost",9,4,28,31,24,16,lemon);
                grade=Layer("Rank",13,43,36,18);
                description=Text("Description",15,214,166,53,16,14,ivory,true);
                description.OnPreRenderText+=Highlight;
                keywords=Text("Tag",13,265,170,22,16,13,amber);
            }
            art.preserveAspect=true;art.color=Color.clear;
            title.fontStyle=fee.fontStyle=FontStyles.Bold;
            quantity=Layer("Quantity",0,0,38,27);
            quantity.sprite=theme?.Sprite("DeckCount");quantity.type=Image.Type.Sliced;
            count=Text("Count",0,0,38,27,small?16:18,13,mint);
            Refresh(null,cell);
        }
        static string Metal(InventoryCell cell)=>cell.Curse?"Silver":cell.Rank>=3?"Prism":cell.Rank==2?"Gold":"Copper";
        public void SetFrame(Sprite border,Sprite background)
        {
            var cell=GetComponent<InventoryPosition>().Data;
            if(cell==null)return;
            var stock=theme?.Sprite((small?"DeckSmall":"Deck")+Metal(cell));
            frame.sprite=!small&&border?border:stock;
            frame.enabled=frame.sprite;
            if(!small)
            {
                paper.sprite=background?background:theme?.Sprite("DeckPaper");
                paper.color=paper.sprite?Color.white:new Color32(8,6,39,255);
            }
        }
        internal void Refresh(InventoryCell old,InventoryCell next)
        {
            if(old==null||!old.SameTarget(next)||old.Curse!=next.Curse||old.Rank!=next.Rank)
            {
                SetFrame(null,null);
                if(grade)
                {
                    grade.sprite=theme?.Sprite("DeckRank"+Mathf.Clamp(next.Rank,1,3));
                    grade.enabled=next.Rank>0&&grade.sprite;
                }
            }
            if(old==null||old.Text!=next.Text)title.text=next.Text;
            if(old==null||old.Cost!=next.Cost)fee.text=next.Cost;
            if(!small)
            {
                if(old==null||old.Emphasis!=next.Emphasis)
                {
                    emphasis=next.Emphasis.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
                    description.SetVerticesDirty();
                }
                if(old==null||old.Note!=next.Note)description.text=next.Note;
                if(old==null||old.Tag!=next.Tag)
                {
                    keywords.text=next.Tag;
                    bool plain=string.IsNullOrEmpty(next.Tag);
                    description.rectTransform.sizeDelta=new Vector2(166,plain?70:53)*scale;
                    description.rectTransform.anchoredPosition=new Vector2(98,plain?-249:-240.5f)*scale;
                }
            }
            if(old==null||old.Badge!=next.Badge)
            {
                count.text=next.Badge;
                quantity.enabled=!string.IsNullOrEmpty(next.Badge);
                int width=(small?34:38)+Math.Max(0,next.Badge.Length-2)*10;
                var size=new Vector2(width,small?24:27)*scale;
                var pos=new Vector2((small?103:182)-width*.5f,small?-15:-56)*scale;
                quantity.rectTransform.sizeDelta=count.rectTransform.sizeDelta=size;
                quantity.rectTransform.anchoredPosition=count.rectTransform.anchoredPosition=pos;
            }
        }
        internal void Clear()
        {
            title.text=fee.text=count.text="";
            emphasis=Array.Empty<string>();
            if(description)description.text=keywords.text="";
            if(grade)grade.enabled=false;
            quantity.enabled=false;
            frame.sprite=null;if(paper)paper.sprite=null;
        }
    }

    // Art coordinates refer to the full 384 canvas. Tight native sprites and full-rect
    // themes cover different portions of it. Map each frame directly into the same slot.
    public sealed class CardFrameImage : Image
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            var source=overrideSprite;
            if(!source||source.rect.width!=384||source.rect.height!=384||type!=Type.Simple)
            {
                base.OnPopulateMesh(vh);
                return;
            }
            // GetOuterUV already excludes the imported padding. Using Image's padded
            // quad as the destination would also shrink the border a second time.
            var uv=UnityEngine.Sprites.DataUtility.GetOuterUV(source);
            var pad=UnityEngine.Sprites.DataUtility.GetPadding(source);
            var slot=GetPixelAdjustedRect();
            const float left=81,bottom=30,right=296,top=364;
            float scale=Mathf.Min(slot.width/(right-left),slot.height/(top-bottom));
            var center=slot.center;
            void Corner(float x,float y)
            {
                float u=Mathf.InverseLerp(pad.x,384-pad.z,x);
                float v=Mathf.InverseLerp(pad.y,384-pad.w,y);
                var position=new Vector3(center.x+(x-(left+right)*.5f)*scale,center.y+(y-(bottom+top)*.5f)*scale);
                vh.AddVert(position,color,new Vector2(Mathf.Lerp(uv.x,uv.z,u),Mathf.Lerp(uv.y,uv.w,v)));
            }
            float x0=Mathf.Max(left,pad.x),x1=Mathf.Min(right,384-pad.z);
            float y0=Mathf.Max(bottom,pad.y),y1=Mathf.Min(top,384-pad.w);
            vh.Clear();
            if(x1<=x0||y1<=y0)return;
            Corner(x0,y0);Corner(x0,y1);Corner(x1,y1);Corner(x1,y0);
            vh.AddTriangle(0,1,2);
            vh.AddTriangle(2,3,0);
        }
    }
}
