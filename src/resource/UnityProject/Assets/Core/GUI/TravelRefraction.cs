#nullable enable
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;

namespace Aura.Core.Presentation
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TravelRefraction:MaskableGraphic
    {
        float phase,travel,brightness;
        Vector2 hand,mirror,spark,head;
        internal void Sample(float t,Vector2 origin,Vector2 touch,Vector2 center,Vector2 tip,float progress,float glint)
        {
            if(phase>=1&&t>=1)return;
            phase=t;hand=origin;spark=touch;mirror=center;head=tip;travel=progress;brightness=glint;
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            float p=phase;
            if(p>=1||p<=0)return;
            var ink=new TravelInk(vh);
            float t=Mathf.InverseLerp(.28f,.94f,p);
            float alpha=Bell(t);
            float outflow=Mathf.InverseLerp(1,.71f,p);
            var flare=p<.41f?spark:head;
            Reflected(ink,flare,alpha);
            Beam(ink,hand,spark,Mathf.InverseLerp(.48f,.3f,p),false);
            if(travel>0)Beam(ink,mirror,head,outflow,true);

            float r=24+Ease(t)*232;
            for(int j=0;j<3;j++)
            {
                float a=Turn*j/3+Ease(t)*1.2f;
                ink.Arc(mirror,r,r,a,1.98f,12,0xffad37,.43f*alpha);
                ink.Arc(mirror,r,r,a,1.98f,2.9f,0xffefb4,alpha);
                ink.Arc(mirror,r*.91f,r*.91f,-a,1.36f,1.8f,0xe9fcff,alpha);
            }
            for(int j=0;j<111;j++)
            {
                float d=(t-Seed(j+147)*.23f)/(.48f+Seed(j+97)*.29f);
                if(d<=0||d>=1)continue;
                var u=Dir(Turn*Seed(j*7)+d*.72f);
                var pos=mirror+u*(32+Ease(d)*(89+Seed(j+256)*219));
                float a=Bell(d);
                var tail=pos-(u*.82f+Vector2.Perpendicular(u)*.42f)*(32-24*d);
                if(j%3==0)ink.Line(tail,pos,2.4f,0xffc96f,a,.76f);
                if(j%9==0)ink.Shard(pos,u*8,3*Mathf.Sin(j+d*5),0xfff4c7,0xffac29,a);
                else ink.Grain(pos,2+Seed(801+j)*4,j%4==2?0xddfaff:0xffe397,a);
            }
            float intensity=(.83f+.17f*Mathf.Cos(p*37))*brightness;
            ink.Light(flare,98,66,0xffb731,intensity);
            ink.Gleam(flare,61,.08f,0xffdf73,intensity);
            ink.Gleam(flare,27,.87f,0xffe8ab,intensity);
            if(travel>=1)
            {
                float d=Mathf.InverseLerp(.76f,1,p);
                ink.Arc(head,117*Ease(d),106*Ease(d),d*4,Turn,3.2f,0xffe8ae,Bell(d),37);
            }
        }
        // Mirror the elevated source below the ice horizon. Short horizontal highlights
        // break at different depths as the glint travels from the palm to the pass.
        void Reflected(TravelInk ink,Vector2 flare,float burst)
        {
            const float horizon=-46;
            float alpha=brightness*Mathf.InverseLerp(.08f,.27f,phase);
            if(alpha<=0)return;
            var foot=new Vector2(mirror.x,horizon-39);
            var point=new Vector2(flare.x,horizon-Mathf.Abs(flare.y-horizon)*.76f);
            ink.Light(foot,303,69,0xffae47,burst*.41f);
            ink.Light(foot+Vector2.down*91,108,226,0xffcd67,burst*.39f);
            ink.Light(point,66,134,0xffbc4a,alpha*.51f);
            float passage=Bell(travel)*alpha;
            for(int i=0;i<65;i++)
            {
                float tween=Seed(i+341);
                float z=Seed(i+556);
                var d=new Vector2((Seed(i+17)-.5f)*(97+98*z),211*(z-.5f));
                var p=point+d;
                if(i%3==0)p.x=Mathf.Lerp(point.x,mirror.x,tween)+d.x;
                float exposure=i%3==0?passage:alpha;
                float intensity=exposure*Bell(z)*(.58f+.38f*Mathf.Cos(phase*42+i));
                float width=11+Seed(i+101)*49;
                int hue=i%4==0?0xffefa6:0xffb14c;
                ink.Line(p-Vector2.right*width,p+Vector2.right*width,1.6f+2.7f*z,hue,intensity);
            }
        }
        void Beam(TravelInk ink,Vector2 origin,Vector2 tip,float alpha,bool far)
        {
            var delta=tip-origin;
            if(delta.sqrMagnitude<5||alpha<=0)return;
            var normal=Vector2.Perpendicular(delta.normalized);
            var mid=(origin+tip)*.5f;
            float rise=far?Bell(travel):1;
            ink.Line(origin,tip,43,0xff9736,.53f*alpha);
            ink.Curve(origin,mid,tip,15,0xffbe38,.94f*alpha);
            ink.Curve(origin,mid,tip,4,0xfffadb,alpha);
            for(int k=0;k<4;k++)
            {
                var bend=mid+normal*((17+35*rise)*Mathf.Sin(phase*23+1.6f*k));
                ink.Curve(origin,bend,tip,2.2f,k==1?0xc5efff:0xffe494,alpha*.89f,23);
            }
            for(int i=0;i<(far?66:24);i++)
            {
                float t=Mathf.Repeat(phase*(2.74f+Seed(i))+Seed(i+65),1);
                var p=Vector2.Lerp(origin,tip,t)+normal*((Seed(i+182)-.5f)*(22+41*rise)*Bell(t));
                if(i%9==0)ink.Gleam(p,19,.19f,0xffc84f,alpha*Bell(t));
                else ink.Grain(p,2+Seed(i+586)*4,i%3==0?0xffdb71:0xfffde0,alpha*Bell(t));
            }
        }
    }
}
