using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class DiagramCanvasView
{
    private DiagramLink? hotWire, draggedWire;
    private int draggedPoint;
    private static Vector2 Curve(Vector2 a,Vector2 b,float t)
    {
        float bend=Mathf.Clamp(Mathf.Abs(b.x-a.x)*.48f,16,200);
        float u=1-t;
        return a+(b-a)*(t*t*(3-2*t))+new Vector2(bend*3*u*t*(u-t),0);
    }

    private static void Link(VertexHelper mesh,Vector2 a,Vector2 b,Color color,float thickness=2,bool dash=false)
    {
        int steps=Mathf.Clamp(Mathf.CeilToInt((a-b).magnitude/12),8,24);
        var prev=a;
        for(int i=1;i<=steps;i++)
        {
            var p=Curve(a,b,(float)i/steps);
            if(!dash||i%2!=0)Line(mesh,prev,p,thickness,color);
            prev=p;
        }
        if(!dash&&b.x-a.x>230)
        {
            var p=Curve(a,b,.59f); var d=(p-Curve(a,b,.55f)).normalized;
            var side=new Vector2(-d.y,d.x)*4.5f;
            Line(mesh,p,p-d*7+side,thickness,color);Line(mesh,p,p-d*7-side,thickness,color);
        }
    }

    private Vector2 Waypoint(DiagramLink wire,int index)
    {
        if(drag==DragKind.Waypoint && draggedWire==wire && draggedPoint==index)return position;
        var p=wire.Points[index];
        return new Vector2((float)frame.ToX(p.X,originX,scale),(float)frame.ToY(p.Y,originY,scale))+PanOffset();
    }
    private bool Terminals(DiagramLink link,out Socket from,out Socket to)
    {
        to=default;
        return sockets.TryGetValue((link.From,true,link.Output),out from)&&sockets.TryGetValue((link.To,false,link.Input),out to);
    }
    private DiagramLink? HitWire(Vector2 point,out int index,out bool waypoint)
    {
        index=0; waypoint=false;
        DiagramLink? found=null;
        float closest=49;
        foreach(var w in model.Links)
        {
            if(!Terminals(w,out var start,out var end))continue;
            var a=start.Position;
            for(int j=0;j<=w.Points.Count;j++)
            {
                var b=j==w.Points.Count?end.Position:Waypoint(w,j);
                if(j<w.Points.Count && (b-point).sqrMagnitude<100){index=j;waypoint=true;return w;}
                if(point.x>Math.Min(a.x,b.x)-205 && point.x<Math.Max(a.x,b.x)+205 &&
                   point.y>Math.Min(a.y,b.y)-8 && point.y<Math.Max(a.y,b.y)+8)
                {
                    var prev=a;
                    for(int i=1;i<=20;i++)
                    {
                        var next=Curve(a,b,i/20f);
                        var d=next-prev;
                        float t=Mathf.Clamp01(Vector2.Dot(point-prev,d)/Mathf.Max(.01f,d.sqrMagnitude));
                        var dist=(point-prev-d*t).sqrMagnitude;
                        if(dist<closest){found=w;closest=dist;index=j;}
                        prev=next;
                    }
                }
                a=b;
            }
        }
        return found;
    }
    private void DrawLinks(VertexHelper mesh,int first)
    {
        if(first>=model.Links.Count)return;
        var hover=drag==DragKind.Port?dragTarget:null;
        for(int i=first;i<Math.Min(model.Links.Count,first+WireBatch);i++)
        {
            var w=model.Links[i];
            if(!Terminals(w,out var from,out var to))continue;
            bool execution=from.Port.SignalType=="Execution";
            var c=PortColor(from.Port);
            bool replacing=false;
            if(startSocket is Socket start && hover is Socket other && start.Port.Accepts(other.Port) && other.Node!=start.Node)
            {
                var target=start.Port.Output?other:start;
                var source=start.Port.Output?start:other;
                bool sameIn=to.Port==target.Port&&to.Node==target.Node, sameOut=from.Port==source.Port&&from.Node==source.Node;
                replacing=!(sameIn&&sameOut)&&(sameIn||execution&&sameOut);
            }
            if(replacing)c=new Color32(255,178,106,255);
            bool lit=w.Highlighted||w==hotWire;
            if(w.Muted)c.a=.38f;
            var a=from.Position;
            for(int j=0;j<=w.Points.Count;j++)
            {
                var b=j==w.Points.Count?to.Position:Waypoint(w,j);
                if(Math.Max(a.x,b.x)+200>=0 && Math.Min(a.x,b.x)-200<=Width && Math.Max(a.y,b.y)>=0 && Math.Min(a.y,b.y)<=Height)
                {
                    float width=(execution?3:2)+(lit?1:0);
                    Link(mesh,a,b,lit?new Color(c.r,c.g,c.b,.24f):Night,width+4);
                    Link(mesh,a,b,c,width,replacing||w.Muted);
                    if(j<w.Points.Count){Disc(mesh,b,6,c);Disc(mesh,b,4,Night);}
                }
                a=b;
            }
        }
    }
}
