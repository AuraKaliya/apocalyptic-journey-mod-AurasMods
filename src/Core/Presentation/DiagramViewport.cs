using System;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation;

/// <summary>The canonical view always fits. Extra room on either axis reveals more of the graph, centered on the same point.</summary>
internal readonly struct DiagramViewport
{
    public float Scale { get; }
    public float Width { get; }
    public float Height { get; }
    public float Left => (Width - ViewDiagram.ViewWidth)*.5f;
    public float Top => (Height - ViewDiagram.ViewHeight)*.5f;

    internal DiagramViewport(float width, float height)
    {
        if (!float.IsFinite(width) || !float.IsFinite(height) || width < 1 || height < 1)
        {
            width=ViewDiagram.ViewWidth;
            height=ViewDiagram.ViewHeight;
        }
        Scale=Math.Min(width/ViewDiagram.ViewWidth,height/ViewDiagram.ViewHeight);
        Width=width/Scale;
        Height=height/Scale;
    }
    public double ToX(double world,double origin,double zoom) => (world-origin)*zoom+Left;
    public double ToY(double world,double origin,double zoom) => (world-origin)*zoom+Top;
    public double FromX(double local,double origin,double zoom) => origin+(local-Left)/zoom;
    public double FromY(double local,double origin,double zoom) => origin+(local-Top)/zoom;
}
