using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop.Graph;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api : IWorkshopBlueprintEditingApi
    {
        public Result<WorkBlueprintConnection> ConnectNodes(WorkDraft draft, WorkEdge proposed) => ConnectNodes(draft, proposed, null);

        public Result<WorkBlueprintConnection> ConnectNodes(WorkDraft draft, WorkEdge proposed, WorkEdge? original) => Run(false, () =>
        {
            var snapshot = ConvertGraph(draft);
            if (!snapshot.IsSuccess) return Result<WorkBlueprintConnection>.Failure(snapshot.Error);
            bool changed = new BlueprintWiring(snapshot.Value).Connect(proposed, original);
            return Result<WorkBlueprintConnection>.Success(new WorkBlueprintConnection(snapshot.Value, changed));
        });

        private Result<WorkBlueprint> EditGraph(WorkDraft draft, Action<BlueprintWiring> change) => Run(false, () =>
        {
            var snapshot = ConvertGraph(draft);
            if (snapshot.IsSuccess) change(new BlueprintWiring(snapshot.Value));
            return snapshot;
        });

        public Result<WorkBlueprint> DisconnectNodes(WorkDraft draft, WorkEdge edge) =>
            EditGraph(draft, graph => graph.Disconnect(edge));

        public Result<WorkBlueprint> AddConnectedNode(WorkDraft draft, WorkBlueprintNode node, WorkEdge edge) =>
            EditGraph(draft, graph => graph.Connect(edge, null, node ?? throw new InvalidDataException("请选择需要添加的节点。")));

        public Result<WorkBlueprint> InsertNode(WorkDraft draft, WorkEdge edge, WorkBlueprintNode node) =>
            EditGraph(draft, graph => graph.Insert(edge, node));

        public Result<WorkBlueprint> DeleteNodes(WorkDraft draft, IReadOnlyCollection<string> selected, bool reconnect = false) =>
            EditGraph(draft, graph => graph.Delete(selected, reconnect));

        public Result<string> CopyNodes(WorkDraft draft, IReadOnlyCollection<string> selected) => Run(false, () =>
        {
            if(draft==null||draft.Content.PersonalOnly)return Result<string>.Failure(CoreErrorCode.NotAuthorized,"此副本仅供个人使用，不能复制为可交换片段。");
            var snapshot = ConvertGraph(draft);
            if (!snapshot.IsSuccess) return Result<string>.Failure(snapshot.Error);
            var graph = snapshot.Value;
            if (selected == null || selected.Count > 1024) return Result<string>.Failure(CoreErrorCode.InvalidInput, "请选择本草稿的节点。");
            var ids = new HashSet<string>(selected, StringComparer.Ordinal);
            var all = graph.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
            if (ids.Count == 0 || !ids.IsSubsetOf(all)) return Result<string>.Failure(CoreErrorCode.InvalidInput, "请先选中本草稿的节点。");
            graph.Nodes.RemoveAll(n => !ids.Contains(n.Id));
            // Retain an already broken source so a copied draft still reports the original missing connection.
            graph.Edges.RemoveAll(e => !ids.Contains(e.To) || all.Contains(e.From) && !ids.Contains(e.From));
            var groups = graph.Nodes.Select(n => n.Group).ToHashSet(StringComparer.Ordinal);
            graph.Groups.RemoveAll(g => !groups.Contains(g.Id));
            foreach (var group in graph.Groups) group.Exposed.RemoveAll(p => !ids.Contains(p.NodeId));
            return EncodeFragment(graph);
        });

        public Result<string> CreateFragment(WorkBlueprint combination) => Run(false, () =>
        {
            if(combination==null||combination.Nodes.Count==0)
                return Result<string>.Failure(CoreErrorCode.InvalidInput,"请选择包含节点的组合。");
            var copy=BlueprintFormat.Read(BlueprintFormat.Write(combination,false));
            new BlueprintWiring(copy).CheckFragment();
            return EncodeFragment(copy);
        });

        private static Result<string> EncodeFragment(WorkBlueprint graph)
        {
            string text = new JObject { ["Format"] = "AuraTools.CardFragment", ["Version"] = 2,
                ["Graph"] = BlueprintFormat.Write(graph, false) }.ToString(Formatting.None);
            return text.Length <= ViewDiagram.MaxClipboardCharacters ? Result<string>.Success(text) :
                Result<string>.Failure(CoreErrorCode.InvalidInput, "所选蓝图片段超过 1,048,576 个字符。");
        }

        private static Result<WorkBlueprint> ReadFragment(string fragment)
        {
            if (fragment == null || fragment.Length > ViewDiagram.MaxClipboardCharacters ||
                !fragment.StartsWith(IWorkshopBlueprintEditingApi.Prefix, StringComparison.Ordinal))
                return Result<WorkBlueprint>.Failure(CoreErrorCode.InvalidInput, "需要可读取的蓝图片段。");
            var envelope = WorkFileReader.Parse(fragment);
            if ((string?)envelope["Format"] != "AuraTools.CardFragment" || envelope["Graph"] is not JObject data)
                throw new InvalidDataException("剪贴对象没有工坊格式或节点图。");
            if (envelope["Version"]?.Type != JTokenType.Integer || (long)envelope["Version"]! != 2 || data["nodes"] is not JArray)
                return Result<WorkBlueprint>.Failure(CoreErrorCode.UnsupportedVersion, "不支持此剪贴片段的格式或版本。");
            var incoming = BlueprintFormat.Read(data);
            new BlueprintWiring(incoming).CheckFragment();
            return Result<WorkBlueprint>.Success(incoming);
        }

        public Result<WorkFragmentPaste> PasteNodes(WorkDraft draft, string fragment, double offsetX, double offsetY) => Run(false, () =>
        {
            var original = ConvertGraph(draft);
            if (!original.IsSuccess) return Result<WorkFragmentPaste>.Failure(original.Error);
            if (!double.IsFinite(offsetX) || !double.IsFinite(offsetY))
                return Result<WorkFragmentPaste>.Failure(CoreErrorCode.InvalidInput, "粘贴位置需要有限坐标。");
            var parsed = ReadFragment(fragment);
            if (!parsed.IsSuccess) return Result<WorkFragmentPaste>.Failure(parsed.Error);
            var graph = original.Value;
            var incoming = parsed.Value;
            if (graph.Nodes.Count + incoming.Nodes.Count > 1024 || graph.Edges.Count + incoming.Edges.Count > 4096 ||
                graph.Groups.Count + incoming.Groups.Count > 128)
                return Result<WorkFragmentPaste>.Failure(CoreErrorCode.InvalidInput, "粘贴后超过节点、连线或分组上限。");
            var entries = graph.Nodes.Where(n => n.TypeId.StartsWith("entry.", StringComparison.Ordinal)).Select(n => n.TypeId).ToHashSet(StringComparer.Ordinal);
            if (incoming.Nodes.Any(n => entries.Contains(n.TypeId)))
                return Result<WorkFragmentPaste>.Failure(CoreErrorCode.InvalidInput, "片段包含本图已有的触发入口。");
            if (incoming.Nodes.Any(n => Math.Abs(n.X + offsetX) > 1_000_000 || Math.Abs(n.Y + offsetY) > 1_000_000))
                return Result<WorkFragmentPaste>.Failure(CoreErrorCode.InvalidInput, "粘贴后的坐标超出草稿范围。");
            var nodes = incoming.Nodes.ToDictionary(n => n.Id, _ => Guid.NewGuid().ToString("N"), StringComparer.Ordinal);
            var groups = incoming.Groups.ToDictionary(g => g.Id, _ => Guid.NewGuid().ToString("N"), StringComparer.Ordinal);
            foreach (var node in incoming.Nodes)
            {
                node.Id = nodes[node.Id]; node.X += offsetX; node.Y += offsetY;
                node.Group = groups.TryGetValue(node.Group, out var group) ? group : "";
            }
            foreach (var group in incoming.Groups)
            {
                group.Id = groups[group.Id];
                foreach (var p in group.Exposed) p.NodeId = nodes[p.NodeId];
            }
            foreach (var edge in incoming.Edges)
            {
                if (!nodes.TryGetValue(edge.To, out var next)) throw new InvalidDataException("片段的入口节点不在选区。");
                if (!nodes.TryGetValue(edge.From, out var previous)) nodes[edge.From] = previous = Guid.NewGuid().ToString("N");
                edge.From = previous; edge.To = next;
                foreach (var point in edge.Waypoints) { point.X += offsetX; point.Y += offsetY; }
                BlueprintFormat.CheckWaypoints(edge.Waypoints);
            }
            graph.Nodes.AddRange(incoming.Nodes); graph.Edges.AddRange(incoming.Edges); graph.Groups.AddRange(incoming.Groups);
            return Result<WorkFragmentPaste>.Success(new WorkFragmentPaste(graph, incoming.Nodes.Select(n => n.Id).ToArray()));
        });
    }
}
