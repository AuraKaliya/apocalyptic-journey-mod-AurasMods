using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Workshop;

namespace Aura.Core.Workshop.Graph;

/// <summary>All changes are staged on the editor's detached copy. Only the finished topology is checked.</summary>
internal sealed class BlueprintWiring
{
    private readonly WorkBlueprint graph;
    private readonly Dictionary<string, WorkBlueprintNode> nodes;

    internal BlueprintWiring(WorkBlueprint graph)
    {
        this.graph = graph;
        nodes = graph.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
    }

    private static bool SameSource(WorkEdge a, WorkEdge b) => a.From == b.From && a.Output == b.Output;
    private static bool SameTarget(WorkEdge a, WorkEdge b) => a.To == b.To && a.Input == b.Input;

    private WorkEdge Existing(WorkEdge expected)
    {
        var matches = graph.Edges.Where(e => expected != null && SameSource(e, expected) && SameTarget(e, expected)).ToArray();
        if (matches.Length != 1) throw new InvalidDataException("原连线已变更或重复，请重新选择。");
        return matches[0];
    }

    private WorkPort? Port(string id, string port, bool output) =>
        id != null && nodes.TryGetValue(id, out var node) ? BlueprintPalette.Definition(node)?.Ports
            .FirstOrDefault(p => p.Output == output && p.Id == port) : null;

    private WorkPortKind Kind(WorkEdge edge)
    {
        if (edge == null) throw new InvalidDataException("请选择需要连接的端口。");
        var source = Port(edge.From, edge.Output, true);
        if (source == null || Port(edge.To, edge.Input, false)?.Kind != source.Kind)
            throw new InvalidDataException("连线的端口已退出或类型不相容。");
        return source.Kind;
    }

    private WorkBlueprintNode NewNode(WorkBlueprintNode request)
    {
        if (request == null || graph.Nodes.Count >= 1024 || !BlueprintPalette.Identifier(request.Id) ||
            nodes.ContainsKey(request.Id) || graph.Edges.Any(e => e.From == request.Id || e.To == request.Id))
            throw new InvalidDataException("节点已满、身份无效或与原图中的节点和连线重复。");
        // Do not retain the caller's object, including its editable operands.
        var node = BlueprintFormat.Read(BlueprintFormat.Write(new WorkBlueprint { Nodes = { request } }, false)).Nodes[0];
        if (!BlueprintPalette.Supports(node) || node.Group.Length != 0 && graph.Groups.All(g => g.Id != node.Group))
            throw new InvalidDataException("节点的类型、版本、参数或分组无效。");
        if (node.TypeId.StartsWith("entry.", StringComparison.Ordinal) && graph.Nodes.Any(n => n.TypeId == node.TypeId))
            throw new InvalidDataException("同一种触发时点只能有一个入口。");
        return node;
    }

    internal void CheckFragment()
    {
        var groups = graph.Groups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        var used = graph.Nodes.Where(n => n.Group.Length != 0).Select(n => n.Group).ToHashSet(StringComparer.Ordinal);
        if (nodes.Count == 0 || !groups.SetEquals(used) || graph.Groups.Any(g => g.Name.Length > 500))
            throw new InvalidDataException("蓝图片段为空或分组与所选节点不符。");
        var entries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
            if (!BlueprintPalette.Supports(node) || node.TypeId.StartsWith("entry.", StringComparison.Ordinal) && !entries.Add(node.TypeId))
                throw new InvalidDataException("片段含有不支持的节点、版本、参数或重复入口。");
        var inputs = new HashSet<(string, string)>();
        var outputs = new HashSet<(string, string)>();
        var incoming = nodes.Keys.ToDictionary(id => id, _ => 0, StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (!inputs.Add((edge.To, edge.Input)) || Port(edge.To, edge.Input, false) == null)
                throw new InvalidDataException("片段内的输入端口不存在或重复接线。");
            // Keep a missing source missing. Paste will give the broken reference a fresh, unbound ID.
            if (!nodes.ContainsKey(edge.From))
            {
                if (!BlueprintPalette.Identifier(edge.Output)) throw new InvalidDataException("片段内的输出端口无效。");
                continue;
            }
            if (Kind(edge) == WorkPortKind.Execution && !outputs.Add((edge.From, edge.Output)))
                throw new InvalidDataException("片段内的执行出口连接了多个后续步骤。");
            incoming[edge.To]++;
        }
        var forward = graph.Edges.ToLookup(e => e.From, e => e.To, StringComparer.Ordinal);
        var ready = new Queue<string>(nodes.Keys.Where(id => incoming[id] == 0));
        while (ready.Count != 0)
            foreach (string id in forward[ready.Dequeue()]) if (--incoming[id] == 0) ready.Enqueue(id);
        if (incoming.Values.Any(count => count != 0)) throw new InvalidDataException("片段内的连线形成循环。");
    }

    internal void Disconnect(WorkEdge edge) => graph.Edges.Remove(Existing(edge));

