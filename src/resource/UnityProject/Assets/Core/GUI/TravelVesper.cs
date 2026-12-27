#nullable enable
using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;

namespace Aura.Core.Presentation
{
    // A small set of ornaments follows the player. Register only the textures used by this page.
    public sealed partial class TravelWorldView
    {
        TravelLettering? lettering;
        Action<string>? changeCaption;
        Action<string> Type(Transform parent,string value,float x,float y,float w,float h,float size,int tint,bool latin=false,bool spaced=false)
        {
            var type=lettering?.Face(latin,value);
            if(type==null)
            {
                var backup=Text(parent,value,x,y,w,h,size,tint);
                backup.characterSpacing=spaced?10:4;
                return s=>backup.text=s;
            }
            var label=Box(parent,"Lettering",x,y,w,h).gameObject.AddComponent<UnityEngine.UI.Text>();
            label.font=type;label.fontSize=Mathf.RoundToInt(size);
            label.alignByGeometry=true;label.alignment=TextAnchor.MiddleCenter;
            label.resizeTextForBestFit=true;label.resizeTextMinSize=(int)(size*.72f);label.resizeTextMaxSize=(int)size;
            label.supportRichText=false;label.color=Tint(tint);label.raycastTarget=false;
            label.fontStyle=FontStyle.Bold;
            label.horizontalOverflow=HorizontalWrapMode.Wrap;
            void Write(string s)
            {
                label.text=spaced&&(latin||s.Length<=5)&&s.Length>1?string.Join(" ",s.ToCharArray()):s;
            }
            Write(value);return Write;
        }
        Texture? commandFace,rule,heading;
        public void Vesper(Func<string,Texture> layer)
        {
            commandFace=layer("Choose");rule=layer("Signature");heading=layer("Heading");
        }
        void Filigree(Transform root,float x,float y,float width)
        {
            if(rule==null)return;
            ImageAt(root,rule,x,y,width,width*80/520);
            Decor(root,Style.Glint,x,y,width*.09f,width*.09f,0xffde9f);
        }
        public void Heading(Transform root,string title,float x,float y,float span,float size)
        {
            if(heading!=null)ImageAt(root,heading,x,y,span,span*112/810);
            Type(root,title,x,y,span*.347f,size*1.53f,size,0xfff4df,spaced:true);
        }
        public void PartyRow(Transform sheet,int index,string name,string status,bool online)
        {
            float y=151-95*index;
            if(controls!=null)
            {
                Jewel(sheet,-576,y,Identity(index),44,online);
                Print(sheet,TravelPrints.Stroke,-351,y-45,527,6,0xb58549,.81f);
            }
            else
            {
                var star=Decor(sheet,Style.Diamond,-579,y,22,22,online?Identity(index):0x938595);
                star.Primary=online;
                Bar(sheet,-351,y-45,454,1,0xb58549,.51f);
            }
            Text(sheet,name,-402,y,272,59,29,online?0x41273b:0x736678,TextAlignmentOptions.MidlineLeft);
            Text(sheet,status,-181,y,146,54,25,online?0x753c18:0x736678);
        }
        public Button Gold(Transform root,string title,float x,float y,float width,Action click,float size=30)
        {
            if(commandFace==null)return Choice(root,title,x,y,width,74,click,true,size);
            var rect=Box(root,"Confirm",x,y,width,Mathf.Clamp(width*.22f,64,88));
            var target=rect.gameObject.AddComponent<Image>();target.color=Color.clear;
            var visual=ImageAt(rect,commandFace,0,0,width*1.38f,Mathf.Clamp(width*.36f,113,142));
            changeCaption=Type(rect,title,0,1,width*.685f,58,size,0x522e1b,spaced:true);
            var button=Control(rect);button.targetGraphic=visual;
            var tint=button.colors;tint.normalColor=new Color(.96f,.93f,.92f);
            tint.selectedColor=tint.highlightedColor=Color.white;tint.pressedColor=new Color(1,.82f,.60f);
            tint.fadeDuration=.1f;button.colors=tint;
            button.onClick.AddListener(()=>click());Buttons.Add(button);
            return button;
        }
    }

