using System;
using System.IO;
using Aura.Core.Api.Records;
using Aura.Core.Records;
using Aura.Core.Replay.LegacyV17.Native;
using UnityEngine;

namespace Aura.Core.Replay;

// Witch 25641160 LineUI.SetEndPos. The sanitized native points follow the same equal-arc-length placement.
internal sealed class ReplayAim
{
    private readonly Canvas canvas;
    private readonly AimPoint[] points;
    private RectTransform? root;
    private AimPoint? last;
    private float[] lengths=Array.Empty<float>();
    internal ReplayAim(Canvas canvas,AimPoint[] points){this.canvas=canvas;this.points=points;}
    internal void At(ReplayFrame picture,ReplaySegment span)
    {
        int low=0,high=points.Length;
        while(low<high)
        {
            int mid=(low+high)/2;
            if(points[mid].Time<=picture.PresentationMilliseconds)low=mid+1;else high=mid;
        }
        while(low>0&&points[low-1].Sequence>picture.Sequence)low--;
        var point=low==0?null:points[low-1];
        if(point==null||point.Sequence<span.FirstSequence||!point.Visible)
        {if(root!=null)root.gameObject.SetActive(false);last=null;return;}
        if(point==last)return;
        if(root==null)
        {
            var prefab=V17NativeResources.Load<GameObject>("UI/LineUI",true)??throw new InvalidDataException("缺少原生选敌线预制体。");
            var view=ReplayNativePrefabInstanceV17.Clone(prefab,canvas.transform,"ReplayAim");
            root=(RectTransform)view.transform;
            if(root.childCount<2)throw new InvalidDataException("选敌线节点不完整。");
        }
        root.gameObject.SetActive(true);root.SetAsLastSibling();
        var size=((RectTransform)canvas.transform).rect.size;
        var a=new Vector2(point.StartX*size.x,point.StartY*size.y);
        var b=new Vector2(point.EndX*size.x,point.EndY*size.y);
        var control=new Vector2(a.x,(a.y+b.y)*.5f);
        Vector2 Curve(float t)=>(1-t)*(1-t)*a+2*t*(1-t)*control+t*t*b;
        int samples=Math.Max(1,Math.Min(512,point.Samples));
        if(lengths.Length!=samples+1)lengths=new float[samples+1];
        var previous=a;
        for(int i=1;i<=samples;i++)
        {
            var next=Curve((float)i/samples);
            lengths[i]=lengths[i-1]+Vector2.Distance(previous,next);previous=next;
        }
        int segment=1;
        for(int i=0;i<root.childCount;i++)
        {
            float distance=lengths[samples]*i/(root.childCount-1);
            while(segment<samples&&lengths[segment]<distance)segment++;
            float fraction=Mathf.InverseLerp(lengths[segment-1],lengths[segment],distance);
            float t=(segment-1+fraction)/samples;
            var direction=(1-t)*(control-a)+t*(b-control);
            var node=root.GetChild(i);
            node.localPosition=Curve(t);
            node.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(direction.y,direction.x)*Mathf.Rad2Deg-90);
        }
        last=point;
    }
}
