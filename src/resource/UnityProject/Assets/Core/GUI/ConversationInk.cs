#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Mark=Aura.Core.Api.GUI.ConversationSheet.Mark;

namespace Aura.Core.Presentation
{
    // All the shapes use the canvas' white texture and inherit clipping from the message viewport.
    [ExecuteAlways,RequireComponent(typeof(CanvasRenderer))]
    public sealed class ConversationInk : MaskableGraphic, IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IPointerUpHandler, ISelectHandler, IDeselectHandler
    {
        internal enum Face { Window, Badge, Rule, Bubble, Tile, Field, Submit, Tool, Link, Jump, Meter,
            Symbol, Locate, Arrow, Minimize, Grip, Dot }
        Face face;
        Mark symbol;
        int tint;
        bool hot,held,focus;
        public ConversationInk(){useLegacyMeshGeneration=false;}
        internal static ConversationInk Paint(RectTransform rect,Face type,bool hit=false,Mark icon=Mark.None,int tone=0)
        {
            var ink=rect.gameObject.AddComponent<ConversationInk>();
            ink.face=type;ink.raycastTarget=hit;ink.symbol=icon;ink.tint=tone;ink.SetVerticesDirty();
            return ink;
        }
        public void OnPointerEnter(PointerEventData e){hot=true;SetVerticesDirty();}
        public void OnPointerExit(PointerEventData e){hot=false;SetVerticesDirty();}
        public void OnPointerDown(PointerEventData e){held=true;SetVerticesDirty();}
        public void OnPointerUp(PointerEventData e){held=false;SetVerticesDirty();}
        public void OnSelect(BaseEventData e){focus=true;SetVerticesDirty();}
        public void OnDeselect(BaseEventData e){focus=held=false;SetVerticesDirty();}
        protected override void OnDisable(){hot=held=focus=false;base.OnDisable();}

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r=rectTransform.rect;
            float w=r.width,h=r.height;
            if(w<=0||h<=0)return;
            bool active=hot||focus;
            void Point(float x,float y,Color32 c)=>vh.AddVert(new Vector3(r.xMin+x,r.yMax-y),c,Vector2.zero);
            void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,int rgb)
            {
                int i=vh.currentVertCount;
                var t=SceneFrame.Tint(rgb);
                Point(a.x,a.y,t);Point(b.x,b.y,t);Point(c.x,c.y,t);Point(d.x,d.y,t);
                vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i,i+2,i+3);
            }
            void Stroke(float x,float y,float u,float v,float weight,int rgb)
            {
                var a=new Vector2(x,y);var b=new Vector2(u,v);
                var n=new Vector2(y-v,u-x).normalized*(weight*.5f);
                Quad(a+n,b+n,b-n,a-n,rgb);
            }
            void Spark(float x,float y,float size,int rgb)
            {
                var a=new Vector2(x,y-size);var b=new Vector2(x+size*.78f,y);
                var c=new Vector2(x,y+size);var d=new Vector2(x-size*.78f,y);
                float dx=size*.23f,dy=size*.3f;
                Quad(a,new Vector2(x+dx,y+dy),c,new Vector2(x-dx,y-dy),rgb);
                Quad(d,new Vector2(x+dx,y-dy),b,new Vector2(x-dx,y+dy),rgb);
            }
            // A gradient fan with a narrow transparent fringe for the small corner radii.
            void Plate(float inset,float radius,int top,int bottom)
            {
                float a=w*.5f-inset,b=h*.5f-inset;
                if(a<=0||b<=0)return;
                float q=Mathf.Min(radius,Mathf.Min(a,b));
                int center=vh.currentVertCount;
                var hi=SceneFrame.Tint(top);var lo=SceneFrame.Tint(bottom);
                Point(w*.5f,h*.5f,Color32.Lerp(hi,lo,.5f));
                const int segments=6,count=4*(segments+1);
                for(int i=0;i<count;i++)
                {
                    int corner=i/(segments+1);
                    float angle=(corner+i%(segments+1)/(float)segments)*Mathf.PI*.5f;
                    float dx=Mathf.Cos(angle),dy=Mathf.Sin(angle);
                    float x=w*.5f+(corner==0||corner==3?a-q:q-a)+dx*q;
                    float y=h*.5f+(corner<2?b-q:q-b)+dy*q;
                    var color=Color32.Lerp(hi,lo,y/h);
                    Point(x,y,color);color.a=0;Point(x+dx*.85f,y+dy*.85f,color);
                }
                for(int j=0;j<count;j++)
                {
                    int i=center+1+j*2,next=center+1+(j+1)%count*2;
                    vh.AddTriangle(center,i,next);
                    vh.AddTriangle(i,i+1,next);vh.AddTriangle(next,i+1,next+1);
                }
            }
            int gold=0xffdb93;
            switch(face)
            {
                case Face.Window:
                    Plate(0,17,0x180f24,0x100e20);
                    Plate(1.5f,16,0xe8bc78,0x725570);
                    Plate(2.8f,15,0x252348,0x15152e);
                    Plate(5,13,0x221f42,0x17162f);
                    Stroke(20,2,62,2,2,gold);Stroke(w-62,2,w-20,2,2,gold);
                    Spark(w-15,7,4,gold);Spark(15,7,4,gold);
                    break;
                case Face.Badge:
                    Plate(.5f,12,0xd6ad77,0x775889);Plate(2,11,0x4b406b,0x292044);break;
                case Face.Rule:
                    Stroke(0,h/2,w,h/2,1,tint==0?0x514567:tint);
                    if(tint==0)Spark(w*.5f,h*.5f,4,0xd4ac78);
                    break;
                case Face.Bubble:
                    Plate(.5f,14,0x635592,0x473d74);Plate(1.5f,13,0x4a4078,0x40376b);break;
                case Face.Tile:Plate(.5f,10,held?0x594678:active?0x48416e:0x312e53,active?0x383155:0x292645);break;
                case Face.Field:
                    Plate(.5f,13,focus?gold:hot?0x9685c4:0x5f567e,focus?0xb48a61:0x413965);
                    Plate(1.8f,12,0x100f24,0x14122a);break;
                case Face.Submit:
                    Plate(.4f,9,active?0xffedbf:0xf9dc9e,held?0xcb934f:active?0xfad488:0xefbe74);break;
                case Face.Jump:Plate(.4f,13,active?0x61578d:0x4b4575,0x383056);break;
                case Face.Tool:
                    Plate(1.6f,9,active?gold:0x837294,active?0xc39563:0x54496e);
                    Plate(2.8f,8,held?0x342950:active?0x574775:0x393256,held?0x241e3c:active?0x40335f:0x292342);
                    break;
                case Face.Link:
                    if(active||held)Plate(.5f,8,held?0x594678:0x403961,0x332d55);
                    break;
                case Face.Meter:
                    Plate(.4f,8,0x393458,0x342e53);Plate(1.4f,7,0x2b284a,0x282545);break;
                case Face.Dot:Plate(.5f,5,tint,tint);break;
                case Face.Minimize:
                    Stroke(2,h*.5f,w-2,h*.5f,2,tint);break;
                case Face.Grip:
                    for(int i=0;i<3;i++)Stroke(3+i*4,14,14,3+i*4,1.6f,tint);
                    break;
                case Face.Locate:
                    Stroke(2,6,2,2,1.6f,tint);Stroke(2,2,6,2,1.6f,tint);
                    Stroke(2,10,2,14,1.6f,tint);Stroke(2,14,6,14,1.6f,tint);
                    Stroke(14,10,14,14,1.6f,tint);Stroke(14,14,10,14,1.6f,tint);
                    Stroke(14,6,14,2,1.6f,tint);Stroke(14,2,10,2,1.6f,tint);
                    Spark(8,8,3.8f,tint);break;
                case Face.Arrow:
                    Stroke(5,4,10,9,1.8f,tint);Stroke(10,8,5,13,1.8f,tint);break;
                case Face.Symbol:
                    void Line(float x,float y,float u,float v)=>Stroke(x,y,u,v,1.8f,tint);
                    switch(symbol)
                    {
                        case Mark.Star:Spark(8,10,8,tint);Spark(15,4,3,tint);break;
                        case Mark.Energy:
                            Quad(new Vector2(10,1),new Vector2(15,9),new Vector2(9,17),new Vector2(3,9),tint);
                            Line(10,4,6,9);Stroke(10,4,6,9,1.4f,0xefeaff);break;
                        case Mark.Shield:
                            Quad(new Vector2(2,4),new Vector2(9,1),new Vector2(16,4),new Vector2(9,17),tint);
                            Quad(new Vector2(2,4),new Vector2(16,4),new Vector2(14,13),new Vector2(4,13),tint);
                            Stroke(9,4,9,13,1.5f,0x337697);break;
                        case Mark.Heart:
                            Quad(new Vector2(2,5),new Vector2(16,5),new Vector2(16,9),new Vector2(9,16),tint);
                            Quad(new Vector2(2,5),new Vector2(5,2),new Vector2(16,8),new Vector2(2,9),tint);
                            Quad(new Vector2(2,8),new Vector2(13,2),new Vector2(16,5),new Vector2(16,9),tint);break;
                        case Mark.Paths:
                            Line(3,16,3,7);Line(3,7,6,4);Line(6,4,15,4);Line(12,1,15,4);Line(15,4,12,7);
                            Line(3,9,7,13);Line(7,13,15,13);Line(12,10,15,13);Line(15,13,12,16);break;
                        case Mark.Steps:
                            Line(1,15,17,15);Line(3,12,3,8);Line(9,12,9,2);Line(15,12,15,5);break;
                        case Mark.Quote:
                            for(int x=2;x<12;x+=8)
                            {
                                Line(x,10,x+3,4);Line(x+2,4,x+5,4);Stroke(x,12,x+5,12,5,tint);
                            }
                            break;
                        case Mark.More:for(int i=0;i<3;i++)Stroke(1+i*6,9,4+i*6,9,3,tint);break;
                    }
                    break;
            }
        }
    }
}
