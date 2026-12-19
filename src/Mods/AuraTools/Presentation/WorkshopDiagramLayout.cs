using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private static bool ValidPosition(double x, double y) => Math.Abs(x) <= 1_000_000 && Math.Abs(y) <= 1_000_000;

    private bool panOnly;
    private Result<Unit> PanTo(double x, double y, double scale)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return Message("请重新选择画布位置。");
        diagramX = Math.Clamp(x,-10_000_000,10_000_000);
        diagramY = Math.Clamp(y,-10_000_000,10_000_000);
        diagramScale = scale;
        panOnly=diagram!=null;
        return views.Refresh(panel!);
    }

    private static (double Width,double Height) NodeSize(WorkBlueprintNode node, string style, int rows)
    {
        if (style == "note") return (Math.Clamp(node.NoteWidth,180,1400),Math.Clamp(node.NoteHeight,96,1400));
        double width = style switch
        {
            "group" => 320, "entry" => 216, "effect" => 258, "variable" => 266,
            "flow" => node.TypeId == "node.Stop" ? 216 : 304,
            "actor" => node.TypeId.StartsWith("node.Pick",StringComparison.Ordinal) ? 320 : node.TypeId == "object.Friends" ? 280 : 240,
            _ => 240
        };
        return (width,50+36*Math.Max(1,rows));
    }

    private static (double Width,double Height) NodeSize(WorkBlueprintNode node, WorkNodeDefinition type)
    {
        int rows = type.Ports.Count(p => p.Output) + ParameterRows(type).Count();
        if (type.TypeId == "node.Stop" || type.TypeId == "effect.EndTurn") rows++;
        if (type.TypeId.StartsWith("node.Pick",StringComparison.Ordinal)) rows--;
        return NodeSize(node,DiagramStyle(type),rows);
    }

    private void FitDiagram(IReadOnlyList<DiagramNode> nodes, IEnumerable<DiagramFrame>? frames = null, IEnumerable<DiagramLink>? links = null)
    {
        if (nodes.Count == 0) { diagramX = diagramY = -20; diagramScale = 1; return; }
        double left = nodes.Min(n => n.X), top = nodes.Min(n => n.Y);
        double right = nodes.Max(n => n.X+n.Width), bottom = nodes.Max(n => n.Y+n.Height);
        foreach (var frame in frames ?? Array.Empty<DiagramFrame>())
        {
            left = Math.Min(left,frame.X); top = Math.Min(top,frame.Y);
            right = Math.Max(right,frame.X+frame.Width); bottom = Math.Max(bottom,frame.Y+frame.Height);
        }
        foreach (var point in (links ?? Array.Empty<DiagramLink>()).SelectMany(l => l.Points))
        {
            left = Math.Min(left,point.X); top = Math.Min(top,point.Y);
            right = Math.Max(right,point.X); bottom = Math.Max(bottom,point.Y);
        }
        diagramScale = Math.Clamp(Math.Min(ViewDiagram.ViewWidth/(right-left+56),ViewDiagram.ViewHeight/(bottom-top+56)),.0001,1);
        diagramX = (left+right-ViewDiagram.ViewWidth/diagramScale)/2;
        diagramY = (top+bottom-ViewDiagram.ViewHeight/diagramScale)/2;
    }

    private void Reveal(double x, double y, double width, double height)
    {
        // Do not change the author's zoom unless the new item cannot fit at that zoom.
        diagramScale = Math.Min(diagramScale,Math.Min(ViewDiagram.ViewWidth/(width+60),ViewDiagram.ViewHeight/(height+60)));
        diagramX = Math.Clamp(diagramX,x+width+28-ViewDiagram.ViewWidth/diagramScale,x-28);
        diagramY = Math.Clamp(diagramY,y+height+28-ViewDiagram.ViewHeight/diagramScale,y-28);
    }

    private (double X,double Y) FreePosition(double width, double height)
    {
        string id = fromNode.Length > 0 ? fromNode : selectedNode;
        var shown = diagram?.Nodes ?? Array.Empty<DiagramNode>();
        var anchor = shown.FirstOrDefault(n => diagramMembers[n.Id].Contains(id));
        double x = anchor != null ? anchor.X+anchor.Width+84 : diagramX+(ViewDiagram.ViewWidth/diagramScale-width)/2;
        double y = anchor?.Y ?? diagramY+(ViewDiagram.ViewHeight/diagramScale-height)/2;
        x = Math.Clamp(x,-998000,998000);
        y = Math.Clamp(y,-998000,998000);
        return (x,FreeRow(x,y,width,height));
    }

    private static bool OverlapsNode(double x, double y, double width, double height, DiagramNode other, double shift = 0) =>
        x < other.X+shift+other.Width+24 && other.X+shift < x+width+24 && y < other.Y+other.Height+24 && other.Y < y+height+24;

    private double FreeRow(double x, double y, double width, double height)
    {
        if (diagram == null) return y;
        foreach (var n in diagram.Nodes.OrderBy(n => n.Y))
            if (OverlapsNode(x,y,width,height,n)) y = n.Y+n.Height+48;
        return y;
    }

    // An execution line is often much shorter than a node. Open space by moving the
    // following step and any rectangles it would hit. All shifts stay on the same
    // detached edit as the two replacement wires, including grouped waypoints.
    private (HashSet<string>? Members,double Offset) PlanInsertion(WorkBlueprint graph,
        DiagramGesture gesture, WorkBlueprintNode node, double width, double height)
    {
        var shown = diagram!.Nodes;
        var source = shown.First(n => n.Id == gesture.Item);
        var target = shown.First(n => n.Id == gesture.EndItem);
        bool Clash(DiagramNode other) => OverlapsNode(node.X,node.Y,width,height,other);
        if (!shown.Any(Clash)) return default;

        if (source.X < target.X)
        {
            if (Clash(source)) node.X = source.X+source.Width+72;
            if (!shown.Any(Clash)) return default;
            if (Clash(target))
            {
                double shift = node.X+width+72-target.X;
                var moving = new HashSet<DiagramNode> { target };
                var pending = new Queue<DiagramNode>();
                pending.Enqueue(target);
                var groups = graph.Nodes.ToDictionary(n => n.Id,n => n.Group,StringComparer.Ordinal);
                string Group(DiagramNode n) => groups[diagramMembers[n.Id][0]];
                var peers = shown.ToLookup(Group,StringComparer.Ordinal);
                while (pending.Count > 0)
                {
                    var item = pending.Dequeue();
                    string group = Group(item);
                    if (group.Length > 0 && group != Group(source))
                        foreach (var peer in peers[group]) if (moving.Add(peer)) pending.Enqueue(peer);
                    foreach (var next in shown)
                        if (next.X >= item.X && !moving.Contains(next) &&
                            OverlapsNode(item.X+shift,item.Y,item.Width,item.Height,next) && moving.Add(next)) pending.Enqueue(next);
                }
                if (!moving.Contains(source) && shown.Where(Clash).All(moving.Contains) &&
                    moving.All(n => !OverlapsNode(node.X,node.Y,width,height,n,shift)))
                    return (moving.SelectMany(n => diagramMembers[n.Id]).ToHashSet(StringComparer.Ordinal),shift);
            }
        }
        // A backwards wire or a crowded crossing has no clear side to displace.
        // Keep those steps where they are and use the nearest clear row below.
        node.Y = FreeRow(node.X,node.Y,width,height);
        return default;
    }

    private static bool MoveMembers(WorkBlueprint graph, HashSet<string> ids, double dx, double dy)
    {
        foreach (var node in graph.Nodes.Where(n => ids.Contains(n.Id)))
        {
            node.X += dx; node.Y += dy;
            if (!ValidPosition(node.X,node.Y)) return false;
        }
        foreach (var edge in graph.Edges.Where(e => ids.Contains(e.From) && ids.Contains(e.To)))
            foreach (var bend in edge.Waypoints)
            {
                bend.X += dx; bend.Y += dy;
                if (!ValidPosition(bend.X,bend.Y)) return false;
            }
        return true;
    }

    private Result<Unit> ArrangeDiagram(HashSet<string>? selected)
    {
        if (workshop is not IWorkshopBlueprintApi api || draft?.Content.Blueprint == null) return Message("请重新打开蓝图。");
        if (selected != null && selected.Count < 2) return Message("请至少选择两个节点。");
        var catalog = api.GetNodeCatalog();
        if (!catalog.IsSuccess) return Fault(catalog.Error);
        var snapshot = api.ConvertGraph(draft);
        if (!snapshot.IsSuccess) return Fault(snapshot.Error);
        if (!ArrangeNodes(snapshot.Value,catalog.Value.ToDictionary(n => n.TypeId,StringComparer.Ordinal),selected))
            return Message("整理后的坐标超出画布范围，请先平移选区。");
        if (selected == null) { diagram = null; restoredDiagramPosition = false; }
        return ApplyDiagram(snapshot.Value);
    }

    // Arrange the members of each group first, then treat its entire frame as one
    // rectangle. A local arrangement leaves all unselected positions untouched.
    private static bool ArrangeNodes(WorkBlueprint graph, IReadOnlyDictionary<string,WorkNodeDefinition> catalog,
        HashSet<string>? selected = null)
    {
        var targets = graph.Nodes.Where(n => selected == null || selected.Contains(n.Id)).ToArray();
        if (targets.Length == 0) return true;
        double startX = selected == null ? 0 : targets.Min(n => n.X);
        double startY = selected == null ? 0 : targets.Min(n => n.Y);
        var before = targets.ToDictionary(n => n.Id,n => (n.X,n.Y),StringComparer.Ordinal);
        var edges = graph.Edges.Where(e => before.ContainsKey(e.From) && before.ContainsKey(e.To)).ToArray();
        var units = targets.ToDictionary(n => n.Id,n => n.Group.Length == 0 ? n.Id : "group:"+n.Group,StringComparer.Ordinal);
        var size = new Dictionary<string,(double Width,double Height)>(StringComparer.Ordinal);
        var local = new Dictionary<string,(double X,double Y)>(StringComparer.Ordinal);
        foreach (var block in targets.GroupBy(n => units[n.Id]))
        {
            var shapes = block.ToDictionary(n => n.Id,n => catalog.TryGetValue(n.TypeId,out var type)
                ? NodeSize(n,type) : NodeSize(n,"note",1),StringComparer.Ordinal);
            if (shapes.Count == 1 && block.First().Group.Length == 0)
            {
                size[block.Key] = shapes[block.Key]; local[block.Key] = (0,0);
                continue;
            }
            var inside = LayoutColumns(shapes,edges.Where(e => shapes.ContainsKey(e.From) && shapes.ContainsKey(e.To))
                .Select(e => (e.From,e.To)));
            foreach (var p in inside) local[p.Key] = (p.Value.X+24,p.Value.Y+72);
            size[block.Key] = (Math.Max(320,inside.Max(p => p.Value.X+shapes[p.Key].Width)+48),
                inside.Max(p => p.Value.Y+shapes[p.Key].Height)+100);
        }

        var layout = LayoutColumns(size,edges.Where(e => units[e.From] != units[e.To]).Select(e => (units[e.From],units[e.To])));
        if (selected != null)
        {
            // Use the node bounds, not the frame padding, as the anchor on every pass.
            startX -= targets.Min(n => layout[units[n.Id]].X+local[n.Id].X);
            startY -= targets.Min(n => layout[units[n.Id]].Y+local[n.Id].Y);
        }
        var delta = new Dictionary<string,(double X,double Y)>(StringComparer.Ordinal);
        foreach (var node in targets)
        {
            var origin = layout[units[node.Id]];
            node.X = startX+origin.X+local[node.Id].X;
            node.Y = startY+origin.Y+local[node.Id].Y;
            if (!ValidPosition(node.X,node.Y)) return false;
            delta[node.Id] = (node.X-before[node.Id].X,node.Y-before[node.Id].Y);
        }
        foreach (var edge in edges)
        {
            var a = delta[edge.From]; var b = delta[edge.To];
            for (int i = 0; i < edge.Waypoints.Count; i++)
            {
                var point = edge.Waypoints[i];
                double t = (i+1d)/(edge.Waypoints.Count+1);
                point.X += a.X*(1-t)+b.X*t;
                point.Y += a.Y*(1-t)+b.Y*t;
                if (!ValidPosition(point.X,point.Y)) return false;
            }
        }
        return true;
    }

    private static Dictionary<string,(double X,double Y)> LayoutColumns(
        IReadOnlyDictionary<string,(double Width,double Height)> sizes, IEnumerable<(string From,string To)> edges)
    {
        var forward = edges.Distinct().ToLookup(e => e.From,e => e.To,StringComparer.Ordinal);
        var count = sizes.Keys.ToDictionary(id => id,_ => 0,StringComparer.Ordinal);
        var depth = sizes.Keys.ToDictionary(id => id,_ => 0,StringComparer.Ordinal);
        foreach (var next in forward.SelectMany(g => g)) count[next]++;
        var ready = new Queue<string>(sizes.Keys.Where(id => count[id] == 0));
        while (ready.Count > 0)
        {
            string id = ready.Dequeue();
            foreach (string next in forward[id])
            {
                depth[next] = Math.Max(depth[next],depth[id]+1);
                if (--count[next] == 0) ready.Enqueue(next);
            }
        }
        // Even cyclic or disconnected draft islands retain a unique position.
        var positions = new Dictionary<string,(double X,double Y)>(StringComparer.Ordinal);
        double x = 0;
        foreach (var column in sizes.Keys.GroupBy(id => depth[id]).OrderBy(g => g.Key))
        {
            double y = 0;
            foreach (var id in column)
            {
                positions.Add(id,(x,y));
                y += sizes[id].Height+64;
            }
            x += column.Max(id => sizes[id].Width)+92;
        }
        return positions;
    }
}
