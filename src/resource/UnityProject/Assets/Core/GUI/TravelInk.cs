#nullable enable
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // All lengths are in stage units. Each layer shares the canvas white texture. In particular,
    // keep the hue in zero-alpha vertices so that soft edges never interpolate through black.
    internal readonly struct TravelInk
    {
        readonly VertexHelper mesh;
        internal TravelInk(VertexHelper vh) { mesh=vh; }
        internal const float Turn=2*Mathf.PI;
        internal static Vector2 Dir(float angle)=>new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
        internal static float Seed(int i)
        {
            // Stable for a given seat and particle, even on a late join or a scrub in the editor.
            unchecked
            {
                uint n=(uint)i+0x9e3779b9u;
                n=(n^(n>>16))*0x7feb352du;
                n=(n^(n>>15))*0x846ca68bu;
                return ((n^(n>>16))&65535)/65536f;
            }
        }
        internal static float Bell(float t)=>Mathf.Sin(Mathf.PI*Mathf.Clamp01(t));
        internal static float Ease(float t)=>1-(1-t)*(1-t);
        static Color32 Tint(int rgb,float strength)
        {
            var c=SceneFrame.Tint(rgb);
            c.a=(byte)(255*Mathf.Clamp01(strength));
            return c;
        }
        void V(Vector2 point,Color32 c)=>mesh.AddVert(point,c,Vector2.zero);
        internal void Wash(Vector2 a,Vector2 b,Vector2 c,Vector2 d,int rgb,float start,float end)
        {
            if(start<.004f&&end<.004f)return;
            int n=mesh.currentVertCount;
            var top=Tint(rgb,start);var bottom=Tint(rgb,end);
            V(a,top);V(b,top);V(c,bottom);V(d,bottom);
            Pair(n,2);
        }
        void Pair(int n,int stride)
        {
            mesh.AddTriangle(n,n+1,n+stride);
            mesh.AddTriangle(n+1,n+stride+1,n+stride);
        }

        // An unbroken strip with an interpolated spine and feathered edges. Each point supplies
        // a tangent, so sharp changes in width don't open up little gaps between segments.
        internal void Knot(bool first,Vector2 p,Vector2 tangent,float radius,int rgb,float strength)
        {
            int n=mesh.currentVertCount;
            var v=Vector2.Perpendicular(tangent.normalized)*radius;
            var clear=Tint(rgb,0);
            V(p-v,clear);V(p,Tint(rgb,strength));V(p+v,clear);
            if(first)return;
            Pair(n-3,3);Pair(n-2,3);
        }
        internal void Line(Vector2 a,Vector2 b,float width,int rgb,float alpha,float peak=.54f)
        {
            if(alpha<.006f||width<=0)return;
            var u=b-a;
            Knot(true,a,u,0,rgb,0);
            Knot(false,a+u*peak,u,width,rgb,alpha);
            Knot(false,b,u,0,rgb,0);
        }
        internal void Curve(Vector2 a,Vector2 bend,Vector2 b,float width,int rgb,float alpha,int steps=12)
        {
            if(alpha<.006f||width<=0)return;
            for(int i=0;i<=steps;i++)
            {
                float t=i/(float)steps;
                var s=Vector2.LerpUnclamped(a,bend,t);
                var e=Vector2.LerpUnclamped(bend,b,t);
                float w=Bell(t);
                Knot(i==0,Vector2.LerpUnclamped(s,e,t),e-s,width*w,rgb,alpha*(.3f+.7f*w));
            }
        }
        internal void Arc(Vector2 center,float rx,float ry,float angle,float span,float width,int rgb,float alpha,int steps=18)
        {
            if(alpha<.006f||rx<=0||ry<=0)return;
            for(int i=0;i<=steps;i++)
            {
                float t=i/(float)steps;
                var d=Dir(angle+span*t);
                float w=Mathf.Sqrt(Mathf.Max(0,Bell(t)));
                Knot(i==0,center+new Vector2(d.x*rx,d.y*ry),new Vector2(-d.y*rx,d.x*ry),
                    width*(.32f+.68f*w),rgb,alpha*w);
            }
        }
        internal void Disc(Vector2 p,float radius,int center,int edge,float strength)
        {
            int start=mesh.currentVertCount;
            V(p,Tint(center,strength));
            var rim=Tint(edge,strength);
            for(int j=0;j<=36;j++)
            {
                V(p+Dir(j*Turn/36)*radius,rim);
                if(j>0)mesh.AddTriangle(start,start+j,start+j+1);
            }
        }
        // Hot center, shoulder and a soft falloff. Small grains use a single six-sided fan.
        internal void Light(Vector2 c,float x,float y,int tone,float alpha)
        {
            if(alpha<.006f||x<=0||y<=0)return;
            int start=mesh.currentVertCount;
            V(c,Tint(tone,alpha));
            var dim=Tint(tone,.38f*alpha);
            var clear=Tint(tone,0);
            int sides=Mathf.Max(x,y)>56?16:9;
            for(int i=0;i<=sides;i++)
            {
                var d=Dir(Turn*i/sides);
                var v=new Vector2(d.x*x,d.y*y);
                V(c+v*.38f,dim);V(c+v,clear);
                if(i==0)continue;
                int n=start+2*i-1;
                mesh.AddTriangle(start,n,n+2);Pair(n,2);
            }
        }
        internal void Grain(Vector2 p,float size,int tone,float alpha)
        {
            if(alpha<.006f||size<=0)return;
            int start=mesh.currentVertCount;
            var clear=Tint(tone,0);
            V(p,Tint(tone,alpha));
            float r=.8660254f*size;
            V(p+new Vector2(size,0),clear);V(p+new Vector2(.5f*size,r),clear);
            V(p+new Vector2(-.5f*size,r),clear);V(p+new Vector2(-size,0),clear);
            V(p+new Vector2(-.5f*size,-r),clear);V(p+new Vector2(.5f*size,-r),clear);
            for(int j=1;j<=6;j++)mesh.AddTriangle(start,start+j,start+(j==6?1:j+1));
        }
        internal void Gleam(Vector2 p,float r,float angle,int tint,float strength)
        {
            if(strength<.006f)return;
            var x=Dir(angle)*r;
            var y=Vector2.Perpendicular(x)*.63f;
            Light(p,r*.81f,r*.72f,tint,strength*.66f);
            Line(p-x,p+x,1.1f+.055f*r,0xfffcee,strength,.5f);
            Line(p-y,p+y,1.3f+.054f*r,0xffffff,strength,.5f);
            Grain(p,r*.18f+1,0xffffff,strength);
        }
        // A rotating beveled shard or a folded petal. Flip the lit face as it tumbles.
        internal void Shard(Vector2 p,Vector2 axis,float width,int bright,int dark,float strength)
        {
            if(strength<.006f)return;
            int n=mesh.currentVertCount;
            var cross=Vector2.Perpendicular(axis.normalized)*width;
            var spine=p+axis*.11f+cross*.12f;
            V(p-axis,Tint(dark,strength*.24f));
            V(p+cross+axis*.27f,Tint(bright,strength*.82f));
            V(p+axis,Tint(0xffffff,strength));V(spine,Tint(bright,strength));
            mesh.AddTriangle(n,n+1,n+3);mesh.AddTriangle(n+1,n+2,n+3);
            V(p-cross*.74f-axis*.16f,Tint(dark,strength*.55f));
            V(spine,Tint(dark,strength*.95f));
            mesh.AddTriangle(n+2,n+4,n+5);mesh.AddTriangle(n+4,n,n+5);
            Line(p+axis,p-axis,1.05f,0xffffff,.73f*strength);
        }
    }
}
