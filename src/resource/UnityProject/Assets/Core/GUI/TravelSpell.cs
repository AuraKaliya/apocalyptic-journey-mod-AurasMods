#nullable enable
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;

namespace Aura.Core.Presentation
{
    // A cast has one mesh behind the characters. Nothing is simulated between frames:
    // render directly from the same round fraction and hand pose that drive the caster.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TravelSpell:MaskableGraphic
    {
        internal WorldArt Effect;
        internal int Slot,ColorKey;
        internal bool Reprise;
        internal readonly Vector2?[] Allies=new Vector2?[4];
        Vector2 palm,foot,target,origin,orb,bend;
        TravelCastBeat beat;
        float scale,clearance,orbScale,earlyLift,weight;
        float action=>beat.Action;
        float flight=>beat.Flight;
        float time=>beat.Time;
        bool left,crowded;
        internal float Power { get; private set; }
        internal Vector2 Source { get; private set; }
        internal int Bounce { get; private set; }

        internal void Sample(Vector2 hand,Vector2 point,Vector2 destination,Vector2 launch,TravelCastBeat timing,
            float size,float clarity,RectTransform? sun,int seats,bool solar,bool local,bool facesLeft)
        {
            if(action<=0&&timing.Action<=0)return;
            palm=hand;foot=point;target=destination;origin=launch;
            beat=timing;scale=size;clearance=clarity;left=facesLeft;crowded=seats>2;
            weight=seats<=2?1:local?.95f:.74f;
            if(sun!=null){orb=sun.anchoredPosition;orbScale=sun.localScale.x;}
            bool support=Effect==WorldArt.Mend||Effect==WorldArt.Ward;
            // Two distinct silhouettes can still merge on the same arc. Reserve the
            // upper route for the ice crystal and a lower tangent for the fire feather.
            float rise=seats==1?98:Slot%2==0?158:63;
            if(solar&&seats>1)rise=Effect==WorldArt.Frost?205:26;
            float ceiling=Mathf.Max(12,301-(origin.y+target.y)*.5f);
            var delta=target-origin;
            float reach=Mathf.Min(1,delta.magnitude/375);
            float arc=Mathf.Clamp(rise+(Slot/2)*29,12,ceiling);
            bend=new Vector2(-22*Mathf.Clamp(delta.x/95,-1,1),arc)*reach;
            // Clear the next caster's head early, then flatten under the sun.
            earlyLift=crowded&&solar&&Effect==WorldArt.Strike?Mathf.Min(120,2*(ceiling-arc))*reach:0;
            Source=sun!=null?orb:support?hand:Path(flight);
            Bounce=Reprise&&flight<=0?0xc793ff:ColorKey;
            Power=action<=0?0:support?beat.Palm:Mathf.Max(beat.Palm,.84f*Bell(flight));
            Power*=Mathf.Lerp(clarity,1,Mathf.Clamp01(flight*5))*weight;
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if(action<=0)return;
            var ink=new TravelInk(vh);
            Gather(ink);
            if(Effect==WorldArt.Ward){Shield(ink);return;}
            if(Effect==WorldArt.Mend){Spring(ink);return;}
            if(Power>0)
            {
                float y=Mathf.Lerp(foot.y,-158,flight);
                float spread=1+Mathf.Clamp01((Source.y-y)/365);
                var pool=new Vector2(Source.x,y);
                ink.Light(pool,97*spread,16*spread,ColorKey,.37f*Power);
                ink.Light(pool+Vector2.down*7,48*spread,5,ColorKey,.23f*Power);
                for(int j=0;j<6;j++)
                {
                    float dx=(Seed(j)-.5f)*118;
                    var p=pool+new Vector2(dx,19-8*j);
                    float s=11+33*Seed(j+29);
                    ink.Line(p-Vector2.right*s,p+Vector2.right*s,2,ColorKey,Power*.45f);
                }
            }
            if(Effect==WorldArt.Nova)Sun(ink);
            else Bolt(ink);
            if(beat.Contact>0)Contact(ink);
        }
        void Gather(TravelInk ink)
        {
            float open=beat.Palm*clearance*weight;
            if(open<.01f)return;
            int key=Reprise?0xc791ff:ColorKey;
            ink.Light(palm,83*open,71*open,key,open*.68f);
            for(int j=0;j<24;j++)
            {
                int k=Slot*103+j;
                float t=Mathf.Repeat(Seed(k)+time*(1.22f+.87f*Seed(k+51)),1);
                var dir=Dir(Seed(k+24)*Turn+1.83f*t);
                var p=palm+dir*((1-t*t)*(34+Seed(k+88)*79)*clearance);
                float a=Bell(t)*open;
                ink.Grain(p,2+3*Seed(k+124),j%3==0?key:0xfff7d0,a);
                if(j%3==1)ink.Line(p,p+(dir-Vector2.Perpendicular(dir))*(8+15*t),1.8f,key,a);
            }
            for(int j=0;j<2;j++)
            {
                float r=(21+13*j)*open;
                ink.Arc(palm,r,r*.93f,j*Mathf.PI+time*7,3.9f,2.6f,key,.91f*open);
            }
            if(Reprise)ink.Gleam(palm+new Vector2(-23,17)*clearance,33,.77f,0xc283ff,open);
        }

        // Fire bends upward and splits along the spine. Frost keeps a tighter path and sheds
        // cut slivers of ice. Do not stretch a bead or a single constant-width ray to the target.
        Vector2 Path(float t)
        {
            var offset=bend;
            offset.y+=earlyLift*(1-t)*(1-t);
            return Vector2.Lerp(origin,target,t)+offset*Bell(t);
        }
        void Bolt(TravelInk ink)
        {
            bool frost=Effect==WorldArt.Frost;
            // A leading Repeat has no element to copy. Its pulse must not promise a fire combo.
            bool voice=Effect==WorldArt.Repeat;
            int hot=voice?0xffedff:frost?0xe4ffff:0xffefa0;
            int mid=voice?0xe493ff:frost?0x55dcff:0xff8b19;
            int rim=voice?0x783cff:frost?0x365eff:0xf52d35;
            float launch=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.33f,.74f,action))*
                Mathf.InverseLerp(.026f,-.024f,beat.Arrival);
            if(launch<=0)return;
            float d=flight;
            var head=Path(d);
            var axis=(Path(Mathf.Min(1,d+.02f))-Path(Mathf.Max(0,d-.02f))).normalized;
            if(axis.sqrMagnitude<.5f)axis=Vector2.right;
            var normal=Vector2.Perpendicular(axis);
            float grow=launch*(1-.47f*Mathf.InverseLerp(.88f,1,d))*Mathf.Sqrt(weight)*
                Mathf.Lerp(clearance,1,Mathf.Clamp01(d*5));
            float span=Mathf.Max(1,(origin-target).magnitude);
            float trail=Mathf.Min(.68f,387/span)*Mathf.Sqrt(weight);
            float back=Mathf.Max(0,d-trail);
            float fade=launch*Mathf.InverseLerp(1,.87f,d)*weight;
            if(d>.001f&&fade>.001f)
            {
                // Ribbon, two hot filaments and loose strands in the wake of the head.
                int strands=Reprise?8:7;
                for(int j=0;j<strands;j++)
                {
                    const int steps=26;
                    float offset=Seed(24*j+Slot)*Turn+time*(j%2==0?10:-9);
                    float w=j==0?38:j==1?18:j==2?6:j==3?2.6f:1.9f;
                    int key=j==0?rim:j==1?mid:j==2?hot:j==3?0xfffff3:j==7?0xd59bff:j%2==0?mid:hot;
                    for(int i=0;i<=steps;i++)
                    {
                        float u=i/(float)steps,t=Mathf.Lerp(back,d,u);
                        float twist=j<4?0:(j-3)*9*Bell(u)*Mathf.Sin(8*u+offset);
                        float flame=frost||voice?0:Bell(u)*(9*Mathf.Sin(9*u+time*14)+4*Mathf.Sin(23*u-time*19));
                        float breadth=frost?.75f:.95f+.19f*Mathf.Sin(19*u-time*16);
                        float width=w*breadth*(.065f+.935f*u);
                        var p=Path(t)+normal*(twist+flame);
                        var tangent=Path(Mathf.Min(1,t+.01f))-Path(Mathf.Max(0,t-.01f));
                        ink.Knot(i==0,p,tangent,width,key,fade*(j==0?.74f:j>=4?.8f:1.24f)*Mathf.Sqrt(u));
                    }
                }
                for(int i=0;i<78;i++)
                {
                    int k=i+Slot*97;
                    float at=Seed(k+19);
                    float age=(d-at)/(.21f+.55f*Seed(k+234));
                    if(age<=0||age>=1)continue;
                    float drift=2*Seed(k+474)-1;
                    var velocity=normal*(drift*94)-axis*(22+Seed(k+492)*95);
                    var p=Path(at)+velocity*Ease(age)+Vector2.up*((frost?-65:73)*age*age);
                    float a=Bell(age)*fade;
                    float size=1.3f+4*Seed(k+862);
                    if(frost&&i%4==1)
                        ink.Shard(p,Dir(age*6+k)*(size*2.6f),size*.81f,hot,0x559cff,a);
                    else
                    {
                        if(i%4==0)ink.Light(p,14,11,mid,.5f*a);
                        ink.Grain(p,size,i%3==0?hot:mid,a);
                        if(i%3==1)ink.Line(p,p-velocity*.24f,2.1f,hot,a,.19f);
                    }
                }
            }
            ink.Light(head,99*grow,79*grow,rim,.7f*grow);
            ink.Light(head,64*grow,54*grow,mid,.9f*grow);
            if(voice)
            {
                float a=Mathf.Atan2(axis.y,axis.x);
                for(int j=0;j<3;j++)
                {
                    float r=(18+11*j)*grow;
                    ink.Arc(head-axis*(j*15*grow),r,r,a-1.54f,3.08f,4.5f,hot,grow);
                    ink.Arc(head-axis*(j*15*grow),r,r,a+1.57f,3.08f,3.5f,mid,grow);
                }
                ink.Gleam(head,29*grow,a+.41f,mid,grow);
            }
            else if(frost)Snowflake(ink,head,grow);
            else Feather(ink,head,axis,normal,grow);
        }
        // Contact is a surface reaction only. Damage, camera-independent enemy recoil
        // and the finishing sound wait for the authoritative result.
        void Contact(TravelInk ink)
        {
            float t=Mathf.InverseLerp(-.036f,.177f,beat.Arrival);
            bool ice=Effect==WorldArt.Frost;
            bool nova=Effect==WorldArt.Nova;
            var axis=target-(nova?origin:Path(.91f));
            float bearing=Mathf.Atan2(axis.y,axis.x);
            float force=beat.Contact*weight;
            float size=(nova?1.19f:.87f)*Mathf.Sqrt(weight);
            int tint=ice?0x56d7ff:Effect==WorldArt.Repeat?0xcc84ff:nova?0xff6a2e:0xffaa30;
            ink.Light(target,144*size,91*size,tint,force*.82f);
            ink.Gleam(target,(39+64*t)*size,bearing+.15f,tint,force);
            for(int j=0;j<3;j++)
            {
                float r=(23+Ease(t)*(56+11*j))*size;
                float a=bearing-1.7f+j*Turn/3+t*.6f;
                ink.Arc(target,r,r*.81f,a,1.46f,7,tint,force);
                ink.Arc(target,r,r*.81f,a,1.18f,2.5f,0xfffeed,force);
            }
            for(int i=0;i<23;i++)
            {
                float a=bearing+(Seed(i+Slot*97)-.5f)*4.1f;
                var u=Dir(a);
                float length=(27+Seed(i+512)*117)*size;
                var p=target+u*(length*Ease(t))+Vector2.down*(32*t*t);
                if(ice&&i%2==0)ink.Shard(p,Dir(a+3*t)*12,4,0xe6feff,0x5795ff,force);
                else
                {
                    ink.Line(p-u*(length*.46f*(1-t)),p,3.7f,tint,force,.74f);
                    ink.Grain(p,2.5f+3*Seed(i+103),0xfffadc,force);
                }
            }
        }
        void Feather(TravelInk ink,Vector2 p,Vector2 u,Vector2 v,float size)
        {
            u*=size;v*=size;
            var tip=p+u*43+v*13;
            var root=p-u*64-v*13;
            ink.Curve(root,p+v*22,tip,35*size,0xfa3021,.91f*size);
            for(int j=0;j<18;j++)
            {
                float t=(j+Seed(j)*.7f)/18;
                float side=j%2==0?1:-1;
                var start=Vector2.Lerp(tip,root,.055f+.83f*t)+v*(7*Bell(t));
                float wind=6*Mathf.Sin(time*24-j*.81f);
                float length=(23+63*t)*(.67f+.73f*Seed(j+51));
                float width=(12+18*Bell(t)+wind)*(.64f+.52f*Seed(j+99));
                var bend=start-u*(length*.29f)+v*(side*width);
                var end=start-u*length+v*(side*width*.52f+24*t+wind);
                ink.Curve(start,bend,end,(9+5*Seed(j+823))*size,j%2==1?0xff5c26:0xff9813,size*.9f);
                if(j%3!=1)
                    ink.Curve(start,bend,end,(1.8f+2*Seed(j+88))*size,j%3==0?0xffdf54:0xfffba0,size);
                ink.Grain(end,3.1f*size,0xffc145,size*.82f);
            }
            ink.Curve(root-u*22,p+v*23,tip,7*size,0xffce4b,size);
            ink.Curve(root-u*22,p+v*23,tip,3*size,0xffffe3,size);
            ink.Gleam(p+u*22+v*12,29*size,.31f,0xffc54d,size);
        }
        void Snowflake(TravelInk ink,Vector2 p,float size)
        {
            for(int i=0;i<6;i++)
            {
                var u=Dir(time*3.2f+Turn*i/6)*size;
                var v=Vector2.Perpendicular(u);
                ink.Shard(p+u*21,u*25,7*size,0xeaffff,0x389fff,size);
                for(int j=-1;j<=1;j+=2)
                {
                    var a=p+u*23;
                    ink.Line(a-u*4,a+u*9+v*(12*j),3.3f*size,0xefffff,size,.26f);
                }
                ink.Grain(p+u*48,size*3,0x98ecff,size);
            }
            ink.Gleam(p,28*size,time*.73f,0x7ee9ff,size);
        }
        void Shield(TravelInk ink)
        {
            float t=Mathf.InverseLerp(.36f,.83f,action);
            if(t<=0)return;
            float r=(119+14*Bell(t))*Ease(t)*scale;
            var c=foot+Vector2.up*(112*scale);
            var shoulder=Vector2.Lerp(palm,c+Vector2.right*((left?-1:1)*r),t);
            ink.Curve(palm,shoulder+Vector2.up*43,shoulder,5,0xffe597,Bell(t));
            ink.Gleam(shoulder,38,0,0xffdc5d,Bell(t));
            ink.Light(c,1.33f*r,1.28f*r,0xffbc47,t*.39f);
            // A shallow ground reflection and moving crescents on the outside of the body.
            ink.Arc(foot,r,r*.27f,0,Turn,4,0xffda68,.83f*t,36);
            for(int j=0;j<3;j++)
            {
                float angle=j*Turn/3-time*.93f;
                ink.Arc(c,r*.99f,r,angle,1.91f,26,0xffad17,t*.68f);
                ink.Arc(c,r*.99f,r,angle,1.91f,4,0xffe78a,t);
                ink.Arc(c,r*.91f,r*.91f,-angle,1.45f,2,0xfff3b5,t);
                ink.Gleam(c+Dir(angle)*r,17+9*Bell(t),angle,0xffab33,t);
            }
            for(int i=0;i<33;i++)
            {
                float a=Seed(i+22)*Turn;
                float d=Mathf.Repeat(Seed(i+61)+time*.8f,1);
                var pos=c+Dir(a)*r*(1.19f-.31f*d);
                ink.Grain(pos,1.9f+2.8f*Seed(i+16),0xfff7be,Bell(d)*t);
            }
        }
        void Spring(TravelInk ink)
        {
            float t=Mathf.InverseLerp(.44f,1,action);
            float after=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.53f,.92f,t))*Mathf.InverseLerp(.67f,.31f,beat.ReleaseAge);
            if(after>0)
            {
                for(int j=0;j<Allies.Length;j++)
                    if(Allies[j] is Vector2 ally)
                        ink.Light(ally+Vector2.down*72,87,49,0x68ffc2,.21f*after);
            }
            if(t<=0||t>=1)return;
            int color=Reprise?0xdcb1ff:0x67ffc6;
            for(int j=0;j<Allies.Length;j++)
            {
                if(!(Allies[j] is Vector2 goal))continue;
                var control=(palm+goal)*.5f+new Vector2((j%2==0?-1:1)*85,214+Slot*31);
                float reach=Mathf.SmoothStep(0,1,t*1.32f);
                float a=Bell(t);
                for(int i=0;i<3;i++)
                {
                    var bend=control+Dir(time*6+j*2+i*Turn/3)*38;
                    var mid=Vector2.Lerp(palm,bend,reach);
                    var end=Vector2.Lerp(mid,Vector2.Lerp(bend,goal,reach),reach);
                    ink.Curve(palm,mid,end,14,color,a*.46f,19);
                    ink.Curve(palm,mid,end,2.8f,i==0?0xfffee0:color,a,19);
                    for(int f=0;f<10;f++)
                    {
                        float u=Mathf.Repeat(Seed(70*j+i*10+f)+time*1.16f,1);
                        var grain=Vector2.Lerp(Vector2.Lerp(palm,mid,u),Vector2.Lerp(mid,end,u),u);
                        var p=grain+Dir(f*21+time*.9f)*(17*Bell(u));
                        if(f==1)ink.Gleam(p,16,1.27f,color,Bell(u)*a);
                        else ink.Grain(p,2+3*Seed(f+i),0xe2fff2,Bell(u)*a);
                    }
                }
                ink.Light(goal,128,136,color,t*a*.71f);
                for(int i=0;i<2;i++)
                    ink.Arc(goal,93,79,i*Mathf.PI+t*5,2.4f,4,0x9dffce,a*t);
            }
        }
        internal static Vector2 SolarPath(Vector2 start,Vector2 end,float t,bool crowded)
        {
            float arc=Mathf.Clamp(292-Mathf.Max(start.y,end.y),0,63);
            float lift=crowded?t*t*(1-t)*5.5f:4*t*(1-t);
            return Vector2.Lerp(start,end,t*(.54f+.46f*t))+Vector2.up*(arc*lift);
        }
        void Sun(TravelInk ink)
        {
            if(orbScale<=.001f)return;
            float r=orbScale*96;
            if(flight<.19f)
            {
                float bond=Mathf.InverseLerp(.19f,0,flight)*Mathf.InverseLerp(.24f,.48f,action);
                var mid=(palm+orb)*.5f;
                for(int j=-1;j<=1;j++)
                {
                    var control=mid+new Vector2(33*j,9*j);
                    var end=orb-new Vector2(21*j,.36f*r);
                    ink.Curve(palm,control,end,10,0xff7828,bond*.6f);
                    ink.Curve(palm,control,end,2.5f,0xffe7a0,bond*.92f);
                }
            }
            if(flight>0&&flight<1)
            {
                var behind=(SolarPath(origin,target,flight-.01f,crowded)-SolarPath(origin,target,flight+.01f,crowded)).normalized;
                var across=Vector2.Perpendicular(behind);
                float length=Mathf.Min(315*flight,(orb-target).magnitude+42);
                float intensity=Bell(flight)*weight;
                for(int j=0;j<17;j++)
                {
                    float w=2*Seed(612+j)-1;
                    var start=orb+across*(w*r*.83f);
                    var trail=behind*(length*(.51f+.58f*Seed(j+218)));
                    var bend=start+trail*.53f+across*(w*31+Mathf.Cos(time*22+j)*14);
                    var end=start+trail+across*(w*42+24*Mathf.Sin(j+12*time));
                    ink.Curve(start,bend,end,24,0xfc4917,intensity*.56f);
                    ink.Curve(start,bend,end,2.1f+Seed(j)*4,j%2==1?0xffdf69:0xff9125,intensity*.85f);
                }
            }
            // A miniature eclipse. Break the burning rim into filaments of different periods.
            float core=r*.54f;
            ink.Light(orb,core*1.8f,core*1.8f,0xff5924,.9f);
            for(int k=0;k<3;k++)
            {
                int tone=k==0?0xff4113:k==1?0xffad1b:0xfff4b6;
                for(int j=0;j<=60;j++)
                {
                    float a=j*Turn/60;
                    float wind=Mathf.Sin(5*a+time*11)+.59f*Mathf.Cos(11*a-time*16)+.31f*Mathf.Sin(17*a-time*7);
                    float w=k==0?25+5*wind:k==1?11+3*wind:3.8f+wind;
                    var dir=Dir(a);
                    ink.Knot(j==0,orb+dir*(core+orbScale*wind*(3-k)),Vector2.Perpendicular(dir),
                        w*orbScale,tone,.89f+.077f*wind);
                }
            }
            ink.Disc(orb,core*.94f,0x210d37,0x89223d,.96f);
            ink.Arc(orb,core,core,time*5,4.7f,5*orbScale,0xffed8c,.93f,36);
            ink.Gleam(orb+Dir(time*5+2.4f)*core,56*orbScale,.14f,0xffbd29,.94f);
            for(int j=0;j<3;j++)
            {
                float a=j*Turn/3+time*1.69f;
                ink.Arc(orb,r,r,a,2.1f,27*orbScale,0xff5219,.84f);
                ink.Arc(orb,r,r,a,1.83f,4.6f*orbScale,0xffed9b,.98f);
                ink.Arc(orb,r*1.29f,r*1.29f,-a,1.56f,2.2f*orbScale,0xffb639,.83f);
            }
            for(int i=0;i<60;i++)
            {
                float d=Mathf.Repeat(Seed(27+i)+time*(.98f+.83f*Seed(i+151)),1);
                float angle=Turn*Seed(i)+time*.83f+d*.21f;
                var u=Dir(angle)*r;
                var pos=orb+u*(.83f+d*(.63f+Seed(i+18)*.8f));
                float power=Bell(d)*orbScale;
                if(i%4==0)
                {
                    ink.Curve(orb+u*.79f,pos+Vector2.Perpendicular(u)*.52f,orb+Dir(angle+.32f)*r,
                        7,0xff7624,.84f*power);
                    ink.Line(orb+u*.76f,pos,2.8f,0xffd677,power);
                }
                ink.Grain(pos,2+Seed(i+27)*4,i%3==0?0xff8c31:0xfff5a8,power);
            }
            ink.Gleam(orb+Dir(-time*2)*r,49*orbScale,.08f,0xffc459,orbScale);
        }
    }
}
