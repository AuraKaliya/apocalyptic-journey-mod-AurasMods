using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Presentation;

public enum DiagramGestureKind { Select, Box, Move, Connect, Pan, Zoom, Copy, Paste, Delete, Undo, Redo, Fit, Cancel, ChooseInput, ChooseOutput }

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
    public DiagramPort(string id, string label, bool output, string color, string signalType = "")
    { Id = id; Label = label; Output = output; Color = color; SignalType = signalType; }
    public bool Accepts(DiagramPort other) => Output != other.Output &&
        (SignalType.Length == 0 || other.SignalType.Length == 0 || SignalType == other.SignalType);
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
    public DiagramNode(string id, string title, string detail, double x, double y, double width, double height,
        bool selected, IEnumerable<DiagramPort> ports)
    {
        Id = id; Title = title; Detail = detail; X = x; Y = y; Width = width; Height = height; Selected = selected;
        Ports = Array.AsReadOnly(ports.ToArray());
        if (string.IsNullOrEmpty(id) || !ViewDiagram.Finite(x) || !ViewDiagram.Finite(y) ||
            !ViewDiagram.Finite(width) || !ViewDiagram.Finite(height) || width <= 0 || height <= 0 ||
            Ports.Any(p => p == null || string.IsNullOrEmpty(p.Id)) || Ports.Select(p => (p.Output,p.Id)).Distinct().Count() != Ports.Count)
            throw new ArgumentException("Invalid diagram node or port.");
    }
}

public sealed class DiagramLink
{
    public string From { get; }
    public string Output { get; }
    public string To { get; }
    public string Input { get; }
    public DiagramLink(string from,string output,string to,string input)
    { From = from; Output = output; To = to; Input = input; }
}

/// <summary>One immutable view of a graph. Origin is the world position at the viewport's top left.
/// Copy and paste are available on an explicit user gesture for an application-specific prefix.</summary>
public sealed class ViewDiagram
{
    public const int ViewWidth = 1040, ViewHeight = 420, MaxClipboardCharacters = 1024 * 1024;
    public IReadOnlyList<DiagramNode> Nodes { get; }
    public IReadOnlyList<DiagramLink> Links { get; }
    public double OriginX { get; }
    public double OriginY { get; }
    public double Scale { get; }
    public string ClipboardPrefix { get; }
    public ViewDiagram(IEnumerable<DiagramNode> nodes, IEnumerable<DiagramLink> links, double originX, double originY,
        double scale, string clipboardPrefix = "")
    {
        Nodes = Array.AsReadOnly(nodes.ToArray()); Links = Array.AsReadOnly(links.ToArray());
        OriginX = originX; OriginY = originY; Scale = scale; ClipboardPrefix = clipboardPrefix;
        if (!Finite(originX) || !Finite(originY) || !Finite(scale) || scale <= 0 || Nodes.Count > 1024 ||
            Links.Count > 4096 || Nodes.Select(n => n.Id).Distinct(StringComparer.Ordinal).Count() != Nodes.Count)
            throw new ArgumentException("Invalid diagram view or clipboard format.");
    }
    internal static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
