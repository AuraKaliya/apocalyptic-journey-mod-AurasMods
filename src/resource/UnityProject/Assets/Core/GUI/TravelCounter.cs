#nullable enable
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;
using Attack=Aura.Core.Presentation.TravelWorldView.MirrorAttack;

namespace Aura.Core.Presentation
{
    // Telegraphs are reversible samples of the execution clock. The impact pass
    // starts only on the next, confirmed snapshot. No particle owns a timer.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TravelCounter:MaskableGraphic
    {
        internal static readonly Vector2 Eclipse=new Vector2(-128,183);
        Attack spell;
        Vector2 eye;
        float lane,half,p,age,clock;
        bool fired=>age>=0;
        float fade=>fired?1-Smooth(.12f,.64f,age):1;
        static float Smooth(float a,float b,float t)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        internal void Sample(Attack attack,Vector2 origin,float center,float radius,float progress,float elapsed)
        {
            bool active=attack.Active&&(elapsed<0?progress>.08f:elapsed<.69f);
            if(!active&&!spell.Active)return;
            spell=active?attack:default;
            eye=origin;lane=center;half=radius;
            p=elapsed>=0?1:progress;age=elapsed;
            clock=p*TravelCastBeat.Duration+Mathf.Max(0,age);
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if(!spell.Active)return;
            var ink=new TravelInk(vh);
            if(spell.Band==0)Crescent(ink);
            else if(spell.Band==1)Lances(ink);
            else Totality(ink);
            Marks(ink);
            if(fired)Surface(ink);
        }
        // The footprint outline, unlike the moving warning inside it, never
        // crosses the host's dividing line. Both edges survive overlapping spells.
        void Marks(TravelInk ink)
        {
            float a=Smooth(.10f,.42f,p)*(fired?1-Smooth(.045f,.38f,age):1);
            if(a<=0)return;
            float lockIn=Smooth(.65f,.96f,p);
            int shade=spell.Mist?0x7feeea:0xff6251;
            for(int j=-1;j<=1;j+=2)
            {
                float y=lane+(half-2)*j;
                var l=new Vector2(-1130,y);var r=new Vector2(1130,y);
                ink.Line(l,r,11,shade,.69f*a);
                ink.Line(l,r,2.8f,0xffefd1,.82f*a);
                for(int i=-7;i<=7;i++)
                {
                    var v=new Vector2(i*138,y);
                    var u=new Vector2(0,-j*(6+10*lockIn));
                    ink.Shard(v+u*.57f,u*.57f,3+1.5f*lockIn,0xffedc1,shade,a*.94f);
                }
            }
            for(int i=0;i<52;i++)
            {
                int n=i*71;
                float t=Mathf.Repeat(Seed(n)+clock*.95f,1);
                int dir=spell.Band==1?1:-1;
                var b=new Vector2(2060*Seed(n+66)-1030,lane+(Seed(n+71)-.5f)*half*1.41f);
                b.x+=dir*(t-.5f)*226;
                ink.Line(b,b+Vector2.right*(dir*(24+54*Seed(n+57))),1.3f+Seed(n+17),0xffceb3,a*Bell(t)*.78f);
            }
        }
        // Near lane: a hooked blade unwinds from the pupil and banks low over
        // the paving. On release a single cutting edge traverses the whole lane.
        void Crescent(TravelInk ink)
        {
            float form=Smooth(.09f,.56f,p);
            float wind=Smooth(.46f,.85f,p);
            float cut=fired?Ease(Mathf.InverseLerp(0,Attack.BladeSeconds,age)):0;
            float a=form*(fired?1-Smooth(.115f,.28f,age):1);
            if(a<=0)return;
            var head=Vector2.Lerp(eye,new Vector2(Attack.BladeStart+38*(1-wind),lane+87+14*wind),form);
            head+=new Vector2(-Attack.BladeTravel*cut,68*Bell(form)-56*cut);
            float angle=-.31f+.43f*wind-.30f*cut;
            var tangent=Dir(angle);
            var upright=Vector2.Perpendicular(tangent);
            float span=(117+56*wind)*form;
            // Two curved, tapered faces and a hairline on the sharpened edge.
            for(int j=0;j<5;j++)
            {
                float gap=j==0?0:j==1?4:j==2?0:j==3?39:-21;
                float w=j==0?63:j==1?27:j==2?6:j==3?3:2.4f;
                int color=j==0?0xe20637:j==1?0xff5824:j==2?0xfff6c6:0xffb250;
                for(int k=0;k<=42;k++)
                {
                    float t=k/42f;
                    float arc=Bell(t);
                    float sweep=2*t-1;
                    var point=head+upright*(sweep*span)+tangent*((1-arc)*(132+42*wind)+gap);
                    var axis=upright*(2*span)-tangent*((132+42*wind)*Mathf.PI*Mathf.Cos(t*Mathf.PI));
                    ink.Knot(k==0,point,axis,w*(.02f+arc*arc),color,a*Mathf.Sqrt(Mathf.Max(0,arc)));
                }
            }
            for(int j=-1;j<=1;j+=2)
            {
                var start=head+upright*(j*span*.61f)+tangent*83;
                ink.Shard(start,-tangent*(27*form)+upright*(j*19*form),9*form,0xffc257,0xaf1647,a);
            }
            ink.Light(head,184,124,0xff3327,a*.65f);
            ink.Gleam(head,58+29*wind,.09f,0xff7637,a);
            for(int j=0;j<35;j++)
            {
                float t=Mathf.Repeat(Seed(j*39)+clock*(.44f+.29f*Seed(j+14)),1);
                float side=j%2==0?1:-1;
                var v=tangent*(t*t*149+Seed(j+18)*38)+upright*(side*t*span);
                var pos=head+v;
                ink.Line(pos,pos-v*.22f,1.9f,0xffcd63,Bell(t)*a);
                ink.Grain(pos,2+Seed(j*37)*4,0xffeb9a,Bell(t)*a);
            }
            if(!fired)
            {
                var grip=head+tangent*54;
                var bend=(eye+grip)*.5f+new Vector2(155,26);
                ink.Curve(eye,bend,grip,19,0xff4d21,a*.68f);
                ink.Curve(eye,bend,grip,2.5f,0xffd566,a);
                for(int j=0;j<4;j++)
                {
                    float length=wind*(361+100*j);
                    var point=new Vector2(head.x,lane+j*7-10);
                    ink.Line(point-Vector2.right*length,point,2,0xffce71,a*wind*.85f,.83f);
                }
            }
            else
            {
                for(int j=0;j<24;j++)
                {
                    float d=Seed(j*49);
                    var at=head+upright*((d-.5f)*232);
                    float length=490+610*Seed(j+47);
                    ink.Curve(at,at+new Vector2(length*.45f,-38),at+new Vector2(length,27),
                        j%5==0?28:1.2f+3*d,j%5==0?0xff302b:0xffcc72,a*Bell(cut));
                }
            }
        }

        // Far lane: six prism tips draw out of the mirror, hold above six glints
        // and descend together. The burning seam between tips is also dangerous.
        void Lances(TravelInk ink)
        {
            for(int i=0;i<6;i++)
            {
                float x=-803+314*i;
                float start=.105f+.038f*i;
                float open=Smooth(start,start+.31f,p);
                if(open<=0)continue;
                float lockIn=Smooth(.49f,.77f,p);
                float drop=fired?Smooth(0,.083f,age):0;
                float a=open*(fired?1-Smooth(.083f,.237f,age):1);
                var target=new Vector2(x,lane);
                var axis=new Vector2(.12f+.015f*i,1).normalized;
                var side=Vector2.Perpendicular(axis);
                float raised=315+34*Mathf.Sin(i*1.61f)-lockIn*26+6*Mathf.Sin(clock*4+i);
                var tip=Vector2.Lerp(eye,target+axis*raised,open)+Vector2.up*(85*Bell(open));
                tip=Vector2.Lerp(tip,target,drop);
                float priority=1-.32f*Smooth(.68f,.85f,p)*(1-drop);
                float energy=a*priority;
                float length=(119+34*lockIn)*open;
                var tail=tip+axis*length;
                if(lockIn>0)
                {
                    ink.Line(target,tip,12,0xc034ff,lockIn*a*.48f);
                    ink.Line(target,tip,2.2f,0xffbeff,lockIn*a*.89f,.31f);
                    ink.Light(target,124,18,0xff4ac5,lockIn*a);
                    ink.Line(target-Vector2.right*184,target+Vector2.right*184,4.8f,0xff8bec,lockIn*a);
                    ink.Gleam(target,24,0,0xff5097,lockIn*a);
                }
                if(open<1)
                {
                    var bend=(tip+eye)*.5f+Vector2.up*61;
                    ink.Curve(eye,bend,tip,4,0xce75ff,Bell(open));
                }
                ink.Light(tip+axis*(length*.31f),84,152,0xb409f3,.64f*energy);
                ink.Shard(tip+axis*(length*.48f),-axis*(length*.48f),23*open,0xffb2ff,0x7216e1,energy);
                ink.Line(tip,tail,4.2f,0xffffff,energy);
                var socket=tip+axis*(length*.66f);
                ink.Line(socket-side*36,socket+side*36,3.7f,0xffebad,energy);
                ink.Shard(socket,axis*14,8,0xffe498,0xff4696,energy);
                for(int j=-1;j<=1;j+=2)
                {
                    var mid=tip+axis*(length*.58f)+side*(j*22*open);
                    var edge=mid+axis*(length*.34f)+side*(j*16*open);
                    ink.Line(tip,mid,3.1f,0xffbcfb,energy);
                    ink.Line(mid,socket,2.8f,0xffcb8b,energy);
                    ink.Shard((mid+edge)*.5f,(mid-edge)*.5f,5*open,0xf7daff,0x892cff,energy);
                }
                ink.Gleam(tip,26,.25f,0xff76dc,energy);
                if(drop<=0)continue;
                ink.Line(target,tail+axis*447,29,0xa12bfa,drop*a);
                ink.Line(target,tail+axis*402,8,0xffe2ff,drop*a,.2f);
                ink.Gleam(target,63,.2f,0xff99ef,drop*a);
                ink.Light(target,193,96,0xe043f7,drop*a);
            }
        }

        // Full field: the mirror eclipses the sky. A broken outer ring flies
        // apart in cold fragments. The inner ring still hits the entire floor.
        void Totality(TravelInk ink)
        {
            float open=Smooth(.09f,.47f,p);
            float close=Smooth(.42f,.83f,p);
            float release=fired?Smooth(0,.095f,age):0;
            float a=open*(fired?1-Smooth(.075f,.47f,age):1);
            if(a<=0)return;
            var center=Vector2.Lerp(eye,Eclipse,open)+Vector2.up*(73*Bell(open)-27*release);
            float r=open*(67+25*close+16*release);
            if(!fired)
            {
                var notch=center+new Vector2(r,0);
                var bend=(eye+notch)*.5f+Vector2.up*33;
                ink.Curve(eye,bend,notch,13,0xf53451,.68f*a);
                ink.Curve(eye,bend,notch,2.8f,0xffc991,.92f*a);
                ink.Line(eye,center,1.9f,0xffb1c8,a);
            }
            ink.Light(center,4*r,3.6f*r,0xff123f,.68f*a);
            for(int i=0;i<25;i++)
            {
                float angle=Turn*i/25+clock*.33f;
                var d=Dir(angle);
                float width=r*(.14f+.36f*Seed(i+112));
                var wing=d*(r*1.30f)+center;
                var v=Vector2.Perpendicular(d);
                ink.Shard(wing,d*width+v*r*.14f,5*open,i%2==0?0xffc164:0xff7d97,0x9d163b,.94f*a);
                ink.Curve(wing-d*width,wing+v*width*1.6f,wing+d*width+v*width,2.8f,0xff7a41,.96f*a);
            }
            float fracture=spell.Split?Smooth(.956f,1,p):0;
            float split=fracture*(fired?1+5*Ease(Mathf.InverseLerp(0,.4f,age)):.55f);
            for(int i=0;i<8;i++)
            {
                float angle=i*Turn/8-clock*.55f;
                Vector2 part=center+Dir(angle+.33f)*(split*(11+13*Seed(i+1)));
                int color=fracture>.1f?0x87e6ff:spell.Cover&&p>.94f?0xffd367:0xff5364;
                ink.Arc(part,r*1.42f,r*1.42f,angle,.72f,15,color,a*.87f);
                ink.Arc(part,r*1.42f,r*1.42f,angle,.72f,2.8f,0xffefdc,a);
                if(fracture>0)
                {
                    var tip=part+Dir(angle)*(r*1.42f);
                    ink.Shard(tip,Dir(angle+split)*18,6,0xceffff,0x479aff,fracture*a);
                    for(int j=0;j<5;j++)
                    {
                        int k=i*67+j;
                        var at=tip+Dir(angle+Seed(k)*2-1)*(split*(5+17*Seed(k+9)));
                        ink.Shard(at,Dir(k*1.7f+split)*(5+10*Seed(k+7)),4,0xcfffff,0x5182e4,fracture*a);
                    }
                }
            }
            float corona=clock*2.63f;
            for(int j=0;j<3;j++)
            {
                for(int i=0;i<=80;i++)
                {
                    float angle=Turn*i/80;
                    var u=Dir(angle);
                    float flicker=4*Mathf.Sin(7*angle+corona)+2*Mathf.Sin(angle*19-corona*2);
                    ink.Knot(i==0,center+u*(r+flicker*open),Vector2.Perpendicular(u),
                        open*(j==0?26:j==1?12:4),j==0?0xfc1521:j==1?0xff763a:0xffedb8,a);
                }
            }
            ink.Disc(center,r*.95f,0x09091f,0x460c35,a);
            for(int i=0;i<48;i++)
            {
                float t=Mathf.Repeat(Seed(31*i)+clock*.37f,1);
                var dir=Dir(Turn*Seed(63+i)+t*t*1.8f);
                var pos=center+dir*r*(.93f-t*.68f);
                var spin=Vector2.Perpendicular(dir)*r*(.34f-.21f*t);
                ink.Curve(pos-spin-dir*6,pos,pos+spin,2.6f,i%4==1?0xff9779:0xdd305c,Bell(t)*.62f*a,6);
                ink.Grain(pos,2.7f,0xffdfb2,Bell(t)*a);
            }
            ink.Arc(center,r*.80f,r*.80f,-clock*2,4.9f,2.6f,0xff6e45,a*.73f,38);
            ink.Light(center,r*.43f,r*.27f,0xf52e64,a*(.32f+.49f*close));
            var slit=Vector2.right*r*.81f;
            ink.Line(center-slit,center+slit,3+6*close,0xff2941,a);
            ink.Gleam(center,(26+42*close)*open,.03f,0xf9515c,a);
            int beams=spell.Split||spell.Cover?5:9;
            for(int i=0;i<beams;i++)
            {
                var point=new Vector2(Mathf.Lerp(-916,916,(i+.5f)/beams),lane);
                var u=(point-center).normalized;
                var from=center+u*r;
                float l=Smooth(.49f,.78f,p);
                ink.Line(from,point,1.6f,0xff92a1,a*l*.70f);
                ink.Gleam(point,29,0,0xff3953,a*l);
                if(release<=0)continue;
                ink.Line(from,point,51,0xff2632,a*release,.78f);
                ink.Line(from,point,7,0xffda83,a*release);
                ink.Light(point,223,104,0xff4946,release*a);
            }
        }

        void Surface(TravelInk ink)
        {
            float t=Mathf.InverseLerp(0,.53f,age);
            float a=fade;
            bool icy=spell.Split||spell.Mist;
            int key=spell.Mist?0x67e3ff:spell.Tint;
            int hot=icy?0xbdffff:spell.Band==1?0xffb5ff:0xffd98a;
            float intensity=spell.Split||spell.Cover?.72f:1;
            var at=new Vector2(0,lane);
            float fire=Smooth(0,.052f,age)*fade*intensity;
            ink.Light(at,1670,half*1.36f,key,.8f*fire);
            ink.Line(at-Vector2.right*1370,at+Vector2.right*1370,31,key,fire);
            ink.Line(at-Vector2.right*1370,at+Vector2.right*1370,5,hot,fire);
            for(int i=0;i<153;i++)
            {
                int k=i*17;
                float x=Seed(k)*2040-1020;
                float delay=spell.ContactTime(x);
                float u=Mathf.InverseLerp(delay+Seed(k+8)*.08f,.32f+.31f*Seed(k+42),age);
                if(u<=0||u>=1)continue;
                var floor=new Vector2(x,lane+half*(Seed(k+14)-.5f)*1.68f);
                var velocity=new Vector2(spell.Band==0?-151+87*Seed(k+63):118*(Seed(k+39)-.5f),
                    (49+174*Seed(k+55))*intensity);
                float gravity=.81f*velocity.y;
                var pos=floor+velocity*u-Vector2.up*(gravity*u*u);
                float alpha=Bell(u);
                if(i%4==0)
                {
                    var dir=Dir(Seed(k+106)*Turn+u*6);
                    ink.Shard(pos,dir*(4+14*Seed(k+23)),3.3f,hot,key,alpha);
                }
                else
                {
                    var delta=velocity-Vector2.up*(2*u*gravity);
                    ink.Line(pos,pos-delta*.11f,2.8f,hot,alpha);
                    ink.Grain(pos,2+4*Seed(k+29),hot,alpha);
                }
                if(i%6==0)ink.Light(floor,87,10,key,.74f*alpha);
            }
            if(spell.Mist||spell.Cover)
            {
                int color=spell.Mist?0x6ef3ef:0xffdb77;
                for(int j=0;j<15;j++)
                {
                    var pt=new Vector2(j*144-984,lane);
                    ink.Light(pt+Vector2.up*39,189,102,color,fire*.49f);
                    ink.Arc(pt,151,75+61*t,0,Mathf.PI,4,color,fire*.81f);
                }
            }
        }
    }
}
