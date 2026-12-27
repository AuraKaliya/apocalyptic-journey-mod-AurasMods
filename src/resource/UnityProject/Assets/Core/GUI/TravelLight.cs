#nullable enable
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;

namespace Aura.Core.Presentation
{
    // One transparent mesh for the entire field. No objects or timers per particle.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TravelLight:MaskableGraphic
    {
        public enum Weather { Gate, Garden, Frost, Fire, Interior, Dawn }
        public Weather Kind;
        float clock;
        Vector2 scroll;
        float lamp=-1;
        internal void AtLamp(float time,float light)
        {
            clock=time;lamp=light;SetVerticesDirty();
        }
        void LampGlow(TravelInk ink)
        {
            for(int i=0;i<28;i++)
            {
                float u=Mathf.Repeat(Seed(i)+clock*(.36f+.47f*Seed(i+121)),1);
                float angle=Turn*Seed(i+28)+clock*1.3f;
                var p=new Vector2((22+47*u)*Mathf.Cos(angle)+17*Mathf.Sin(5*u+angle),
                    -46+145*u+16*Mathf.Sin(2*angle));
                float alpha=Bell(u)*lamp;
                if(i%8==0)ink.Gleam(p,13+4*Seed(i+47),angle*.71f,0xffbc50,alpha);
                else
                {
                    ink.Light(p,11,12,0xffa128,alpha*.44f);
                    ink.Grain(p,2.1f+3.2f*Seed(i+99),0xffefb6,alpha);
                }
            }
        }
        public void Render(float time,Vector2 movement)
        {
            clock=time;scroll=movement;SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            bool gate=Kind==Weather.Gate,ice=Kind==Weather.Frost,fire=Kind==Weather.Fire;
            var ink=new TravelInk(vh);
            if(lamp>=0){LampGlow(ink);return;}
            Color32 ColorOf(int rgb,float alpha)
            {
                Color c=SceneFrame.Tint(rgb);c.a=alpha*color.a;return c;
            }
            void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 x,Color32 y,Color32 z,Color32 w)
            {
                int n=vh.currentVertCount;
                vh.AddVert(a,x,Vector2.zero);vh.AddVert(b,y,Vector2.zero);vh.AddVert(c,z,Vector2.zero);vh.AddVert(d,w,Vector2.zero);
                vh.AddTriangle(n,n+1,n+2);vh.AddTriangle(n,n+2,n+3);
            }
            void Ray(float x,float w,float drift,float energy)
            {
                var a=new Vector2(x,740);var b=new Vector2(x+drift,-470);
                Color32 clear=ColorOf(0xffdf99,0), hot=ColorOf(ice?0xffefc3:0xffdf99,energy);
                for(int sign=-1;sign<=1;sign+=2)
                {
                    var v=Vector2.right*(w*sign);
                    var mid=Vector2.Lerp(a,b,.68f);
                    var glow=ColorOf(0xffdb97,energy*.44f);
                    Quad(a,a+v,mid+v*1.6f,mid,hot,clear,clear,glow);
                    Quad(mid,mid+v*1.6f,b+v*1.9f,b,glow,clear,clear,clear);
                }
            }
            if(!gate&&!fire)
            {
                for(int i=0;i<10;i++)
                {
                    float ofs=Seed(i*13);
                    float x=(ice?-817:706)+scroll.x*.41f+430*ofs+26*Mathf.Sin(clock*.23f+i*4);
                    Ray(x,i%3==0?91:20+33*Seed(i),ice?1420:-1060,
                        (.05f+.042f*Mathf.Sin(clock*.37f+i*3))*(i==0?2.4f:1));
                }
            }
            int count=gate?152:ice?206:fire?104:139;
            for(int i=0;i<count;i++)
            {
                float z=Seed(i*17+4),rate=(.34f+z*.91f)*(ice?1.62f:1);
                float t=clock*rate;
                float a=Seed(i*3+1)*Turn;
                float spin=t*.78f+a;
                float x=Mathf.Repeat(Seed(i+547)*2300+(ice?82:13)*t+33*Mathf.Sin(spin),2300)-1150;
                float y=Mathf.Repeat(Seed(i+212)*1360+(ice?-86:fire?68:23)*t+18*Mathf.Sin(a+clock*.64f),1360)-680;
                float s=1.25f+z*z*3.3f;
                float light=.53f+.41f*Mathf.Sin(t*2.1f+a);
                bool petal=Kind==Weather.Garden&&i%6==0;
                if(petal)
                {
                    x+=53*Mathf.Cos(t*.78f);
                    y=Mathf.Repeat(113*i-61*t,1420)-710;
                    light=.68f+.22f*Mathf.Sin(a+t);
                }
                if(gate&&i%3!=0)
                {
                    float r=285+41*Mathf.Sin(i+clock*.7f)+29*z;
                    var orbit=Dir(a+t*.17f)*r;
                    x=-420+orbit.x;y=129+orbit.y;
                }
                var pos=new Vector2(x,y)+scroll*(.63f+z*.66f);
                if(Mathf.Abs(pos.x)>1000||Mathf.Abs(pos.y)>580)continue;
                light*=color.a;
                if(petal)
                {
                    var axis=Dir(a+t+Mathf.Sin(t)*.7f)*(s*2.18f);
                    float turn=Mathf.Cos(spin*2.6f);
                    ink.Shard(pos,axis,s*1.37f*turn,0xffdeff,0xb78ada,light);
                    ink.Light(pos,s*4,s*2.4f,0xeec9ff,light*.19f);
                    continue;
                }
                int rgb=ice?0xc5edff:fire?0xff9837:0xffdc8a;
                if(i%4==2)ink.Light(pos,s*4.2f,s*4.2f,rgb,light*.35f);
                if(ice||fire)
                {
                    // Short exposures along the wind or updraft, with only the closest in focus.
                    var tail=ice?new Vector2(-.8f,.87f):new Vector2(.46f*Mathf.Sin(spin),-1.2f);
                    ink.Line(pos,pos+tail*s*(1.1f+z*2),s*.61f,rgb,light*.79f,.26f);
                }
                if(i%15==0&&!ice&&!fire)
                    ink.Gleam(pos,s*(2.7f+1.5f*light),a+t*.29f,rgb,light);
                else
                    ink.Grain(pos,s,i%3==0?(ice?0xffffff:0xfff2bf):rgb,light);
            }
        }
    }
    // Project the same source frame from the planted foot. The head and the heel have different opacity.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TravelProjection:RawImage
    {
        public bool Reflection;
        TravelRig rig;
        float lift;
        internal void Pose(TravelRig motion,float height){rig=motion;lift=height;SetVerticesDirty();}
        float offset,length;
        public void Place(float lateral,float height)
        {
            if(Mathf.Abs(lateral-offset)+Mathf.Abs(height-length)<.006f)return;
            offset=lateral;length=height;SetVerticesDirty();
        }
        float ripple;
        public void Ripple(float clock,float amount)
        {
            if(!Reflection)return;
            ripple=clock*3.2f;amplitude=amount;
            SetVerticesDirty();
        }
        float amplitude;
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r=rectTransform.rect;
            var uv=uvRect;
            int count=Reflection?21:4;
            for(int i=0;i<=count;i++)
            {
                float t=i/(float)count;
                float height=Mathf.Lerp(r.yMin,r.yMax,t);
                float wave=Reflection?Mathf.Sin(41*t+ripple)*amplitude*Mathf.Min(1,t*4):0;
                var shade=color;
                shade.a*=Reflection?Mathf.Pow(1-t,1.45f)*(.8f+.2f*Mathf.Cos(25*t+ripple)):(1-.68f*t);
                float dx=(height+lift)*offset+wave;
                float y=-lift*length;
                float iy=Mathf.Lerp(uv.yMin,uv.yMax,t);
                shade.a*=rig.Opacity(height);
                const int cols=6;
                for(int j=0;j<=cols;j++)
                {
                    float u=j/(float)cols;
                    var pt=rig.Point(new Vector2(r.xMin+r.width*u,height));
                    int k=vh.currentVertCount;
                    vh.AddVert(new Vector3(pt.x+dx,y-pt.y*length,0),shade,new Vector2(uv.xMin+uv.width*u,iy));
                    if(i==0||j==0)continue;
                    vh.AddTriangle(k-cols-2,k-cols-1,k);vh.AddTriangle(k-cols-2,k,k-1);
                }
            }
        }
    }
}
