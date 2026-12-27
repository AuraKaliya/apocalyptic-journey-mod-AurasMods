#nullable enable
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;

namespace Aura.Core.Presentation
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TravelContact:MaskableGraphic
    {
        internal int Hue;
        float age;
        Vector2 point;
        bool echo;
        int hit=-1;
        internal void Sample(float time,Vector2 origin,bool joined,int attack=-1)
        {
            if(time>=.9f&&age>=.9f)return;
            age=time;point=origin;echo=joined;hit=attack;SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var ink=new TravelInk(vh);
            if(hit>=0){Strike(ink);return;}
            float spread=Mathf.Clamp01((age-(echo?.13f:0))/.45f);
            float r=(echo?77:128)*Ease(spread);
            float alpha=Bell(spread);
            for(int j=0;j<3;j++)
            {
                float a=Turn*j/3+spread;
                ink.Arc(point,r,r,a,1.81f,10,Hue,alpha*.43f);
                ink.Arc(point,r,r,a,1.81f,2.4f,0xfff6c9,alpha*.9f);
            }
            float flash=echo?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.09f,.17f,age))*
                Mathf.SmoothStep(1,0,Mathf.InverseLerp(.17f,.43f,age)):Bell(Mathf.InverseLerp(0,.43f,age));
            ink.Light(point,echo?78:126,echo?64:118,Hue,flash*(echo?.75f:.39f));
            if(echo)ink.Gleam(point,38,-.09f,0xffd077,flash);
            for(int i=0;i<(echo?46:24);i++)
            {
                float u=(age-.04f-Seed(i+83)*.17f)/(.31f+.35f*Seed(i+312));
                if(u<0||u>=1)continue;
                var dir=Dir(i*2.4f+u*1.6f);
                float envelope=Bell(u);
                float size=1.8f+3*Seed(i+782);
                Vector2 p;
                if(echo)
                {
                    // Lift the contact into the halo, never draw the bright core across the eyes.
                    var goal=new Vector2(0,258)+dir*49;
                    p=Vector2.Lerp(point,goal,u*u)+dir*(38*envelope)+Vector2.up*(48*envelope);
                    envelope*=Mathf.Lerp(.08f,1,Mathf.InverseLerp(23,65,(p-Vector2.up*201).magnitude));
                }
                else p=point+dir*(17+Ease(u)*(67+Seed(i+84)*76));
                if(i%7==0)ink.Gleam(p,12,age*2,Hue,envelope);
                else
                {
                    ink.Grain(p,size,i%3==0?Hue:0xffecac,envelope);
                    if(i%3==0)ink.Line(p,p-(echo?Vector2.up:dir)*18,2,Hue,envelope,.24f);
                }
            }
        }
        // A glancing blow leaves an asymmetric spray. Never put a protective
        // circle around somebody who actually lost HP to the attack.
        void Strike(TravelInk ink)
        {
            if(age>=.46f)return;
            int color=hit==1?0xec63ff:hit==2?0xff3954:0xff6823;
            var axis=hit==0?new Vector2(-1,.19f):hit==1?new Vector2(-.23f,-1):new Vector2(-.6f,-.8f);
            var side=Vector2.Perpendicular(axis);
            float flash=Mathf.InverseLerp(.145f,.012f,age);
            ink.Light(point,116,87,color,.94f*flash);
            ink.Light(point,43,35,0xffe5b3,.96f*flash);
            ink.Line(point-axis*96,point+axis*144,10,0xfff0cb,flash,.43f);
            ink.Line(point-side*47,point+side*63,4,0xffffff,flash);
            for(int j=0;j<38;j++)
            {
                float u=Mathf.InverseLerp(0,.16f+Seed(j+54)*.29f,age);
                if(u>=1)continue;
                var dir=axis*(Seed(j+83)*1.78f-.51f)+side*((Seed(j+41)-.5f)*1.92f);
                var delta=dir*(32+133*Seed(j+72));
                var p=point+delta*Ease(u)+Vector2.down*(52*u*u);
                float light=1-u*u;
                ink.Line(p-delta*(.54f*(1-u)),p,2.4f+2*Seed(j+101),j%3==0?0xfff8dd:color,light,.79f);
                if(j%6==0)ink.Shard(p,dir*10,3,0xffe6b9,color,Bell(u));
                else ink.Grain(p,3.1f,0xffdfb0,light);
            }
            for(int j=0;j<3;j++)
            {
                float t=Mathf.InverseLerp(.03f,.32f,age);
                var p=point+axis*(31+43*j)*Ease(t);
                ink.Curve(p-side*76,p+axis*49,p+side*46,3.2f,color,(1-t)*.76f);
            }
        }
    }
}
