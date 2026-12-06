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
        public Result<WorkBlueprintConnection> ConnectNodes(WorkDraft draft, WorkEdge proposed) => Run(false, () =>
        {
            var candidate = ConvertGraph(draft);
            if (!candidate.IsSuccess) return Result<WorkBlueprintConnection>.Failure(candidate.Error);
            var graph = candidate.Value;
            Result<WorkBlueprintConnection> Reject(string why) => Result<WorkBlueprintConnection>.Failure(CoreErrorCode.InvalidInput, why);
            if (proposed == null || string.IsNullOrEmpty(proposed.From) || string.IsNullOrEmpty(proposed.To)) return Reject("连线缺少节点。");
            var from = graph.Nodes.SingleOrDefault(n => n.Id == proposed.From);
            var to = graph.Nodes.SingleOrDefault(n => n.Id == proposed.To);
            WorkPort? Port(WorkBlueprintNode? node, string id, bool output) =>
                BlueprintPalette.Catalog.FirstOrDefault(d => d.TypeId == node?.TypeId)?.Ports.FirstOrDefault(p => p.Id == id && p.Output == output);
            var source = Port(from, proposed.Output, true);
            var destination = Port(to, proposed.Input, false);
            if (source == null || destination == null || source.Kind != destination.Kind) return Reject("连线的端口已退出或类型不相容。");
            bool Replaced(WorkEdge e) => e.To == proposed.To && e.Input == proposed.Input ||
                source.Kind == WorkPortKind.Execution && e.From == proposed.From && e.Output == proposed.Output;
            var occupying = graph.Edges.Where(Replaced).ToArray();
            if (occupying.Length == 1 && occupying[0].From == proposed.From && occupying[0].Output == proposed.Output
                && occupying[0].To == proposed.To && occupying[0].Input == proposed.Input)
                return Result<WorkBlueprintConnection>.Success(new WorkBlueprintConnection(graph, false));
            var previous = BlueprintPalette.Compile(graph, owner.StatusSource).Issues.Where(i => i.BlocksConnection)
                .Select(i => (i.NodeId,i.PortId,i.Message)).ToHashSet();
            graph.Edges.RemoveAll(Replaced);
            if (graph.Edges.Count >= 4096) return Reject("连线数已达上限。");
            graph.Edges.Add(new WorkEdge { From = proposed.From, Output = proposed.Output, To = proposed.To, Input = proposed.Input });
            var next = graph.Edges.ToLookup(e => e.From, e => e.To, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>(); pending.Push(proposed.To);
            while (pending.Count > 0)
            {
                string id = pending.Pop();
                if (id == proposed.From) return Reject("连接形成循环，请使用有限重复节点。");
                if (seen.Add(id)) foreach (string dependent in next[id]) pending.Push(dependent);
            }
            var after = BlueprintPalette.Compile(graph, owner.StatusSource, inferEmptyInputs: true);
            var introduced = after.Issues.FirstOrDefault(i => i.BlocksConnection && !previous.Contains((i.NodeId,i.PortId,i.Message)));
            return introduced == null ? Result<WorkBlueprintConnection>.Success(new WorkBlueprintConnection(graph, true)) : Reject(introduced.Message);
        });

        public Result<string> CopyNodes(WorkDraft draft, IReadOnlyCollection<string> selected) => Run(false, () =>
        {
            var snapshot = ConvertGraph(draft);
            if (!snapshot.IsSuccess) return Result<string>.Failure(snapshot.Error);
            var graph = snapshot.Value;
            var ids = new HashSet<string>(selected, StringComparer.Ordinal);
            var all = graph.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
            if (ids.Count == 0 || !ids.IsSubsetOf(all)) return Result<string>.Failure(CoreErrorCode.InvalidInput, "请先选中本草稿的节点。");
            graph.Nodes.RemoveAll(n => !ids.Contains(n.Id));
            // Retain an already broken source so a copied draft still reports the original missing connection.
            graph.Edges.RemoveAll(e => !ids.Contains(e.To) || all.Contains(e.From) && !ids.Contains(e.From));
            var groups = graph.Nodes.Select(n => n.Group).ToHashSet(StringComparer.Ordinal);
            graph.Groups.RemoveAll(g => !groups.Contains(g.Id));
            string text = new JObject { ["Format"] = "AuraTools.CardFragment", ["Version"] = 2,
                ["Graph"] = BlueprintFormat.Write(graph, false) }.ToString(Formatting.None);
            return text.Length <= ViewDiagram.MaxClipboardCharacters ? Result<string>.Success(text) :
                Result<string>.Failure(CoreErrorCode.InvalidInput, "所选蓝图片段超过 1,048,576 个字符。");
        });

        public Result<WorkFragmentPaste> PasteNodes(WorkDraft draft, string fragment, double offsetX, double offsetY) => Run(false, () =>
        {
            var original = ConvertGraph(draft);
            if (!original.IsSuccess) return Result<WorkFragmentPaste>.Failure(original.Error);
            var graph = original.Value;
            string prefix = IWorkshopBlueprintEditingApi.Prefix;
            if (fragment == null || fragment.Length > ViewDiagram.MaxClipboardCharacters || !fragment.StartsWith(prefix, StringComparison.Ordinal)
                || !double.IsFinite(offsetX) || !double.IsFinite(offsetY))
                return Result<WorkFragmentPaste>.Failure(CoreErrorCode.InvalidInput, "需要可读取的蓝图片段及有限坐标。");
            var envelope = LegacyEditor.LegacyEditorJson.Object(LegacyEditor.LegacyEditorJson.Parse(fragment,80),"剪贴对象");
            if ((string?)envelope["Format"] != "AuraTools.CardFragment" || envelope["Graph"] is not JObject data)
                throw new InvalidDataException("剪贴对象没有工坊格式或节点图。");
            WorkBlueprint incoming;
            if (envelope.Count == 2 && envelope.Property("Version") == null && data["Nodes"] is JArray && data["nodes"] == null)
                incoming = LegacyWorkshopBlueprint.ReadFragment(data, LegacyWorkshopBlueprint.ClipboardSchema);
            else if (envelope["Version"]?.Type == JTokenType.Integer && (long)envelope["Version"]! == 2 && data["nodes"] is JArray && data["Nodes"] == null)
                incoming = BlueprintFormat.Read(data);
            else return Result<WorkFragmentPaste>.Failure(CoreErrorCode.UnsupportedVersion, "无法确认这份剪贴片段的原格式或版本。");
            if (incoming.Nodes.Count == 0 || graph.Nodes.Count + incoming.Nodes.Count > 1024 ||
                graph.Edges.Count + incoming.Edges.Count > 4096 || graph.Groups.Count + incoming.Groups.Count > 128)
                return Result<WorkFragmentPaste>.Failure(CoreErrorCode.InvalidInput, "片段为空或粘贴后超过节点、连线或分组上限。");
            var entries = graph.Nodes.Where(n => n.TypeId.StartsWith("entry.", StringComparison.Ordinal)).Select(n => n.TypeId).ToHashSet(StringComparer.Ordinal);
            var catalog = BlueprintPalette.Catalog.Select(d => d.TypeId).ToHashSet(StringComparer.Ordinal);
            foreach (var node in incoming.Nodes)
            {
                if (!catalog.Contains(node.TypeId) || node.TypeId.StartsWith("entry.", StringComparison.Ordinal) && !entries.Add(node.TypeId))
                    return Result<WorkFragmentPaste>.Failure(CoreErrorCode.InvalidInput, "片段类型未知或包含重复入口 " + node.TypeId);
                if (Math.Abs(node.X + offsetX) > 1000000 || Math.Abs(node.Y + offsetY) > 1000000)
                    return Result<WorkFragmentPaste>.Failure(CoreErrorCode.InvalidInput, "粘贴后的坐标超出草稿范围。");
            }
            var nodes = incoming.Nodes.ToDictionary(n => n.Id, _ => Guid.NewGuid().ToString("N"), StringComparer.Ordinal);
            var groups = incoming.Groups.ToDictionary(g => g.Id, _ => Guid.NewGuid().ToString("N"), StringComparer.Ordinal);
            foreach (var node in incoming.Nodes)
            {
                node.Id = nodes[node.Id]; node.X += offsetX; node.Y += offsetY;
                node.Group = groups.TryGetValue(node.Group, out var group) ? group : "";
            }
            foreach (var group in incoming.Groups) group.Id = groups[group.Id];
            foreach (var edge in incoming.Edges)
            {
                if (!nodes.TryGetValue(edge.To, out var next)) throw new InvalidDataException("片段的入口节点不在选区。");
                if (!nodes.TryGetValue(edge.From, out var previous)) nodes[edge.From] = previous = Guid.NewGuid().ToString("N");
                edge.From = previous; edge.To = next;
            }
            graph.Nodes.AddRange(incoming.Nodes); graph.Edges.AddRange(incoming.Edges); graph.Groups.AddRange(incoming.Groups);
            return Result<WorkFragmentPaste>.Success(new WorkFragmentPaste(graph, incoming.Nodes.Select(n => n.Id).ToArray()));
        });
    }
}
