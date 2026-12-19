using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation;

/// <summary>A continuous, top-left-indexed pointer gesture. Camera movement is never a pixel gesture.</summary>
internal sealed class PixelStroke
{
    private readonly HashSet<int> points=new();
    private int previous=-1,start=-1;
    internal bool Started=>start>=0;
    internal void Clear(){points.Clear();start=previous=-1;}
    internal void Leave(PixelCanvasGesture gesture){if(gesture==PixelCanvasGesture.Brush)previous=-1;}
    internal bool Add(PixelCanvas canvas,double u,double v,Action<int,int> paint)
    {
        if(!(u>=0&&u<=1&&v>=0&&v<=1)){Leave(canvas.Gesture);return false;}
        int x=Math.Min((int)(u*canvas.Width),canvas.Width-1),y=Math.Min((int)(v*canvas.Height),canvas.Height-1);
        int index=y*canvas.Width+x;
        if(canvas.Gesture==PixelCanvasGesture.Palette&&index>=canvas.SwatchCount)return false;
        if(start<0)start=index;
        if(canvas.Gesture!=PixelCanvasGesture.Brush){previous=index;return false;}
        int fromX=previous<0?x:previous%canvas.Width,fromY=previous<0?y:previous/canvas.Width;
        int distance=Math.Max(Math.Abs(x-fromX),Math.Abs(y-fromY)),count=points.Count;
        for(int i=0;i<=distance;i++)
        {
            double t=distance==0?1:i/(double)distance;
            int px=(int)Math.Round(fromX+(x-fromX)*t),py=(int)Math.Round(fromY+(y-fromY)*t);
            if(points.Add(py*canvas.Width+px))paint(px,py);
        }
        previous=index;
        return count!=points.Count;
    }
    internal string? Complete(PixelCanvas canvas)
    {
        if(!Started)return null;
        var value=canvas.Gesture switch
        {
            PixelCanvasGesture.Point or PixelCanvasGesture.Palette=>start.ToString(),
            PixelCanvasGesture.Rectangle=>start+","+previous,
            PixelCanvasGesture.Move=>(previous%canvas.Width-start%canvas.Width)+","+(previous/canvas.Width-start/canvas.Width),
            _=>string.Join(",",points.OrderBy(i=>i))
        };
        Clear();
        return value;
    }
}
