#nullable enable
using Aura.Core.Api.GUI;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Aura.Core.Presentation
{
    /// <summary>Sliced gold corners and pixel glyphs without per-instance textures or materials.</summary>
    [ExecuteAlways,RequireComponent(typeof(CanvasRenderer))]
    public sealed class SceneFrame : MaskableGraphic,IPointerEnterHandler,IPointerExitHandler
    {
        public SceneFrame(){useLegacyMeshGeneration=false;}
        public enum Kind { Panel, Tile, Row, Rule, Button, Bar, Glyph, Clear }
        Kind kind;
        string glyph="";
        float ratio;
        bool hot,active,hoverable;
        SceneInk ink;
        Selectable? button;
        public static Color32 Tint(int rgb)=>new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
        public static int Tone(SceneInk ink)=>ink switch
        {
            SceneInk.Gold=>0xffe6a3, SceneInk.Soft=>0xbcbdda, SceneInk.Mint=>0x8ce4cd,
            SceneInk.Coral=>0xffae8b, SceneInk.Lilac=>0xdec8ff,_=>0xfff7eb
        };
        public void Bind(Kind style,bool selected=false,string motif="",double fraction=0,SceneInk tone=SceneInk.Gold)
        {
            if(kind==style&&active==selected&&glyph==motif&&ratio==(float)fraction&&ink==tone)return;
            kind=style;active=selected;glyph=motif;ratio=(float)fraction;ink=tone;
            SetVerticesDirty();
        }
        public void Track(Selectable target){button=target;hoverable=true;}
        public void OnPointerEnter(PointerEventData e){if(hoverable){hot=true;SetVerticesDirty();}}
        public void OnPointerExit(PointerEventData e){if(hot){hot=false;SetVerticesDirty();}}
        protected override void OnDisable(){hot=false;base.OnDisable();}

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r=rectTransform.rect;
            float w=r.width,h=r.height;
            if(w<=0||h<=0)return;
            void Box(float x,float y,float width,float height,int top,int bottom=-1)
            {
                if(width<=0||height<=0)return;
                int i=vh.currentVertCount;
                var a=Tint(top);var b=bottom<0?a:Tint(bottom);
                float left=r.xMin+x,up=r.yMax-y;
                vh.AddVert(new Vector3(left,up),a,Vector2.zero);
                vh.AddVert(new Vector3(left+width,up),a,Vector2.zero);
                vh.AddVert(new Vector3(left+width,up-height),b,Vector2.zero);
                vh.AddVert(new Vector3(left,up-height),b,Vector2.zero);
                vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i,i+2,i+3);
            }
            void Plate(float inset,int a,int b)
            {
                float x=inset,y=inset,width=w-2*x,height=h-2*y;
                Box(x+4,y,width-8,height,a,b);
                Box(x+2,y+2,2,height-4,a,b);Box(x+width-4,y+2,2,height-4,a,b);
                Box(x,y+5,2,height-10,a,b);Box(x+width-2,y+5,2,height-10,a,b);
            }
            void Star(float x,float y,int n)
            {
                for(int j=-n;j<=n;j++){int m=n-Mathf.Abs(j);Box(x-m,y+j,2*m+1,1,0xffe6a3);}
            }
            bool hover=hot&&button!=null&&button.IsInteractable();
            switch(kind)
            {
                case Kind.Panel:
                    Plate(0,0xffedb5,0x745632);Plate(2,0x161440,0x07062b);
                    for(int j=0;j<4;j++)
                    {
                        float x=j%2==0?8:w-9,y=j<2?8:h-9;
                        Box(j%2==0?3:w-35,j<2?2:h-4,32,2,0xbb8a52);
                        Box(j%2==0?2:w-4,j<2?3:h-24,2,21,0xbb8a52);
                        Star(x,y,5);Box(x-1,y-1,3,3,0x89592d);
                    }
                    Star(w/2,h-4,3);
                    break;
                case Kind.Tile:
                case Kind.Button:
                    Plate(0,active||hover?0xffe8a6:0xd9b577,active?0xf6ce8d:0x80663d);
                    if(kind==Kind.Button&&ink==SceneInk.Coral)Plate(2,hover?0xc26749:0x9b4536,0x50112b);
                    else if(active||hover)Plate(2,hover?0xaf7646:0x896846,kind==Kind.Tile?0x261d3f:0x513121);
                    else if(kind==Kind.Tile)Plate(2,0x0a082f,0x070626);
                    else Plate(2,0x37335c,0x1a173e);
                    if(active&&kind==Kind.Tile){Star(8,9,5);Star(w-9,h-8,4);}
                    else if(active&&w>146){Star(14,h/2,3);Star(w-15,h/2,3);}
                    break;
                case Kind.Row:
                    Plate(0,active||hover?0x604539:0x201d43,active||hover?0x412c39:0x181636);
                    if(active)Box(0,4,3,h-8,0xf8d986);
                    break;
                case Kind.Bar:
                    Box(0,0,w,h,0x403858);Box(0,0,w*ratio,h,Tone(ink),ink==SceneInk.Gold?0xc98551:0x598ba0);
                    break;
                case Kind.Rule:
                    Box(0,0,w,h,0x92713e);Star(14,h/2,3);Star(w-14,h/2,3);
                    break;
                case Kind.Clear:
                    if(hover)Plate(0,0x58405d,0x342345);
                    break;
                case Kind.Glyph:
                    if(!SceneGlyphs.Rows.TryGetValue(glyph,out var rows))return;
                    int cols=1;
                    foreach(string line in rows)cols=Mathf.Max(cols,line.Length);
                    float step=Mathf.Min(w/cols,h/rows.Length),ox=(w-cols*step)/2,oy=(h-rows.Length*step)/2;
                    for(int j=0;j<rows.Length;j++)
                    {
                        string line=rows[j];
                        for(int k=0;k<line.Length;)
                        {
                            int first=k;char c=line[k++];
                            while(k<line.Length&&line[k]==c)k++;
                            if(c!=' ')Box(ox+first*step,oy+j*step,(k-first)*step,step,SceneGlyphs.Ink(c));
                        }
                    }
                    break;
            }
        }
    }
}