    // Created only for the gallery. The source layers contain no localized words.
    public sealed class TravelLettering:MonoBehaviour
    {
        Font? serif,roman;
        public void Prepare()
        {
            try
            {
                serif=Font.CreateDynamicFontFromOSFont(new[]{"Noto Serif SC","SimSun","Yu Mincho"},68);
                roman=Font.CreateDynamicFontFromOSFont(new[]{"Palatino Linotype","Georgia","Times New Roman"},26);
            }
            catch(ArgumentException){Release();}
            catch(UnityException){Release();}
        }
        void OnDestroy()=>Release();
        void Release()
        {
            void Drop(Font? type)
            {
                if(type==null)return;
                if(Application.isPlaying)Destroy(type);else DestroyImmediate(type);
            }
            Drop(serif);if(roman!=serif)Drop(roman);serif=roman=null;
        }
        public Font? Face(bool latin,string content)
        {
            var type=latin?roman:serif;
            if(type==null)return null;
            foreach(char ch in content)if(!char.IsWhiteSpace(ch)&&!type.HasCharacter(ch))return null;
            return type;
        }
    }

    // Curved alpha falloff and a 9 degree silhouette for live destination art.
    // Uses the existing registered location texture, without a second decoded copy.
    public sealed class TravelVista:RawImage
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var bounds=rectTransform.rect;
            const int nx=28,ny=16;
            for(int j=0;j<=ny;j++)for(int i=0;i<=nx;i++)
            {
                float u=i/(float)nx,v=j/(float)ny;
                float side=Mathf.Min(u,1-u);
                float fade=Mathf.SmoothStep(0,1,Mathf.Min(side*6,Mathf.Min(v*6,(1-v)*4.5f)));
                var c=color;c.a*=fade;
                float dx=(v-.5f)*bounds.height*.1584f;
                var at=new Vector2(bounds.x+u*bounds.width+dx,bounds.y+v*bounds.height);
                int k=vh.currentVertCount;
                vh.AddVert(at,c,new Vector2(u+dx/bounds.width,.075f+.85f*v));
                if(i==0||j==0)continue;
                vh.AddTriangle(k-nx-2,k-1,k);vh.AddTriangle(k-nx-2,k,k-nx-1);
            }
        }
    }

    // Both slanted edges participate in hit-testing. A swipe must not also confirm a card.
    public sealed class TravelCardHit:MonoBehaviour,ICanvasRaycastFilter,IPointerEnterHandler,IPointerExitHandler,
        IPointerClickHandler,IBeginDragHandler,IDragHandler,IEndDragHandler
    {
        public Action? Pick;
        public Action<int>? Step;
        public bool Hover {get;private set;}
        Vector2 origin;
        bool dragging;
        public bool IsRaycastLocationValid(Vector2 position,Camera camera)
        {
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform,position,camera,out var p))return false;
            return Mathf.Abs(p.y)<=305&&Mathf.Abs(p.x-.1584f*p.y)<=125;
        }
        public void OnPointerEnter(PointerEventData e)=>Hover=true;
        public void OnPointerExit(PointerEventData e)=>Hover=false;
        public void OnBeginDrag(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left)return;
            dragging=true;e.eligibleForClick=false;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform.parent,e.pressPosition,e.pressEventCamera,out origin);
        }
        public void OnDrag(PointerEventData e){}
        public void OnEndDrag(PointerEventData e)
        {
            if(!dragging)return;
            dragging=false;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform.parent,e.position,e.pressEventCamera,out var p);
            if(Mathf.Abs(p.x-origin.x)>58)Step?.Invoke(p.x<origin.x?1:-1);
        }
        public void OnPointerClick(PointerEventData e)
        {
            if(!dragging&&e.button==PointerEventData.InputButton.Left)Pick?.Invoke();
        }
    }
}
