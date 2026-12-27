#nullable enable
using TMPro;
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;
using static Aura.Core.Presentation.TravelSurface;
namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        // This is a presentation value carried across the round redraw, independent of
        // the next round's selected cards. It never awards damage or claims an echo.
        public readonly struct Blow
        {
            internal readonly WorldArt? End;
            internal readonly bool Shatter;
            internal readonly bool Left;
            internal readonly MirrorAttack Reply;
            public Blow(WorldArt? end,bool shatter,bool left=false,MirrorAttack reply=default)
            {End=end;Shatter=shatter;Left=left;Reply=reply;}
            internal bool Heavy=>End==WorldArt.Nova;
            internal int Light=>End==WorldArt.Frost?0x79e9ff:End==WorldArt.Repeat?0xd49dff:
                Heavy?0xff6621:Shatter?0xffbd4f:0xff9635;
            internal float Direction=>Left?-1:1;
            public float Pitch=>Heavy?.81f:End==WorldArt.Frost?1.18f:Shatter?1.06f:1;
        }
        TMP_Text? warning;
        string[] alerts=System.Array.Empty<string>();
        bool protectedBySpell;
        public void Footing(bool playing,bool warded)
        {
            protectedBySpell=warded;
            if(hero?.Boot!=null)hero.Boot.gameObject.SetActive(playing);
        }
        public bool PendingFooting;
        TravelImpact? flash;
        Vector2 mirrorCenter;
        // The final page can outlive the combat view. Carry the last pose by value.
        internal (Vector2 Center,float Scale)? MirrorPose { get; set; }
        static Vector2 Pupil(Vector2 center,float size)=>center+new Vector2(-43,27)*size;

        public void FootingHint(string red,string echo,string clear,string full,string ward,bool protectedNow,string pending)
        {
            alerts=new[]{red,echo,clear,full,ward,pending};
            Footing(true,protectedNow);
            warning=Text(Root,"",0,-494,740,48,26);
        }
        void Tell(bool exposed,bool claimed)
        {
            if(warning==null)return;
            int state=PendingFooting?5:claimed?1:protectedBySpell?4:!exposed?2:sweepBand==2?3:0;
            warning.text=alerts[state];
            warning.color=Tint(state==5?0xe2e2ff:state==0||state==3?0xff9d85:claimed?0xffe991:0x97ffdd);
        }
    }

    // Glints and fractures on the mirror itself. The lane has its own render pass.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TravelImpact:MaskableGraphic
    {
        internal TravelWorldView.Blow Result;
        Vector2 center;
        float charge,age=2,clock;
        public void Aim(Vector2 at,float time,float progress)
        {
            center=at;clock=time;
            bool active=charge>0;
            charge=Mathf.InverseLerp(.55f,1,progress);
            if(active||charge>0||age<.75f)SetVerticesDirty();
        }
        public void Hit(float value)
        {
            bool playing=age<.75f;
            age=value;
            if(playing||age<.75f)SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var ink=new TravelInk(vh);
            if(charge>0)Focus(ink);
            if(age<.75f)Break(ink);
        }

        void Focus(TravelInk ink)
        {
            float spin=clock*.92f;
            for(int j=0;j<3;j++)
            {
                float a=Turn*j/3+spin;
                float r=136+23*Mathf.Sin(2*spin+j)-81*charge;
                ink.Arc(center,r,r,a,1.78f,3.6f,0xff9265,charge*.84f);
                ink.Arc(center,r*1.25f,r*1.25f,-a,1.14f,2.4f,0xffd983,charge*.8f);
            }
            for(int i=0;i<78;i++)
            {
                float t=Mathf.Repeat(Seed(i+1)+clock*(.57f+Seed(i+347)),1);
                float a=Seed(i+92)*Turn+spin+t*t;
                var u=Dir(a);
                var pos=center+u*((1-t*t)*(85+Seed(i+647)*174)+9);
                float glow=charge*Bell(t);
                var velocity=u*(14+36*t)-Vector2.Perpendicular(u)*21;
                if(i%3==0)
                    ink.Curve(pos,pos+velocity*.58f,pos+velocity+Vector2.Perpendicular(u)*6,2,0xff8b69,glow,6);
                ink.Grain(pos,1.5f+Seed(394+i)*4,i%3==0?0xff7872:0xffeb92,glow);
            }
            ink.Light(center,143,115,0xfc2052,charge*.82f);
            ink.Line(center-Vector2.right*174,center+Vector2.right*174,11,0xff647d,charge,.5f);
            ink.Gleam(center,69*charge,0,0xff9274,charge);
        }
        // The first few frames stay tight on the point of contact. The crack and the
        // pressure front separate only when the mirror starts to move.
        void Break(TravelInk ink)
        {
            bool frost=Result.End==WorldArt.Frost;
            bool glass=Result.Shatter||frost;
            bool heavy=Result.Heavy;
            int hot=Result.Light;
            int rim=glass?0x81eaff:Result.End==WorldArt.Repeat?0xd2adff:0xffdb79;
            float t=Mathf.Clamp01(age/.75f);
            float flash=Mathf.InverseLerp(.156f,.026f,age);
            float wave=Mathf.InverseLerp(.035f,heavy?.53f:.398f,age);
            float scale=heavy?1.17f:1;
            float face=Result.Direction;
            var axis=new Vector2(face,heavy?-.54f:.24f).normalized;
            var normal=Vector2.Perpendicular(axis);
            var floor=new Vector2(center.x-71,-190);
            float spill=Bell(Mathf.InverseLerp(0,.43f,age));
            ink.Light(floor,358*scale,55,hot,spill*.49f);
            ink.Light(floor,198*scale,13,rim,spill*.44f);
            ink.Light(center,305*scale,201,hot,(1-t)*(1-t)*.67f);
            ink.Light(center,151,123,0xffeac9,flash*.8f);
            if(glass&&age<.32f)Fracture(ink,Mathf.Clamp01(age/.32f));

            float r=(24+Ease(wave)*221)*scale;
            for(int j=0;j<4;j++)
            {
                float a=Turn*(j/4f+.08f*wave)+.17f;
                float alpha=(1-wave)*(.48f+.52f*Bell(wave));
                float span=1.47f-.31f*Seed(j);
                ink.Arc(center,r,r*.78f,a,span,19,hot,alpha);
                ink.Arc(center,r,r*.78f,a,span,4,rim,alpha);
                ink.Arc(center,r*.93f,r*.68f,a+.21f,span*.85f,2,0xfff7d3,alpha);
            }
            for(int i=0;i<112;i++)
            {
                float delay=.035f+Seed(i+282)*.097f;
                float u=(t-delay)/(.32f+.54f*Seed(i+70));
                if(u<0||u>=1)continue;
                var dir=Dir(Turn*Seed(i+478));
                float length=(88+Seed(i+64)*247)*scale;
                var p=center+dir*(length*Ease(u))+axis*(48*Ease(u))+Vector2.down*(u*u*(45+Seed(i+764)*109));
                float a=(1-u)*Mathf.Clamp01(u*23);
                float size=1.6f+Seed(i+756)*4.4f;
                if(i%(glass?3:7)==1)
                {
                    var edge=Dir(i*1.87f+u*(4+7*Seed(i+603)));
                    ink.Shard(p,edge*(size*(glass?5.1f:3.5f)),size*Mathf.Cos(i+u*8),
                        glass?0xd6fcff:0xffefaf,glass?0x4698ff:0xb45f61,a);
                    if(i%4==1)ink.Gleam(p+edge*size,19,.17f,rim,a*a);
                }
                else
                {
                    var tail=p-dir*(7+length*.21f*(1-u))+Vector2.up*(u*17);
                    if(i%3==0)ink.Line(tail,p,6,hot,a*.79f,.79f);
                    ink.Line(tail,p,size*.59f,i%4==2?hot:rim,a,.79f);
                    ink.Grain(p,size,0xfffaca,a);
                }
            }
            if(flash<=0)return;
            var focus=center-axis*9;
            for(int i=0;i<13;i++)
            {
                float slope=Seed(i+89)*2-1;
                var ray=(axis+normal*slope).normalized*(93+Seed(i+92)*207)*scale;
                if(i%3==0)ray*=-.69f;
                ink.Line(focus,focus+ray,11,hot,flash*.97f,.16f);
                ink.Line(focus,focus+ray,3.8f,0xfff8cf,flash,.18f);
            }
            var streak=axis*(249+121*wave)*scale;
            ink.Line(center-streak,center+streak,26,hot,.95f*flash,.5f);
            ink.Line(center-streak,center+streak,5.8f,0xfffff4,flash,.5f);
            ink.Gleam(center,122*scale,.21f,rim,flash);
        }
        void Fracture(TravelInk ink,float t)
        {
            float grow=Mathf.InverseLerp(0,.25f,t);
            float opacity=Mathf.InverseLerp(1,.26f,t);
            for(int k=0;k<9;k++)
            {
                var v=Dir(k*Turn/9+.41f*Seed(k+61));
                var across=Vector2.Perpendicular(v);
                float d=(92+Seed(k+431)*98)*grow;
                var p=center;
                for(int j=0;j<=5;j++)
                {
                    float u=j*.2f;
                    p=center+(v*u+across*((Seed(k*31+j)-.5f)*.26f*Bell(u)))*d;
                    ink.Knot(j==0,p,v,4.6f-3.5f*u,0xbbfaff,(1-u*.66f)*opacity);
                }
                ink.Shard(p-v*18,v*21,5.3f,0xeaffff,0x589aff,Bell(t));
                ink.Line(p-v*d*.48f,p-v*4+across*24,2.8f,0x7cecfe,opacity,.31f);
            }
        }
    }
}