    internal bool Connect(WorkEdge proposed, WorkEdge? original, WorkBlueprintNode? add = null)
    {
        if (proposed == null) throw new InvalidDataException("请选择需要连接的端口。");
        var old = original == null ? null : Existing(original);
        if (old != null && !SameSource(old, proposed) && !SameTarget(old, proposed))
            throw new InvalidDataException("重接需要保留原连线的一端。");
        var node = add == null ? null : NewNode(add);
        if (node != null)
        {
            if (proposed.From != node.Id && proposed.To != node.Id)
                throw new InvalidDataException("新增节点必须接在所选端口上。");
            nodes.Add(node.Id, node);
        }
        var kind = Kind(proposed);
        BlueprintFormat.CheckWaypoints(proposed.Waypoints);
        var occupied = graph.Edges.Where(e => SameTarget(e, proposed) ||
            kind == WorkPortKind.Execution && SameSource(e, proposed)).ToArray();
        if (occupied.Length == 1 && SameSource(occupied[0], proposed) && SameTarget(occupied[0], proposed) &&
            (old == null || old == occupied[0])) return false;

        var source = old ?? occupied.FirstOrDefault(e => SameTarget(e, proposed)) ?? occupied.FirstOrDefault();
        var route = source?.Waypoints ?? proposed.Waypoints;
        var link = new WorkEdge
        {
            From = proposed.From, Output = proposed.Output, To = proposed.To, Input = proposed.Input,
            Waypoints = route.Select(p => new WorkWaypoint { X = p.X, Y = p.Y }).ToList()
        };
        var removed = occupied.ToHashSet();
        if (old != null) removed.Add(old);
        Replace(removed, new[] { link }, node);
        return true;
    }

