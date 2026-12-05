using System;
using System.Collections.Generic;
using UnityEngine;
using Aura.Core.Api.Records;

namespace Aura.Core.Records;

internal static class NativeVisualClip
{
    private struct Vertex
    {
        internal Vector3 Local;internal Vector4 Clip;internal Vector2 Uv,Uv2;internal Color Color;
        internal static Vertex Mix(Vertex a,Vertex b,float f)=>new(){Local=Vector3.LerpUnclamped(a.Local,b.Local,f),
            Clip=Vector4.LerpUnclamped(a.Clip,b.Clip,f),Uv=Vector2.LerpUnclamped(a.Uv,b.Uv,f),Uv2=Vector2.LerpUnclamped(a.Uv2,b.Uv2,f),
            Color=UnityEngine.Color.LerpUnclamped(a.Color,b.Color,f)};
    }
    internal static RecordedVisualGeometry? Apply(RecordedVisualGeometry source,Matrix4x4 matrix,Rect rect)
    {
        int count=source.Positions.Count/3;if(count<3||source.Uv.Count!=count*2)return null;
        var original=new Vertex[count];bool second=source.Uv2.Count==2*count;
        for(int i=0;i<count;i++)
        {
            var position=new Vector3(source.Positions[3*i],source.Positions[3*i+1],source.Positions[3*i+2]);
            uint color=source.Colors.Count==count?source.Colors[i]:uint.MaxValue;
            original[i]=new Vertex{Local=position,Clip=matrix*new Vector4(position.x,position.y,position.z,1),
                Uv=new Vector2(source.Uv[2*i],source.Uv[2*i+1]),Uv2=second?new Vector2(source.Uv2[2*i],source.Uv2[2*i+1]):Vector2.zero,
                Color=new Color32((byte)(color>>24),(byte)(color>>16),(byte)(color>>8),(byte)color)};
        }
        var positions=new List<float>();var uv=new List<float>();var uv2=new List<float>();var colors=new List<uint>();var indices=new List<int>();
        float left=2*rect.xMin-1,right=2*rect.xMax-1,bottom=2*rect.yMin-1,top=2*rect.yMax-1;
        float Side(Vertex v,int plane)=>plane switch{0=>v.Clip.x-left*v.Clip.w,1=>right*v.Clip.w-v.Clip.x,2=>v.Clip.y-bottom*v.Clip.w,
            3=>top*v.Clip.w-v.Clip.y,4=>v.Clip.z+v.Clip.w,_=>v.Clip.w-v.Clip.z};
        int Add(Vertex v){int ix=positions.Count/3;positions.Add(v.Local.x);positions.Add(v.Local.y);positions.Add(v.Local.z);
            uv.Add(v.Uv.x);uv.Add(v.Uv.y);if(second){uv2.Add(v.Uv2.x);uv2.Add(v.Uv2.y);}
            Color32 c=v.Color;colors.Add((uint)c.r<<24|(uint)c.g<<16|(uint)c.b<<8|c.a);return ix;}
        var one=new List<Vertex>(10);var two=new List<Vertex>(10);
        for(int i=0;i+2<source.Triangles.Count;i+=3)
        {
            var a=original[source.Triangles[i]];var b=original[source.Triangles[i+1]];var c=original[source.Triangles[i+2]];
            if(a.Color.a<=0&&b.Color.a<=0&&c.Color.a<=0)continue;
            one.Clear();one.Add(a);one.Add(b);one.Add(c);
            for(int plane=0;plane<6&&one.Count>=3;plane++)
            {
                two.Clear();var previous=one[one.Count-1];float prev=Side(previous,plane);
                foreach(var v in one){float next=Side(v,plane);if((prev>=0)!=(next>=0))two.Add(Vertex.Mix(previous,v,prev/(prev-next)));
                    if(next>=0)two.Add(v);previous=v;prev=next;}
                (one,two)=(two,one);
            }
            if(one.Count<3)continue;
            for(int k=1;k+1<one.Count;k++)
            {
                var va=one[0];var vb=one[k];var vc=one[k+1];
                if(va.Clip.w<=0||vb.Clip.w<=0||vc.Clip.w<=0)continue;
                float ax=va.Clip.x/va.Clip.w,ay=va.Clip.y/va.Clip.w;
                if(Math.Abs((vb.Clip.x/vb.Clip.w-ax)*(vc.Clip.y/vc.Clip.w-ay)-(vb.Clip.y/vb.Clip.w-ay)*(vc.Clip.x/vc.Clip.w-ax))<1e-10)continue;
                indices.Add(Add(va));indices.Add(Add(vb));indices.Add(Add(vc));
            }
        }
        return indices.Count==0?null:new RecordedVisualGeometry{Positions=positions.AsReadOnly(),Uv=uv.AsReadOnly(),Uv2=uv2.AsReadOnly(),
            Colors=colors.AsReadOnly(),Triangles=indices.AsReadOnly()};
    }
}
