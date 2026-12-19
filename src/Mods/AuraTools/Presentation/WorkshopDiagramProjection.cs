using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private static string PortColor(WorkPortKind kind) => kind switch
    {
        WorkPortKind.Execution => "#FFDC88", WorkPortKind.Boolean => "#FF91B1",
        WorkPortKind.Number => "#6DDAF6", _ => "#77E0B8"
    };

    private static string DiagramStyle(WorkNodeDefinition type) => PaletteGroup(type.TypeId) switch
    {
        "Entry" => "entry", "Effect" => "effect", "Actor" => "actor", "Variable" => "variable",
        "Data" => "read", "Note" => "note", "Flow" => "flow",
        _ => type.Ports.Any(p => p.Output && p.Kind == WorkPortKind.Boolean) ? "cond" : "math"
    };

    private static string DiagramIcon(string typeId)
    {
        if (typeId.EndsWith(".group",StringComparison.Ordinal)) typeId = typeId.Substring(0,typeId.Length-6);
        return typeId switch
        {
            "effect.Damage" => "Blade", "effect.TrueDamage" => "TrueBlade", "effect.Shield" => "Shield",
            "effect.Heal" or "effect.MaxHealth" => "Heart", "effect.AddBuff" or "effect.RemoveBuff" => "Hex",
            "effect.Energy" => "Energy", "effect.EndTurn" => "Clock", "effect.Burn" => "Flame",
            "node.If" => "Branch", "node.Repeat" => "Loop", "node.ForEach" => "Team", "node.Note" => "Note",
            "object.Self" or "object.Target" => "Man", "object.All" or "object.Enemies" or "object.Friends" => "Team",
            "value.Less" or "value.AtMost" or "value.Greater" or "value.AtLeast" or "value.Equal" or "value.NotEqual"
                or "value.Approximately" or "value.And" or "value.Or" or "value.Not" or "value.Exists" => "Less",
            _ => PaletteGroup(typeId) switch
            {
                "Entry" => "Star", "Effect" => "Card", "Actor" => "Target", "Data" => "Eye",
                "Value" => "Add", "Variable" => "Record", _ => "Flow"
            }
        };
    }

    private static string ActorLabel(string id) => id switch
    {
        "Target" => "选中目标", "Current" => "当前对象", "Self" => "使用者", "All" => "全场角色",
        "Friends" => "友方全体", "Enemies" => "敌方全体", _ => "角色"
    };

    // Some templates keep a default number even when they have no numeric input.
    // Only the literal node has a number without a corresponding socket.
    private static string? NumberSlot(string id, WorkPort? port) =>
        port?.Kind == WorkPortKind.Number ? (id == "value" ? "a" : id) : port == null && id == "a" ? "a" : null;

    private static IEnumerable<(string Id, string Label, WorkPort? Port)> ParameterRows(WorkNodeDefinition type)
    {
        if (type.TypeId.StartsWith("node.Capture",StringComparison.Ordinal) || type.TypeId.StartsWith("node.Pick",StringComparison.Ordinal))
            yield return ("variable","名称",null);
        foreach (var input in type.Ports.Where(p => !p.Output && p.Id == "object"))
            yield return (input.Id,input.Label,input);
        if (type.RequiresStatus) yield return ("status","状态",null);
        if (type.TypeId == "value.Number") yield return ("a","数值",null);
        if (type.TypeId == "node.Note") yield return ("note","注释",null);
        foreach (var input in type.Ports.Where(p => !p.Output && p.Kind != WorkPortKind.Execution && p.Id != "object"))
            yield return (input.Id,input.Label,input);
    }

    private static DiagramPort DisplayPort(WorkPort port, string id, int row = -1) =>
        new(id,port.Label,port.Output,PortColor(port.Kind),port.Kind.ToString(),row,port.Required);

    private static bool CanInsertStep(WorkNodeDefinition type) =>
        type.Ports.Any(p => !p.Output && p.Kind == WorkPortKind.Execution && p.Id == "in") &&
        type.Ports.Any(p => p.Output && p.Kind == WorkPortKind.Execution && p.Id == "next");

    // Do not show the open end of a loop body as a second completion of the
    // folded group. A wire that really leaves the group still gets a visible port.
    private static HashSet<string> NestedSteps(WorkBlueprint graph, IReadOnlyDictionary<string,WorkBlueprintNode> nodes)
    {
        var inside = graph.Edges.Where(e => e.Input == "in" && nodes.TryGetValue(e.From,out var a) &&
            a.Group.Length > 0 && nodes.TryGetValue(e.To,out var b) && a.Group == b.Group).ToArray();
        var next = inside.ToLookup(e => e.From,e => e.To,StringComparer.Ordinal);
        var pending = new Queue<string>(inside.Where(e => e.Output != "next").Select(e => e.To));
        var nested = new HashSet<string>(StringComparer.Ordinal);
        while (pending.Count != 0)
        {
            var id = pending.Dequeue();
            if (nested.Add(id)) foreach (var child in next[id]) pending.Enqueue(child);
        }
        return nested;
    }

    // Structural preview only. Core also verifies the final topology, units and ownership.
    private static bool CanJoin(IEnumerable<string> ids, ILookup<(string,string),WorkEdge> incoming, ILookup<string,WorkEdge> outgoing)
    {
        var selected = ids.ToHashSet(StringComparer.Ordinal);
        string? start = null;
        int bends = 0;
        foreach (var id in selected)
        {
            var enter = incoming[(id,"in")];
            if (enter.Count() != 1) return false;
            if (!selected.Contains(enter.First().From))
            {
                if (start != null) return false;
                start = id;
                bends += enter.First().Waypoints.Count;
            }
            int exits = 0;
            foreach (var wire in outgoing[id])
            {
                if (wire.Input == "in")
                {
                    if (wire.Output != "next" || ++exits > 1) return false;
                    bends += wire.Waypoints.Count;
                }
                else if (!selected.Contains(wire.To)) return false;
            }
            if (exits != 1 || bends > IWorkshopBlueprintEditingApi.MaxWaypoints) return false;
        }
        if (start == null) return false;
        while (selected.Remove(start)) start = outgoing[start].First(e => e.Input == "in").To;
        return selected.Count == 0;
    }

    private ViewComponent DrawDiagram(WorkBlueprint graph, IReadOnlyDictionary<string, WorkNodeDefinition> catalog)
    {
        if(panOnly&&diagram!=null)
        {
            panOnly=false;
            diagram=diagram.WithViewport(diagramX,diagramY,diagramScale);
            return new ViewComponent("Diagram",diagram,accessibleName:"蓝图节点与连线");
        }
        MarkTrial(graph);
        var originals = graph.Nodes.ToDictionary(n => n.Id,StringComparer.Ordinal);
        diagramSelection.IntersectWith(originals.Keys);
        if (diagramSelection.Count == 0 && originals.ContainsKey(selectedNode)) diagramSelection.Add(selectedNode);
        diagramMembers.Clear();
        diagramPorts.Clear();
        diagramFields.Clear();

        var groups = graph.Groups.ToDictionary(g => g.Id,StringComparer.Ordinal);
        string Item(WorkBlueprintNode n) => groups.TryGetValue(n.Group,out var group) && group.Collapsed ? "group:"+n.Group : n.Id;
        var incoming = graph.Edges.ToLookup(e => (e.To,e.Input));
        var outgoing = graph.Edges.ToLookup(e => (e.From,e.Output));
        var bySource = graph.Edges.ToLookup(e => e.From,StringComparer.Ordinal);
        var issues = graphIssues.Select(i => i.Path.Split('.')).Where(p => p.Length > 1 && p[0] == "blueprint")
            .Select(p => p[1]).ToHashSet(StringComparer.Ordinal);
        var frames = new List<DiagramFrame>();
        var nodes = new List<DiagramNode>();
        var links = new List<DiagramLink>();
        var endpoints = new Dictionary<(string Node,string Port,bool Output),string>();
        var membersByGroup = graph.Nodes.Where(n => groups.ContainsKey(n.Group)).ToLookup(n => n.Group,StringComparer.Ordinal);
        foreach (var group in membersByGroup)
        {
            var ids = group.Select(n => n.Id).ToArray();
            diagramMembers["group:"+group.Key] = ids;
            if (groups[group.Key].Collapsed && ids.Any(diagramSelection.Contains)) diagramSelection.UnionWith(ids);
        }

        var nested = graph.Groups.Any(g => g.Collapsed) ? NestedSteps(graph,originals) : new HashSet<string>(StringComparer.Ordinal);
        var statusNames = new Dictionary<string,string?>(StringComparer.Ordinal);
        bool joinSelection = CanJoin(diagramSelection,incoming,bySource);
        foreach (var item in graph.Nodes.GroupBy(Item,StringComparer.Ordinal))
        {
            var members = item.ToArray();
            var first = members[0];
            bool folded = groups.TryGetValue(first.Group,out var group) && group.Collapsed;
            bool selected = trialFocus.Length>0?members.Any(n=>n.Id==trialFocus):members.Any(n=>diagramSelection.Contains(n.Id));
            bool issue = members.Any(n => issues.Contains(n.Id) || !catalog.TryGetValue(n.TypeId,out var t) || t.Version != n.Version);
            var pins = new List<DiagramPort>();
            var fields = new List<DiagramField>();
            int row = 0;
            string Visible(string id,string key) => folded ? id+"/"+key : key;
            void Pin(string id,WorkPort port,int at)
            {
                string visible = Visible(id,port.Id);
                pins.Add(DisplayPort(port,visible,at));
                diagramPorts[(item.Key,visible,port.Output)] = (id,port.Id);
                endpoints[(id,port.Id,port.Output)] = visible;
            }

            // Pack the initial execution pair onto one row. Branches and loop bodies come
            // before parameters, while "next" on a control node follows the whole body.
            var entrances = new List<(string Node,WorkPort Port)>();
            var exits = new List<(string Node,WorkPort Port)>();
            var tail = new List<(string Node,WorkPort Port)>();
            var parameters = new List<(WorkBlueprintNode Member,string Id,string Label,WorkPort? Port)>();
            foreach (var member in members)
            {
                if (!catalog.TryGetValue(member.TypeId,out var type) || type.Version != member.Version) continue;
                foreach (var field in ParameterRows(type))
                    parameters.Add((member,field.Id,field.Label,field.Port));
                bool control = type.Ports.Any(p => p.Output && p.Id is "body" or "then");
                foreach (var port in type.Ports)
                {
                    if (!port.Output)
                    {
                        if (port.Kind != WorkPortKind.Execution) continue;
                        if (folded && incoming[(member.Id,port.Id)].Any(e => originals.TryGetValue(e.From,out var n) && Item(n) == item.Key)) continue;
                        entrances.Add((member.Id,port));
                        continue;
                    }
                    if (folded)
                    {
                        var wires = outgoing[(member.Id,port.Id)];
                        bool outside = wires.Any(e => originals.TryGetValue(e.To,out var n) && Item(n) != item.Key);
                        if (!outside && (wires.Any() || port.Kind != WorkPortKind.Execution || nested.Contains(member.Id))) continue;
                    }
                    if (port.Kind != WorkPortKind.Execution || !folded && control && port.Id == "next") tail.Add((member.Id,port));
                    else exits.Add((member.Id,port));
                }
            }
            foreach (var (id,port) in entrances) Pin(id,port,row++);
            int right = 0;
            foreach (var (id,port) in exits) Pin(id,port,right++);
            row = Math.Max(row,right);
            if (folded) parameters = parameters.OrderBy(p => p.Id == "object" ? 0 : p.Member.TypeId == "node.Repeat" ? 1 : 2).ToList();
            foreach (var (member,id,label,port) in parameters)
            {
                var type = catalog[member.TypeId];
                if (!folded && id == "variable" && member.TypeId.StartsWith("node.Pick",StringComparison.Ordinal)) continue;
                var edge = port == null ? null : incoming[(member.Id,id)].FirstOrDefault();
                if (folded)
                {
                    if (edge != null && originals.TryGetValue(edge.From,out var source) && Item(source) == item.Key) continue;
                    if (edge == null && !group!.Exposed.Any(e => e.NodeId == member.Id && e.PortId == id)) continue;
                }
                string field = Visible(member.Id,id);
                string value,kind;
                string[]? options = null, captions = null;
                if (port != null) Pin(member.Id,port,row);
                if (edge != null)
                {
                    bool available = originals.TryGetValue(edge.From,out var source) && catalog.TryGetValue(source.TypeId,out var sourceType)
                        && sourceType.Version == source.Version && sourceType.Ports.Any(p => p.Output && p.Id == edge.Output && p.Kind == port!.Kind);
                    kind = available ? "linked" : "invalid";
                    value = available ? NodeName(source,catalog) : "来源已失效";
                    if (available && source!.TypeId.StartsWith("value.Read.",StringComparison.Ordinal) &&
                        catalog[source.TypeId].DefaultActors.Count > 0 && !incoming[(source.Id,"object")].Any())
                        value = ActorLabel(source.Actor)+value;
                    else if (available && source!.VariableName.Length > 0 && edge.Output == "result") value = source.VariableName;
                    issue |= !available;
                }
                else if (port?.Required == true)
                {
                    value = "尚未连接"; kind = "invalid"; issue = true;
                }
                else if (id == "object")
                {
                    options = type.DefaultActors.ToArray();
                    captions = options.Select(ActorLabel).ToArray();
                    value = ActorLabel(member.Actor); kind = "choice";
                }
                else if (id == "status")
                {
                    if (!statusNames.TryGetValue(member.StatusId,out var state))
                        statusNames[member.StatusId] = state = member.StatusId.Length == 0 ? null : ResolveStatus(member.StatusId)?.Name;
                    value = state ?? (member.StatusId.Length == 0 ? "选择状态" : "状态已失效");
                    kind = "status"; issue |= state == null;
                }
                else if (id == "variable" || id == "note")
                {
                    value = id == "note" ? member.Label : member.VariableName; kind = "text";
                }
                else
                {
                    value = NumberSlot(id,port) is {} slot && member.Numbers.TryGetValue(slot,out var number) ? FormatOperand(number) : "";
                    kind = "number";
                }
                fields.Add(new DiagramField(field,row++,label,value,kind,options,captions,port == null ? "" : field,
                    allowPercent:kind != "number" || type.NumberUnit != WorkNumberUnit.Amount));
                if (kind != "invalid" && kind != "linked") diagramFields[(item.Key,field)] = (member.Id,id);
            }
            foreach (var (id,port) in tail.OrderBy(p => p.Port.Id == "next")) Pin(id,port,row++);

            string title = folded ? group!.Name : NodeName(first,catalog);
            string style = folded ? "group" : catalog.TryGetValue(first.TypeId,out var spec) ? DiagramStyle(spec) : "note";
            string detail = folded ? members.Length+" 个节点" : string.Join(" · ",fields.Select(f => f.Value).Where(v => v.Length != 0));
            if (style == "entry") detail = "开始";
            var size = NodeSize(first,style,row);
            var ids = members.Select(n => n.Id).ToArray();
            // A loose data result is a hint while repairing a draft. It never blocks crafting by itself.
            bool loose=inspector==GraphPane.Issues && graphIssues.Count!=0 && !folded && !bySource.Contains(first.Id) &&
                pins.Any(p=>p.Output&&p.SignalType!="Execution") && !pins.Any(p=>p.SignalType=="Execution");
            diagramMembers[item.Key] = ids;
            nodes.Add(new DiagramNode(item.Key,title,detail,members.Min(m => m.X),members.Min(m => m.Y),
                size.Width,size.Height,selected,pins,style,folded ? "Layers" : DiagramIcon(first.TypeId),fields,folded,issue,
                badge:stepBadges.TryGetValue(item.Key,out var note)?note:loose?"结果未连接":"",canJoin: selected ? joinSelection : CanJoin(ids,incoming,bySource),
                typeId: folded ? "" : first.TypeId,group: groups.ContainsKey(first.Group) ? first.Group : ""));
        }

        var displayed = nodes.ToDictionary(n => n.Id,StringComparer.Ordinal);
        foreach (var group in membersByGroup.Where(g => !groups[g.Key].Collapsed))
        {
            var visible = group.Select(n => displayed[n.Id]).ToArray();
            double x = visible.Min(n => n.X)-24, y = visible.Min(n => n.Y)-72;
            frames.Add(new DiagramFrame("group:"+group.Key,groups[group.Key].Name,x,y,
                visible.Max(n => n.X+n.Width)+24-x,visible.Max(n => n.Y+n.Height)+28-y));
        }
        foreach (var edge in graph.Edges)
        {
            if (!endpoints.TryGetValue((edge.From,edge.Output,true),out var from) ||
                !endpoints.TryGetValue((edge.To,edge.Input,false),out var to)) continue;
            string source = Item(originals[edge.From]), target = Item(originals[edge.To]);
            if (source != target) links.Add(new DiagramLink(source,from,target,to,edge.Waypoints.Select(p => new DiagramPoint(p.X,p.Y)),
                highlighted:pathLinks.Contains(edge),muted:pathNodes.Count>0&&!pathLinks.Contains(edge)));
        }

        var seen = graph.Nodes.Select(n => n.TypeId).ToHashSet(StringComparer.Ordinal);
        var choices = catalog.Values.Select(type => new DiagramNodeType(type.TypeId,type.Title,PaletteTitle(type),type.Description,
            DiagramIcon(type.TypeId),type.Ports.Select(p => DisplayPort(p,p.Id)),
            graph.Nodes.Count < 1024 && (!type.TypeId.StartsWith("entry.",StringComparison.Ordinal) || !seen.Contains(type.TypeId)),
            FavoriteNode(type.TypeId),canInsert:CanInsertStep(type)));
        if (diagram == null && !restoredDiagramPosition) FitDiagram(nodes,frames,links);
        diagram = new ViewDiagram(nodes,links,diagramX,diagramY,diagramScale,IWorkshopBlueprintEditingApi.Prefix,choices,frames,PortLegend);
        return new ViewComponent("Diagram",diagram,accessibleName:"蓝图节点与连线");
    }

    private static DiagramPort KeyPort(WorkPortKind kind,string title) =>
        new(kind.ToString(),title,true,PortColor(kind),kind.ToString());
    private static readonly DiagramPort[] PortLegend={
        KeyPort(WorkPortKind.Execution,"执行"),KeyPort(WorkPortKind.Number,"数值"),KeyPort(WorkPortKind.Boolean,"条件"),
        KeyPort(WorkPortKind.Actor,"角色"),KeyPort(WorkPortKind.Actors,"集合")
    };
}