    internal void Insert(WorkEdge edge, WorkBlueprintNode request)
    {
        var old = Existing(edge);
        if (Kind(old) != WorkPortKind.Execution)
            throw new InvalidDataException("只有执行线可以插入步骤。");
        var node = NewNode(request);
        nodes.Add(node.Id, node);
        if (Port(node.Id, "in", false)?.Kind != WorkPortKind.Execution || Port(node.Id, "next", true)?.Kind != WorkPortKind.Execution)
            throw new InvalidDataException("插入的节点需要执行入口和完成出口。");
        // Keep the original point order. Put the new step in the gap requiring the shortest detour.
        int split = 0;
        double shortest = double.MaxValue;
        double x = nodes[old.From].X, y = nodes[old.From].Y;
        static double Distance(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
        for (int i = 0; i <= old.Waypoints.Count; i++)
        {
            double nextX = i < old.Waypoints.Count ? old.Waypoints[i].X : nodes[old.To].X;
            double nextY = i < old.Waypoints.Count ? old.Waypoints[i].Y : nodes[old.To].Y;
            double detour = Distance(x - node.X, y - node.Y) + Distance(nextX - node.X, nextY - node.Y) - Distance(x - nextX, y - nextY);
            if (detour < shortest) { shortest = detour; split = i; }
            x = nextX; y = nextY;
        }
        var first = new WorkEdge { From = old.From, Output = old.Output, To = node.Id, Waypoints = old.Waypoints.Take(split).ToList() };
        var last = new WorkEdge { From = node.Id, To = old.To, Input = old.Input, Waypoints = old.Waypoints.Skip(split).ToList() };
        Replace(new HashSet<WorkEdge> { old }, new[] { first, last }, node);
    }

    internal void Delete(IReadOnlyCollection<string> selected, bool reconnect)
    {
        if (selected == null || selected.Count is 0 or > 1024 || selected.Any(id => id == null || !nodes.ContainsKey(id)))
            throw new InvalidDataException("请选择本草稿中要删除的节点。");
        var ids = selected.ToHashSet(StringComparer.Ordinal);
        var incident = graph.Edges.Where(e => ids.Contains(e.From) || ids.Contains(e.To)).ToHashSet();
        var bridge = reconnect ? Bridge(ids, incident) : null;
        var affectedGroups = ids.Select(id => nodes[id].Group).ToHashSet(StringComparer.Ordinal);
        if (bridge != null) Replace(incident, new[] { bridge }, delete: ids);
        else
        {
            graph.Edges.RemoveAll(incident.Contains);
            graph.Nodes.RemoveAll(n => ids.Contains(n.Id));
        }
        foreach (var group in graph.Groups) group.Exposed.RemoveAll(p => ids.Contains(p.NodeId));
        var used = graph.Nodes.Select(n => n.Group).ToHashSet(StringComparer.Ordinal);
        graph.Groups.RemoveAll(g => affectedGroups.Contains(g.Id) && !used.Contains(g.Id));
    }

    private WorkEdge Bridge(HashSet<string> ids, HashSet<WorkEdge> incident)
    {
        static InvalidDataException Ambiguous() => new("请选择只有一条执行路径、前后步骤明确且不向外提供数据的节点。");
        var execution = new List<WorkEdge>();
        foreach (var edge in incident)
        {
            if (Kind(edge) == WorkPortKind.Execution) execution.Add(edge);
            else if (ids.Contains(edge.From) && !ids.Contains(edge.To)) throw Ambiguous();
        }
        var incoming = execution.Where(e => !ids.Contains(e.From)).ToArray();
        if (incoming.Length != 1 || execution.Count != ids.Count + 1) throw Ambiguous();
        var next = execution.ToLookup(e => e.From, StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var current = incoming[0];
        var bridge = new WorkEdge { From = current.From, Output = current.Output };
        bridge.Waypoints.AddRange(current.Waypoints);
        while (ids.Contains(current.To))
        {
            if (!visited.Add(current.To) || next[current.To].Count() != 1) throw Ambiguous();
            current = next[current.To].Single();
            if (current.Output != "next") throw Ambiguous();
            bridge.Waypoints.AddRange(current.Waypoints);
            BlueprintFormat.CheckWaypoints(bridge.Waypoints);
        }
        if (!visited.SetEquals(ids)) throw Ambiguous();
        bridge.To = current.To;
        bridge.Input = current.Input;
        return bridge;
    }

    private void Replace(HashSet<WorkEdge> removed, WorkEdge[] added, WorkBlueprintNode? insert = null, HashSet<string>? delete = null)
    {
        if (graph.Edges.Count - removed.Count + added.Length > 4096)
            throw new InvalidDataException("连线数已达上限。");
        var affected = added.Concat(removed).SelectMany(e => new[] { e.From, e.To }).ToHashSet(StringComparer.Ordinal);
        var before = Issues(affected, false).Select(i => (i.NodeId, i.PortId, i.Message)).ToHashSet();
        graph.Edges.RemoveAll(removed.Contains);
        if (insert != null) graph.Nodes.Add(insert);
        if (delete != null) graph.Nodes.RemoveAll(n => delete.Contains(n.Id));
        foreach (var edge in added)
        {
            var kind = Kind(edge);
            if (!BlueprintPalette.Supports(nodes[edge.From]) || !BlueprintPalette.Supports(nodes[edge.To]))
                throw new InvalidDataException("请先修复所连节点的版本或参数。");
            if (graph.Edges.Any(e => SameTarget(e, edge) || kind == WorkPortKind.Execution && SameSource(e, edge)))
                throw new InvalidDataException("衔接的端口还有其他连线，请先整理原线路。");
            graph.Edges.Add(edge);
        }
        var forward = graph.Edges.ToLookup(e => e.From, e => e.To, StringComparer.Ordinal);
        foreach (var edge in added)
        {
            var pending = new Stack<string>();
            pending.Push(edge.To);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (pending.Count > 0)
            {
                string id = pending.Pop();
                if (id == edge.From) throw new InvalidDataException("连接形成循环，请使用有限重复节点。");
                if (seen.Add(id)) foreach (string dependent in forward[id]) pending.Push(dependent);
            }
        }
        // Some scope errors identify the consuming node without a port. A second illegal source
        // at that same input is still a failed replacement, even when its message did not change.
        bool Direct(CardCompileIssue issue) => added.Any(e =>
            e.To == issue.NodeId && (e.Input == issue.PortId || issue.PortId.Length == 0 && e.Input is "in" or "object") ||
            e.From == issue.NodeId && e.Output == "result" && issue.PortId.Length == 0);
        var problem = Issues(affected, true).FirstOrDefault(i => Direct(i) || !before.Contains((i.NodeId, i.PortId, i.Message)));
        if (problem != null) throw new InvalidDataException(problem.Message);
    }

    // A dangling reference or an unavailable node in a draft must not suppress type, unit and scope checks
    // on the edited wires. Only build the connected components affected by this operation.
    private IEnumerable<CardCompileIssue> Issues(HashSet<string> affected, bool infer)
    {
        var available = graph.Nodes.Where(BlueprintPalette.Supports).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var valid = graph.Edges.Where(e => available.Contains(e.From) && available.Contains(e.To) &&
            Port(e.From, e.Output, true) is { } p && p.Kind == Port(e.To, e.Input, false)?.Kind).ToArray();
        var neighbours = valid.SelectMany(e => new[] { (e.From, e.To), (e.To, e.From) }).ToLookup(pair => pair.Item1, pair => pair.Item2);
        var connected = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(affected);
        while (pending.Count > 0)
        {
            string id = pending.Pop();
            if (available.Contains(id) && connected.Add(id))
                foreach (string next in neighbours[id]) pending.Push(next);
        }
        var component = new WorkBlueprint
        {
            Targeted = graph.Targeted,
            Nodes = graph.Nodes.Where(n => connected.Contains(n.Id)).ToList(),
            Edges = valid.Where(e => connected.Contains(e.From)).ToList()
        };
        var report = BlueprintPalette.Compile(component, _ => null, infer, checkConnections: true);
        if (infer && !report.ConnectionCheckReady)
            throw new InvalidDataException(report.Issues.FirstOrDefault()?.Message ?? "请先修复所选路径的冲突连线。");
        return report.Issues.Where(i => i.BlocksConnection);
    }
}
