#nullable enable
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;

namespace Aura.Core.Presentation
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TravelWater:MaskableGraphic
    {
        struct Contact
        {
            internal Vector2 Point;
            internal float Start,Scale;
            internal int Seed;
        }
        readonly Contact[] steps=new Contact[8];
        int cursor;
        float clock;
        const float Duration=.76f;
        bool active;
        internal void Touch(Vector2 point,float start,float size,bool left)
        {
            int slot=cursor;
            cursor=(cursor+1)%steps.Length;
            steps[slot]=new Contact{Point=point,Start=start,Scale=size,Seed=slot*79+(left?43:0)};
            active=true;
        }
        internal void Resume(TravelWater previous)
        {
            if(!previous.active)return;
            System.Array.Copy(previous.steps,steps,steps.Length);
            cursor=previous.cursor;active=true;
            Tick(previous.clock);
        }
        internal void Tick(float time)
        {
            if(!active)return;
            clock=time;
            active=false;
            for(int i=0;i<steps.Length;i++)
            {
                if(steps[i].Scale==0)continue;
                if(clock-steps[i].Start>=Duration)steps[i]=default;
                else active=true;
            }
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var ink=new TravelInk(vh);
            foreach(var hit in steps)
            {
                if(hit.Scale==0)continue;
                float t=Mathf.Clamp01((clock-hit.Start)/Duration);
                var point=hit.Point;
                float s=hit.Scale;
                ink.Light(point,59*s,13*s,0xaff3ff,.6f*Mathf.Clamp01(1-3*t));
                for(int j=0;j<2;j++)
                {
                    float u=Mathf.InverseLerp(.14f*j,1,t);
                    float r=(8+Ease(u)*(79-23*j))*s;
                    float a=Mathf.Min(1,14*u)*(1-u);
                    // Break the reflected light on the leading and trailing edges of the wave.
                    for(int i=0;i<4;i++)
                    {
                        float angle=i*1.57f+Seed(hit.Seed+3*i)*.74f+.23f*u;
                        ink.Arc(point,r,r*.31f,angle,1.48f,3.4f,0x3c6183,a*.86f,12);
                        ink.Arc(point,r,r*.31f+1.7f,angle,1.43f,1.95f,i==0?0xffebc4:0xd6fbff,a,12);
                    }
                }
                for(int i=0;i<18;i++)
                {
                    int k=hit.Seed+i;
                    float u=t/(.29f+.27f*Seed(k+47));
                    if(u>=1.32f)continue;
                    float dx=(13+Seed(k)*58)*(i%2==0?-1:1);
                    float dy=22*Seed(k+89)-11;
                    var offset=new Vector2(dx,dy)*s;
                    if(u>=1)
                    {
                        float d=(u-1)/.32f;
                        ink.Arc(point+offset,13*d,4*d,2.5f,4f,1.4f,0xc3eeff,Bell(d)*.71f,9);
                        continue;
                    }
                    float h=9+Seed(k+21)*39;
                    var drop=point+offset*u+Vector2.up*(4*h*s*u*(1-u));
                    var velocity=new Vector2(dx,dy+4*h*(1-2*u)).normalized;
                    float size=1.55f+2*Seed(k+318);
                    float power=Mathf.Min(1,11*u);
                    ink.Line(drop-velocity*(size*3.7f),drop,1.65f,0x8fdcff,power*.81f,.68f);
                    ink.Grain(drop,size,0xf1feff,power);
                    if(i%4==0)ink.Light(drop,7,6,0x9adcff,Bell(u)*.42f);
                }
            }
        }
    }
}
