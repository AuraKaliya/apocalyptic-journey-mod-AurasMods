#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // World-space rings and HUD ornaments share the canvas material, including during map zoom.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TravelDecor : MaskableGraphic, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        public enum Style { Glass, Ribbon, Button, Sun, Ring, Seal, Pin, Lock, Foot, Spark, Edge, Down, Flag, Ripple, Word, Ink, Leaf, Threat, Prompt, Guide, Book, PageMark, Glint, Diamond, Tab, Focus, Petal }
        public Style Form;
        public int Ink=0xffdc94;
        public bool Primary,Disabled;
        internal int SafeDirection;
        bool over,focus;
        public void OnPointerEnter(PointerEventData e){over=true;SetVerticesDirty();}
        public void OnPointerExit(PointerEventData e){over=false;SetVerticesDirty();}
        public void OnSelect(BaseEventData e){focus=e is not PointerEventData;SetVerticesDirty();}
        public void OnDeselect(BaseEventData e){focus=false;SetVerticesDirty();}
        protected override void OnDisable(){over=focus=false;base.OnDisable();}

        protected override void OnPopulateMesh(VertexHelper v)
        {
            v.Clear();
            var rect=rectTransform.rect;
            float w=rect.width*.5f,h=rect.height*.5f;
            bool hot=!Disabled&&(over||focus);
            Color32 Tone(int rgb,byte a=255)
            {
                Color32 c=SceneFrame.Tint(rgb);
                c.a=(byte)(a*color.a);return c;
            }
            var gold=Tone(hot?0xfff4cd:Ink);
            void Poly(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 start,Color32 end)
            {
                int n=v.currentVertCount;
                v.AddVert(a,start,Vector2.zero);v.AddVert(b,start,Vector2.zero);
                v.AddVert(c,end,Vector2.zero);v.AddVert(d,end,Vector2.zero);
                v.AddTriangle(n,n+1,n+2);v.AddTriangle(n,n+2,n+3);
            }
            void Stroke(Vector2 a,Vector2 b,float width,Color32 col)
            {
                var m=Vector2.Perpendicular((b-a).normalized)*(width/2);
                Poly(a+m,a-m,b-m,b+m,col,col);
            }
            void Star(float x,float y,float r,Color32 col)
            {
                var p=new Vector2(x,y);
                Poly(p+Vector2.left*r,p+Vector2.up*r*1.45f,p+Vector2.right*r,p+Vector2.down*r*1.45f,col,col);
            }
            Vector2 U(float turn)
            {
                float ang=turn*Mathf.PI*2;
                return new Vector2(Mathf.Cos(ang),Mathf.Sin(ang));
            }
            void Rim(float rx,float ry,float thickness,Color32 col)
            {
                var a=new Vector2(rx,0f);
                for(int i=1;i<=48;i++)
                {
                    Vector2 b=Vector2.Scale(U(i/48f),new Vector2(rx,ry));
                    Stroke(a,b,thickness,col);a=b;
                }
            }
            void Disc(float radius,Color32 c)
            {
                for(int i=0;i<32;i++)Poly(Vector2.zero,U(i/32f)*radius,U((i+1)/32f)*radius,Vector2.zero,c,c);
            }
            if(Form==Style.Focus)
            {
                for(int i=-1;i<=1;i+=2)for(int j=-1;j<=1;j+=2)
                {
                    var p=new Vector2(i*(w-3),j*(h-3));
                    Stroke(p,p-Vector2.right*(i*16),2.5f,gold);
                    Stroke(p,p-Vector2.up*(j*11),2.5f,gold);
                    Star(p.x,p.y,3.4f,gold);
                }
                return;
            }
            if(Form==Style.Edge)
            {
                Poly(new Vector2(-w,-h),new Vector2(w,-h),new Vector2(w,h),new Vector2(-w,h),Tone(Ink,196),Tone(Ink,0));return;
            }
            if(Form==Style.Spark){Star(0,0,w*.68f,gold);return;}
            if(Form==Style.Diamond)
            {
                float radius=w*.91f;
                for(int i=0;i<4;i++)Stroke(U(i*.25f)*radius,U((i+1)*.25f)*radius,1.5f,gold);
                if(Primary)Star(0,0,radius*.49f,gold);
                return;
            }
            if(Form==Style.Glint)
            {
                for(int i=0;i<8;i++)
                {
                    var axis=U(i/8f);
                    var normal=Vector2.Perpendicular(axis);
                    var tip=Vector2.Scale(axis,new Vector2(w,h))*(i%2==0?1:.42f);
                    Poly(normal*1.6f,-normal*1.6f,tip,tip,gold,Tone(Ink,0));
                }
                Star(0,0,w*.22f,gold);return;
            }
            if(Form==Style.Down)
            {
                Stroke(new Vector2(-w,5),Vector2.down*h,4,gold);Stroke(Vector2.down*h,new Vector2(w,5),4,gold);
                Star(0,8,4,gold);return;
            }
            if(Form==Style.PageMark)
            {
                for(int i=-1;i<=1;i+=2)
                {
                    var a0=new Vector2(0,-h*.65f);var b0=new Vector2(i*w*.83f,-h*.38f);
                    var c0=new Vector2(i*w*.83f,h*.74f);var d0=new Vector2(0,h*.52f);
                    Poly(a0,b0,c0,d0,Tone(0x694229),Tone(0xeac17d));
                    Stroke(a0,b0,2,gold);Stroke(c0,d0,2,gold);Stroke(b0,c0,2,gold);
                    Stroke(a0+Vector2.down*5,b0+new Vector2(i*5,-4),2,gold);
                    Stroke(b0+new Vector2(i*5,-4),c0+new Vector2(i*5,-5),1.5f,gold);
                }
                Star(0,h*.83f,4,gold);return;
            }
            if(Form==Style.Prompt||Form==Style.Guide||Form==Style.Book)
            {
                bool local=Form==Style.Prompt;
                Color32 middle=Tone(0x100f23,(byte)(hot?250:local?221:162)),air=Tone(0x130e22,0);
                for(int i=-1;i<=1;i+=2)
                {
                    var a0=new Vector2(0,h*.79f);var b0=new Vector2(0,-h*.79f);
                    var c0=new Vector2(w*i*.68f,-h*.79f);var d0=new Vector2(w*i*.68f,h*.79f);
                    Poly(a0,b0,c0,d0,middle,middle);
                    Poly(d0,c0,new Vector2(w*i,-h*.79f),new Vector2(w*i,h*.79f),middle,air);
                    if(local||hot)
                        Poly(b0,b0+Vector2.up*2,c0+Vector2.up*2,c0,gold,Tone(Ink,0));
                }
                if(hot)Star(w-10,0,5,gold);
                return;
            }
            if(Form==Style.Glass)
            {
                // A deep-blue wash with cropped gold corners and a fine double lip.
                float dx=Mathf.Min(44,h*.15f),x=w-dx;
                var topInk=Tone(0x111838,249);var bottomInk=Tone(0x070b21,250);
                Poly(new Vector2(-x+dx,h),new Vector2(x+dx,h),new Vector2(x-dx,-h),new Vector2(-x-dx,-h),topInk,bottomInk);
                for(int i=-1;i<=1;i+=2)
                {
                    var edge=new Vector2(i*x,0);var slant=new Vector2(dx,h);
                    Stroke(edge-slant,edge+slant,1.2f,Tone(Ink,137));
                    Stroke(slant-Vector2.right*x,slant+Vector2.right*x,1.6f,Tone(Ink,192));
                    Stroke(-slant-Vector2.right*x,-slant+Vector2.right*x,1.6f,Tone(Ink,192));
                    for(int j=-1;j<=1;j+=2)
                    {
                        var corner=edge+j*slant;
                        var along=new Vector2(-i,0);var inward=-slant.normalized*j;
                        Stroke(corner+along*33,corner+inward*33,3,gold);
                        Stroke(corner+along*40,corner+inward*40,1,gold);
                        var pos=corner+along*12+inward*12;
                        Star(pos.x,pos.y,4,gold);
                    }
                }
                return;
            }
            if(Form==Style.Tab||Form==Style.Leaf||Form==Style.Ribbon)
            {
                bool leaf=Form==Style.Leaf,tab=Form==Style.Tab;
                float dx=h*.16f,span=w-dx;
                var slant=new Vector2(dx,h);
                var point=Vector2.right*span;
                bool litEdge=hot||Primary;
                var upper=Tone(litEdge?0x4e4061:0x1a2346,(byte)(litEdge?249:213));
                var lower=Tone(0x0a0d24,249);
                Poly(slant-point,slant+point,point-slant,-slant-point,upper,lower);
                for(int i=-1;i<=1;i+=2)
                {
                    var c=i*(point+slant);
                    Stroke(c,c-i*slant*2,litEdge?2:1,Tone(Ink,(byte)(litEdge?245:130)));
                    Stroke(c,c-i*Vector2.right*w*.29f,1.4f,gold);
                    if(tab||leaf)Stroke(c-i*slant.normalized*14,c-i*Vector2.right*14,1.6f,gold);
                }
                Stroke(-slant-point,-slant+point,litEdge?2:1,Tone(Ink,(byte)(litEdge?249:111)));
                if(litEdge){Star(-dx,-h,6,gold);Star(-dx,-h,3,Tone(0x442743));}
                return;
            }
            if(Form==Style.Word||Form==Style.Ink)
            {
                bool ink=Form==Style.Ink;
                var light=Tone(ink?0x713e22:Ink,(byte)(hot?255:Primary?233:127));
                var faint=Tone(ink?0x824d25:Ink,0);
                var bg=Tone(ink?0xbd7835:0x0a091b,(byte)(hot?149:Primary?108:67));
                var none=Tone(0x110e20,0);
                if(!ink||hot||Primary)
                {
                    Poly(new Vector2(-w,h),new Vector2(w,h),new Vector2(w,-h),new Vector2(-w,-h),none,bg);
                    Poly(new Vector2(-w,-h),new Vector2(w,-h),new Vector2(w,-h-5),new Vector2(-w,-h-5),bg,none);
                }
                float edge=-h+2;
                float span=w*(hot?.98f:Primary?.88f:.55f);
                if(hot||Primary)
                {
                    Stroke(new Vector2(-span,edge),new Vector2(span,edge),hot?2:1.4f,light);
                    Star(0,edge,hot?5:3.6f,light);
                }
                if(hot){Star(-w+8,0,4,light);Star(w-8,0,4,light);}
                return;
            }
            if(Form==Style.Threat)
            {
                var danger=Tone(Ink,154);var fade=Tone(Ink,58);
                Poly(new Vector2(-w,h),new Vector2(w,h),new Vector2(w,0),new Vector2(-w,0),danger,fade);
                Poly(new Vector2(-w,0),new Vector2(w,0),new Vector2(w,-h),new Vector2(-w,-h),fade,danger);
                for(int i=-1;i<=1;i+=2)
                {
                    var left=new Vector2(-w,i*h);var right=new Vector2(w,i*h);
                    Stroke(left,right,8,Tone(0x530928,189));
                    Stroke(left,right,4,Tone(0xff8563,252));
                }
                for(int i=-14;SafeDirection!=0&&i<=14;i++)
                {
                    var pos=new Vector2(i*81,0);
                    var tip=pos+new Vector2(0,9*SafeDirection);
                    Stroke(pos+new Vector2(-10,0),tip,2.4f,Tone(0xffe2b1,210));
                    Stroke(tip,pos+new Vector2(10,0),2.4f,Tone(0xffe2b1,210));
                }
                return;
            }
            if(Form==Style.Petal)
            {
                var point=new Vector2(w,.51f*h);
                var stem=new Vector2(-w,-.58f*h);
                for(int i=0;i<6;i++)
                {
                    float u=i/6f,t=(i+1)/6f;
                    var left=Vector2.Lerp(stem,point,u);var right=Vector2.Lerp(stem,point,t);
                    var p=Vector2.up*(h*.49f*Mathf.Sin(Mathf.PI*u));
                    var q=Vector2.up*(h*.49f*Mathf.Sin(Mathf.PI*t));
                    Poly(left-p,right-q,right+q,left+p,Tone(Ink,168),gold);
                }
                Stroke(stem,point,1.45f,Tone(0xffffea,218));return;
            }
            if(Form==Style.Ripple)
            {
                Rim(w,h,2,Tone(Ink,158));Rim(w*.63f,h*.63f,1,Tone(0xf9ffff,114));return;
            }
            if(Form==Style.Foot)
            {
                Rim(w,h,2,Tone(Ink,193));Rim(w*.82f,h*.82f,1,Tone(Ink,125));
                for(int i=-1;i<=1;i+=2)Star(i*w,0,4,gold);return;
            }
            if(Form==Style.Ring||Form==Style.Pin||Form==Style.Lock||Form==Style.Seal)
            {
                Disc(w-1,Tone(0x141831,241));
                Rim(w-2,w-2,2,gold);
                if(Form==Style.Ring)return;
                if(Form==Style.Lock)
                {
                    Rim(w*.24f,w*.34f,3,gold);
                    Poly(new Vector2(-w*.39f,1),new Vector2(w*.39f,1),new Vector2(w*.39f,-w*.45f),new Vector2(-w*.39f,-w*.45f),gold,gold);
                    Star(0,-w*.20f,w*.075f,Tone(0x24213d));return;
                }
                if(Form==Style.Pin)
                {
                    Star(0,0,w*.4f,gold);Star(0,0,w*.19f,Tone(0x261f37));return;
                }
            }
            if(Form==Style.Sun||Form==Style.Seal)
            {
                float r=w*(Form==Style.Seal?.72f:.91f);
                Rim(.66f*r,.66f*r,1.7f,gold);Rim(.48f*r,.48f*r,1.1f,Tone(Ink,185));
                for(int i=0;i<16;i++)
                {
                    Vector2 u=U(i/16f);
                    Stroke(u*r*.57f,u*r*(i%4==0?1.06f:i%2==0?.91f:.78f),i%4==0?2.8f:1.4f,gold);
                }
                Star(0,0,r*.32f,gold);Star(0,0,r*.15f,Tone(0x302442));return;
            }
            float cut=Form==Style.Button||Form==Style.Flag?Mathf.Min(18,h*.6f):Form==Style.Ribbon?7:14;
            bool lit=Form==Style.Button&&Primary&&!Disabled;
            int top=lit?(hot?0xffefb7:0xffe6ab):hot?0x444469:Disabled?0x37374c:0x232542;
            int bottom=lit?0xd5954c:hot?0x242340:0x0d1028;
            var a=Tone(top,(byte)(lit?255:235));var btm=Tone(bottom,244);
            var line=Tone(Disabled?0x9a96a7:hot?0xfff4d4:Ink,(byte)(Form==Style.Ribbon?127:210));
            Poly(new Vector2(-w+cut,h),new Vector2(w-cut,h),new Vector2(w-cut,-h),new Vector2(-w+cut,-h),a,btm);
            float thick=hot?2.5f:1.3f;
            for(int i=-1;i<=1;i+=2)
            {
                float x=i*w,s=i*(w-cut);
                Poly(new Vector2(s,h),new Vector2(x,h-cut),new Vector2(x,cut-h),new Vector2(s,-h),a,btm);
                Stroke(new Vector2(-w+cut,i*h),new Vector2(w-cut,i*h),thick,line);
                Stroke(new Vector2(x,h-cut),new Vector2(x,cut-h),thick,line);
                for(int j=-1;j<=1;j+=2)
                    Stroke(new Vector2(s,h*j),new Vector2(x,(h-cut)*j),thick,line);
                if(lit&&w>86)Star(i*(w-22),0,4,Tone(0x875027));
            }
        }
    }
}
