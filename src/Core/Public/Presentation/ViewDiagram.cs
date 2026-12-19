using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Presentation;

public enum DiagramGestureKind
{
    Select, Box, Move, Connect, Pan, Zoom, Copy, Paste, Delete, Undo, Redo, Fit, Cancel, ChooseInput, ChooseOutput,
    EditField, Group, Ungroup, Fold, Duplicate, Focus, Save, ToggleSides, OpenNode, DeleteAndJoin, Arrange, AddSelection,
    CreateNode, CreateFromInput, CreateFromOutput, InsertNode, Disconnect, AddWaypoint, MoveWaypoint, RemoveWaypoint, ToggleFavorite
}

/// <summary>Coordinates are in diagram space, increasing to the right and down. Select, Move and Connect identify the original item.</summary>
public sealed class DiagramGesture
{
    public DiagramGestureKind Kind { get; }
    public string Item { get; }
    public string Port { get; }
    public string EndItem { get; }
    public string EndPort { get; }
    public double X { get; }
    public double Y { get; }
    public double EndX { get; }
    public double EndY { get; }
    public double Factor { get; }
    public bool Additive { get; }
    public string? Text { get; }
    internal string? CopyText { get; private set; }
    /// <summary>Supplies the payload for this user-initiated Copy only. The host checks the registered format after the handler succeeds.</summary>
    public void ProvideCopyText(string text)
    {
        if (Kind != DiagramGestureKind.Copy) throw new InvalidOperationException("This gesture is not a copy request.");
        CopyText = text;
    }
    internal DiagramGesture(DiagramGestureKind kind, string item = "", string port = "", string endItem = "", string endPort = "",
        double x = 0, double y = 0, double endX = 0, double endY = 0, double factor = 1, bool additive = false, string? text = null)
    {
        Kind = kind; Item = item; Port = port; EndItem = endItem; EndPort = endPort;
        X = x; Y = y; EndX = endX; EndY = endY; Factor = factor; Additive = additive; Text = text;
    }
}

public sealed class DiagramPort
{
    public string Id { get; }
    public string Label { get; }
    public bool Output { get; }
    public string Color { get; }
    /// <summary>Matching nonempty signal types enable the connection preview. The caller still validates the graph.</summary>
    public string SignalType { get; }
    public int Row { get; }
    public bool Required { get; }
    public DiagramPort(string id, string label, bool output, string color, string signalType = "", int row = -1, bool required = false)
    { Id = id; Label = label; Output = output; Color = color; SignalType = signalType; Row = row; Required = required; }
    public bool Accepts(DiagramPort other) => Output != other.Output &&
        (SignalType.Length == 0 || other.SignalType.Length == 0 || SignalType == other.SignalType);
}

/// <summary>One row of a node. Options are stable values, captions are localized display strings.</summary>
public sealed class DiagramField
{
    public string Id { get; }
    public int Row { get; }
    public string Label { get; }
    public string Value { get; }
    public string Kind { get; }
    public IReadOnlyList<string> Options { get; }
    public IReadOnlyList<string> Captions { get; }
    public string Port { get; }
    public bool AllowPercent { get; }
    public DiagramField(string id,int row,string label,string value,string kind,string[]? options=null,string[]? captions=null,string port="",bool allowPercent=true)
    {
        Id=id; Row=row; Label=label; Value=value; Kind=kind; Port=port; AllowPercent=allowPercent;
        Options=Array.AsReadOnly(options?.ToArray()??Array.Empty<string>());
        Captions=Array.AsReadOnly((captions??options)?.ToArray()??Array.Empty<string>());
        if (row<0 || Options.Count!=Captions.Count) throw new ArgumentException("Invalid diagram field.");
    }
}

/// <summary>A creation choice. The editor uses the ports to filter the shared menu and palette.</summary>
public sealed class DiagramNodeType
{
    public string Id { get; }
    public string Title { get; }
    public string Category { get; }
    public string Description { get; }
    public string Icon { get; }
    public IReadOnlyList<DiagramPort> Ports { get; }
    public bool Enabled { get; }
    public bool Favorite { get; }
    public bool CanInsert { get; }
    public DiagramNodeType(string id,string title,string category,string description,string icon,IEnumerable<DiagramPort> ports,bool enabled=true,bool favorite=false,bool canInsert=false)
    {
        Id=id; Title=title; Category=category; Description=description; Icon=icon;
        Ports=Array.AsReadOnly(ports.ToArray()); Enabled=enabled; Favorite=favorite; CanInsert=canInsert;
    }
}

