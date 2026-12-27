#nullable enable
using System;
using Aura.Core.Api.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Aura.Core.Presentation.SceneSurface;
using static Aura.Core.Presentation.DetailSurface;

namespace Aura.Core.Presentation
{
    // Both the live selector and the editor arrange the same slots. The caller owns
    // physical cards, selection order, native face binding and the visible row pool.
    public sealed class CardPickerSurface : MonoBehaviour
    {
        static readonly Color Gold=SceneFrame.Tint(0xffe29c),Cream=SceneFrame.Tint(0xfff2de),
            Soft=SceneFrame.Tint(0xc1bed9),Line=SceneFrame.Tint(0x48405e);
        public RectTransform Panel=> (RectTransform)transform;
        public ScrollRect Cards {get;private set;}=null!;
        public ScrollRect Reading {get;private set;}=null!;
        public RectTransform Preview {get;private set;}=null!;
        public TMP_Text Summary {get;private set;}=null!;
        public TMP_Text Body {get;private set;}=null!;
        public TMP_Text Missing {get;private set;}=null!;
        public int Columns {get;private set;}
        public float RowHeight {get;private set;}
        public float Offset=>Cards.content.anchoredPosition.y;
        public float Limit=>Mathf.Max(0,Cards.content.rect.height-Cards.viewport.rect.height);
        public Action? Resized;
        TMP_FontAsset? font;
        CommonTheme? theme;
        TMP_Text title=null!,sources=null!,nameplate=null!,origin=null!;
        RectTransform divider=null!,guide=null!,stage=null!,rule=null!,side=null!;
        int total;
        float width,caption,top;
        bool resizing;

        static Image Fill(Transform parent,string key,Color tint,bool hit=false)
        {
            var image=Child(parent,key).gameObject.AddComponent<Image>();
            Anchor(image.rectTransform,0,0,1,1,0,0,0,0);
            image.color=tint;image.raycastTarget=hit;
            return image;
        }
        Image Decor(Transform parent,string id,Color fallback)
        {
            var image=Fill(parent,id,fallback);
            if(theme!=null)Paint(image,theme,id);
            return image;
        }
        TMP_Text Label(Transform parent,string key,string text,int size,Color color,TextAlignmentOptions align=TextAlignmentOptions.Midline)
        {
            var t=Child(parent,key).gameObject.AddComponent<TextMeshProUGUI>();
            if(font)t.font=font;
            t.raycastTarget=false;t.richText=false;t.color=color;
            t.fontSize=t.fontSizeMax=size;t.fontSizeMin=Mathf.Max(16,size-6);t.enableAutoSizing=true;
            t.alignment=align;t.overflowMode=TextOverflowModes.Ellipsis;
            t.text=text;
            return t;
        }
        static ScrollRect Scroll(RectTransform parent,string key)
        {
            var root=Child(parent,key);
            var view=Child(root,"Viewport");
            Anchor(view,0,0,1,1,0,0,-16,0);
            view.gameObject.AddComponent<Image>().color=Color.clear;
            view.gameObject.AddComponent<RectMask2D>();
            var content=Child(view,"Content");
            Place(content,0,0,1,1);
            var scroll=root.gameObject.AddComponent<ScrollRect>();
            scroll.viewport=view;scroll.content=content;scroll.horizontal=false;
            scroll.movementType=ScrollRect.MovementType.Clamped;scroll.scrollSensitivity=72;
            var rail=Fill(root,"Rail",SceneFrame.Tint(0x272441),true);
            Anchor(rail.rectTransform,1,0,1,1,-10,0,0,0);
            var bar=rail.gameObject.AddComponent<Scrollbar>();
            var handle=Fill(rail.transform,"Handle",SceneFrame.Tint(0xd6b877),true);
            bar.direction=Scrollbar.Direction.BottomToTop;
            bar.targetGraphic=handle;bar.handleRect=handle.rectTransform;
            bar.navigation=new Navigation{mode=Navigation.Mode.None};
            scroll.verticalScrollbar=bar;
            scroll.verticalScrollbarVisibility=ScrollRect.ScrollbarVisibility.AutoHide;
            return scroll;
        }
        public static CardPickerSurface Create(RectTransform parent,CommonTheme? theme,TMP_FontAsset? font,string title,string sources)
        {
            var root=Child(parent,"CardPicker");
            Anchor(root,.025f,.035f,.975f,.965f,0,0,0,0);
            var view=root.gameObject.AddComponent<CardPickerSurface>();
            view.theme=theme;view.font=font;
            view.Build(title,sources);
            return view;
        }
        void Build(string heading,string piles)
        {
            var root=Panel;
            Decor(root,"WindowField",SceneFrame.Tint(0x0f0d28)).raycastTarget=true;
            if(theme!=null)Decor(root,"WindowFrame",Color.clear).pixelsPerUnitMultiplier=1.28f;
            var crest=Decor(root,"TitleCrest",Color.clear);
            Place(crest.rectTransform,42,26,56,56);crest.preserveAspect=true;
            title=Label(root,"Title",heading,38,Gold,TextAlignmentOptions.MidlineLeft);
            title.fontStyle=FontStyles.Bold;
            guide=Decor(root,"TitleFillet",Line).rectTransform;
            sources=Label(root,"Sources",piles,24,Cream,TextAlignmentOptions.MidlineRight);
            Anchor(Fill(root,"TopRule",Line).rectTransform,0,1,1,1,46,-100,-46,-98);
            Anchor(Fill(root,"FooterRule",Line).rectTransform,0,0,1,0,46,100,-46,101);
            Cards=Scroll(root,"Cards");
            divider=Fill(root,"Divider",Line).rectTransform;
            side=Child(root,"Details");
            stage=Child(side,"Stage");
            stage.gameObject.AddComponent<RectMask2D>();
            Decor(stage,"SubtleSheet",SceneFrame.Tint(0x1d1a3d));
            if(theme!=null)
            {
                var stars=Decor(stage,"StarTrail",Color.clear);
                stars.color=new Color(1,1,1,.52f);
                var dial=Decor(stage,"AstralDial",Color.clear);
                dial.preserveAspect=true;dial.color=new Color(1,1,1,.37f);
                Anchor(dial.rectTransform,0,0,1,1,-30,-30,30,30);
            }
            Preview=Child(stage,"Enlarged");
            Anchor(Preview,0,0,1,1,12,10,-12,-10);
            Missing=Label(stage,"Missing","",25,Soft);
            Anchor(Missing.rectTransform,0,0,1,1,26,30,-26,-30);
            nameplate=Label(side,"Name","",27,Gold,TextAlignmentOptions.MidlineLeft);
            nameplate.fontStyle=FontStyles.Bold;
            origin=Label(side,"Origin","",21,Soft,TextAlignmentOptions.MidlineRight);
            rule=Decor(side,"SectionLine",Line).rectTransform;
            Reading=Scroll(side,"Reading");
            Reading.scrollSensitivity=48;
            Body=Label(Reading.content,"Description","",22,Cream,TextAlignmentOptions.TopLeft);
            Body.enableAutoSizing=false;Body.richText=true;Body.overflowMode=TextOverflowModes.Overflow;
            Body.lineSpacing=6;
            Anchor(Body.rectTransform,0,0,1,1,0,0,0,0);
            var mark=Decor(root,"SectionLozenge",Color.clear);
            Anchor(mark.rectTransform,0,0,0,0,48,44,71,67);
            Summary=Label(root,"Instruction","",23,Soft,TextAlignmentOptions.MidlineLeft);
        }
        public Button ActionButton(string key,string label,bool primary,int offset)
        {
            var r=Child(Panel,key);
            Anchor(r,1,0,1,0,-350-offset,27,-46-offset,83);
            var face=Decor(r,primary?"PrimaryFace":"ButtonFace",SceneFrame.Tint(0x30294c));
            face.raycastTarget=true;
            Decor(r,primary?"PrimaryRim":"ButtonRim",Color.clear);
            var t=Label(r,"Label",label,24,Gold);
            Anchor(t.rectTransform,0,0,1,1,12,2,-12,-2);
            var b=r.gameObject.AddComponent<Button>();
            b.targetGraphic=face;
            return b;
        }
        public void Footer(int actions)
        {
            Anchor(Summary.rectTransform,0,0,1,0,84,20,-52-actions*320,90);
        }
        public void Describe(string name,string source,string text,string unavailable="")
        {
            nameplate.text=name;origin.text=source;Body.text=text;Missing.text=unavailable;
            Reading.StopMovement();
            Measure();
            Reading.content.anchoredPosition=Vector2.zero;
        }
        void Measure()
        {
            var size=Reading.viewport.rect.size;
            SizeReading(Body.font?Body.GetPreferredValues(Body.text,size.x,Mathf.Infinity).y:0);
        }
        public void SizeReading(float height)
        {
            var size=Reading.viewport.rect.size;
            Reading.content.sizeDelta=new Vector2(size.x,Mathf.Max(size.y,Mathf.Ceil(height)+4));
            ShowRail(Reading);
        }
        static void ShowRail(ScrollRect scroll)
        {
            // Edit mode does not run ScrollRect's LateUpdate before exporting.
            scroll.verticalScrollbar.gameObject.SetActive(scroll.content.rect.height>scroll.viewport.rect.height+.01f);
        }
        public void ScrollText(float distance)
        {
            float limit=Reading.content.rect.height-Reading.viewport.rect.height;
            if(limit<=0)return;
            Reading.StopMovement();
            Reading.content.anchoredPosition=new Vector2(0,Mathf.Clamp(Reading.content.anchoredPosition.y+distance,0,limit));
        }
        void OnRectTransformDimensionsChange()
        {
            if(!resizing&&isActiveAndEnabled)Resized?.Invoke();
        }
        public void Arrange(int count,bool mixed,float offset)
        {
            resizing=true;
            try
            {
                total=count;
                float w=Panel.rect.width,h=Panel.rect.height;
                float head=Mathf.Clamp(title.font?title.preferredWidth+18:title.text.Length*39,280,w*.48f);
                float tail=Mathf.Clamp(sources.font?sources.preferredWidth+18:sources.text.Length*24,166,w*.36f);
                Place(title.rectTransform,114,16,head,76);
                Place(sources.rectTransform,w-tail-50,18,tail,72);
                Place(guide,head+126,40,Mathf.Max(0,w-head-tail-194),28);
                float sideW=Mathf.Clamp(w*.285f,398,568);
                float inner=h-244,split=w-sideW-70;
                Place(divider,split,122,1,inner);
                Place(side,split+24,122,sideW,inner);
                float art=Mathf.Min(512,Mathf.Round(inner*.605f));
                Place(stage,0,0,sideW,art);
                Place(nameplate.rectTransform,0,art+5,sideW*.66f,55);
                Place(origin.rectTransform,sideW*.66f,art+5,sideW*.34f,55);
                Place(rule,0,art+61,sideW,12);
                Place((RectTransform)Reading.transform,0,art+82,sideW,inner-art-82);
                Measure();
                Place((RectTransform)Cards.transform,36,114,split-52,inner+16);
                var viewport=Cards.viewport.rect.size;
                int capacity=Mathf.Clamp(Mathf.FloorToInt(viewport.x/187),3,10);
                int visible=Mathf.Clamp(Mathf.FloorToInt(viewport.y/249),2,3);
                int rows=Mathf.Min(visible,Mathf.CeilToInt((float)total/capacity));
                Columns=Mathf.Min(capacity,Mathf.CeilToInt((float)total/rows));
                width=Mathf.Min(viewport.x/Columns,rows==1?306:244);
                caption=mixed?30:0;
                RowHeight=Mathf.Min(viewport.y/rows,width*1.62f+caption+12);
                // A full viewport must remain scrollable in complete row increments.
                if(total>Columns*rows)RowHeight=viewport.y/rows;
                top=Mathf.Max(0,(viewport.y-rows*RowHeight)*.5f);
                Cards.content.sizeDelta=new Vector2(viewport.x,Mathf.Max(viewport.y,Mathf.CeilToInt((float)total/Columns)*RowHeight));
                Cards.StopMovement();
                Cards.content.anchoredPosition=new Vector2(0,Mathf.Clamp(offset,0,Limit));
                ShowRail(Cards);
            }
            finally{resizing=false;}
        }
        public CollectionRange Visible()=>CollectionRange.Rows(total,Columns,RowHeight,Offset,Cards.viewport.rect.height);
        // Pool overscan is for rendering only. Return a fully visible row in
        // the same column for keyboard navigation and for the footer's Up link.
        public int VisibleFocus(int index)
        {
            if(RowHeight<=0||Columns==0||total==0)return 0;
            int first=Mathf.Max(0,Mathf.CeilToInt((Offset-top-1)/RowHeight));
            int last=Mathf.Max(first,Mathf.FloorToInt((Offset+Cards.viewport.rect.height-top+1)/RowHeight)-1);
            return Mathf.Min(total-1,Mathf.Clamp(index/Columns,first,last)*Columns+index%Columns);
        }
        public void Reveal(int i)
        {
            float y=i/Columns*RowHeight+top;
            Cards.StopMovement();
            float next=Mathf.Clamp(Offset,y+RowHeight-Cards.viewport.rect.height,y);
            Cards.content.anchoredPosition=new Vector2(0,Mathf.Clamp(next,0,Limit));
        }
        public sealed class Slot
        {
            public RectTransform Root=null!,Face=null!;
            public TMP_Text Pile=null!,Fallback=null!,Order=null!;
            public Image Highlight=null!,Corners=null!;
            public void Mark(bool preview,int order,string zone)
            {
                Highlight.enabled=preview||order>=0;
                Highlight.color=order>=0?SceneFrame.Tint(0x584035):SceneFrame.Tint(0x333055);
                Corners.enabled=preview;
                Order.transform.parent.gameObject.SetActive(order>=0);
                if(order>=0)Order.text=(order+1).ToString();
                Pile.text=zone;
            }
        }
        public Slot CreateSlot()
        {
            var s=new Slot{Root=Child(Cards.content,"Card")};
            s.Root.gameObject.AddComponent<Image>().color=Color.clear;
            s.Highlight=Decor(s.Root,"CandidateSelected",Color.clear);
            s.Face=Child(s.Root,"Face");
            s.Fallback=Label(s.Root,"Fallback","",21,Cream);
            Anchor(s.Fallback.rectTransform,0,0,1,1,10,35,-10,-10);
            s.Corners=Decor(s.Root,"FocusCorners",Color.clear);
            s.Pile=Label(s.Root,"Source","",20,Soft);
            Anchor(s.Pile.rectTransform,0,0,1,0,4,0,-4,32);
            var gem=Decor(s.Root,"DeckCount",SceneFrame.Tint(0x224054));
            Anchor(gem.rectTransform,1,1,1,1,-56,-62,-4,-28);
            s.Order=Label(gem.transform,"Order","",22,Cream);
            Anchor(s.Order.rectTransform,0,0,1,1,1,0,-1,0);
            return s;
        }
        public void Position(Slot s,int index)
        {
            float x=(Cards.viewport.rect.width-width*Columns)*.5f+index%Columns*width;
            float y=top+index/Columns*RowHeight;
            float w=Mathf.Min(width-12,(RowHeight-caption-18)*.625f+14);
            Place(s.Root,x+(width-w)/2,y+6,w,RowHeight-12);
            Anchor(s.Face,0,0,1,1,6,caption+6,-6,-6);
            Anchor(s.Corners.rectTransform,0,0,1,1,-3,-3,3,3);
        }
    }
}