public sealed class DiagramFrame
{
    public string Id { get; }
    public string Title { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public DiagramFrame(string id,string title,double x,double y,double width,double height)
    {
        if (!ViewDiagram.Finite(x)||!ViewDiagram.Finite(y)||!ViewDiagram.Finite(width)||!ViewDiagram.Finite(height)||width<=0||height<=0)
            throw new ArgumentException("Invalid diagram frame.");
        Id=id; Title=title; X=x; Y=y; Width=width; Height=height;
    }
}

public sealed class DiagramNode
{
    public string Id { get; }
    public string Title { get; }
    public string Detail { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public bool Selected { get; }
    public IReadOnlyList<DiagramPort> Ports { get; }
    public string Style { get; }
    public string Icon { get; }
    public IReadOnlyList<DiagramField> Fields { get; }
    public bool Folded { get; }
    public bool Issue { get; }
    public string Badge { get; }
    public bool CanJoin { get; }
    public string TypeId { get; }
    public string Group { get; }
    public DiagramNode(string id, string title, string detail, double x, double y, double width, double height,
        bool selected, IEnumerable<DiagramPort> ports,string style="",string icon="",IEnumerable<DiagramField>? fields=null,
        bool folded=false,bool issue=false,string badge="",bool canJoin=false,string typeId="",string group="")
    {
        Id = id; Title = title; Detail = detail; X = x; Y = y; Width = width; Height = height; Selected = selected;
        Ports = Array.AsReadOnly(ports.ToArray());
        Style=style; Icon=icon; Fields=Array.AsReadOnly(fields?.ToArray()??Array.Empty<DiagramField>());
        Folded=folded; Issue=issue; Badge=badge; CanJoin=canJoin; TypeId=typeId; Group=group;
        if (string.IsNullOrEmpty(id) || !ViewDiagram.Finite(x) || !ViewDiagram.Finite(y) ||
            !ViewDiagram.Finite(width) || !ViewDiagram.Finite(height) || width <= 0 || height <= 0 ||
            Ports.Any(p => p == null || string.IsNullOrEmpty(p.Id)) || Ports.Select(p => (p.Output,p.Id)).Distinct().Count() != Ports.Count)
            throw new ArgumentException("Invalid diagram node or port.");
    }
}

public readonly struct DiagramPoint
{
    public double X { get; }
    public double Y { get; }
    public DiagramPoint(double x,double y)
    {
        if(!ViewDiagram.Finite(x)||!ViewDiagram.Finite(y))throw new ArgumentException("Invalid diagram point.");
        X=x; Y=y;
    }
}

public sealed class DiagramLink
{
    public string From { get; }
    public string Output { get; }
    public string To { get; }
    public string Input { get; }
    public IReadOnlyList<DiagramPoint> Points { get; }
    public bool Highlighted { get; }
    public bool Muted { get; }
    public DiagramLink(string from,string output,string to,string input,IEnumerable<DiagramPoint>? points=null,bool highlighted=false,bool muted=false)
    {
        From = from; Output = output; To = to; Input = input;
        Points=Array.AsReadOnly(points?.ToArray()??Array.Empty<DiagramPoint>()); Highlighted=highlighted; Muted=muted;
    }
}

/// <summary>One immutable view of a graph. Origin is the world position at the viewport's top left.
/// Copy and paste are available on an explicit user gesture for an application-specific prefix.</summary>
public sealed class ViewDiagram
{
    public const int ViewWidth = 1184, ViewHeight = 760, MaxClipboardCharacters = 1024 * 1024;
    public IReadOnlyList<DiagramNode> Nodes { get; }
    public IReadOnlyList<DiagramLink> Links { get; }
    public double OriginX { get; }
    public double OriginY { get; }
    public double Scale { get; }
    public string ClipboardPrefix { get; }
    public IReadOnlyList<DiagramNodeType> Catalog { get; }
    public IReadOnlyList<DiagramFrame> Frames { get; }
    public IReadOnlyList<DiagramPort> Legend { get; }
    /// <summary>Reuse an immutable diagram when only the visible part of its canvas moves.</summary>
    public ViewDiagram WithViewport(double originX,double originY,double scale)=>new(this,originX,originY,scale);
    private ViewDiagram(ViewDiagram source,double originX,double originY,double scale)
    {
        if(!Finite(originX)||!Finite(originY)||!Finite(scale)||scale<=0)throw new ArgumentException("Invalid diagram viewport.");
        Nodes=source.Nodes;Links=source.Links;Catalog=source.Catalog;Frames=source.Frames;Legend=source.Legend;
        ClipboardPrefix=source.ClipboardPrefix;OriginX=originX;OriginY=originY;Scale=scale;
    }
    public ViewDiagram(IEnumerable<DiagramNode> nodes, IEnumerable<DiagramLink> links, double originX, double originY,
        double scale, string clipboardPrefix = "",IEnumerable<DiagramNodeType>? catalog=null,IEnumerable<DiagramFrame>? frames=null,
        IEnumerable<DiagramPort>? legend=null)
    {
        Nodes = Array.AsReadOnly(nodes.ToArray()); Links = Array.AsReadOnly(links.ToArray());
        OriginX = originX; OriginY = originY; Scale = scale; ClipboardPrefix = clipboardPrefix;
        Catalog=Array.AsReadOnly(catalog?.ToArray()??Array.Empty<DiagramNodeType>());
        Frames=Array.AsReadOnly(frames?.ToArray()??Array.Empty<DiagramFrame>());
        Legend=Array.AsReadOnly(legend?.ToArray()??Array.Empty<DiagramPort>());
        if (!Finite(originX) || !Finite(originY) || !Finite(scale) || scale <= 0 || Nodes.Count > 1024 ||
            Links.Count > 4096 || Nodes.Select(n => n.Id).Distinct(StringComparer.Ordinal).Count() != Nodes.Count)
            throw new ArgumentException("Invalid diagram view or clipboard format.");
    }
    internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
