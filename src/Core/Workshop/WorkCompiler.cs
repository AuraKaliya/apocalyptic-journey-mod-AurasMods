#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;

namespace Aura.Core.Workshop
{
    internal sealed class WorkCompilation
    {
        internal readonly List<WorkDiagnostic> Diagnostics = new List<WorkDiagnostic>();
        internal Graph.CustomCardCompilation? Blueprint;
        internal string GeneratedText = "";
        internal bool BlueprintTargeted;
        private readonly Dictionary<WorkTrigger, List<WorkNode>> routes = new Dictionary<WorkTrigger, List<WorkNode>>();
        internal void Reject(string path, string message, WorkTrigger? targetConflictAt = null) =>
            Diagnostics.Add(new WorkDiagnostic(path, message, targetConflictAt));

        private static string ScriptField(WorkTrigger trigger) => trigger switch
        { WorkTrigger.Draw => "DrawScript", WorkTrigger.Discard => "DropScript", _ => "UseScript" };
        internal bool Has(WorkTrigger trigger) => Blueprint?.Scripts.ContainsKey(ScriptField(trigger)) ?? routes.ContainsKey(trigger);
        internal void Add(WorkTrigger trigger, List<WorkNode> effects) => routes.Add(trigger, effects);
        private IReadOnlyList<WorkNode> Route(WorkTrigger trigger) => routes.TryGetValue(trigger, out var effects) ? effects : Array.Empty<WorkNode>();
        internal SimulationTarget TargetFor(WorkTrigger trigger)
        {
            if (Blueprint != null) return trigger == WorkTrigger.Use && BlueprintTargeted ? SimulationTarget.Selected : SimulationTarget.Self;
            var effects = Route(trigger);
            if (effects.Any(n => n.Target == SimulationTarget.Selected)) return SimulationTarget.Selected;
            return effects.Any(n => n.Target == SimulationTarget.RandomEnemy) ? SimulationTarget.RandomEnemy : SimulationTarget.Self;
        }

        // Only literal commands produced by the typed graph cross into the native command interpreter.
        internal string Script(WorkTrigger trigger) => Blueprint != null ? (Blueprint.Scripts.TryGetValue(ScriptField(trigger),out var script)?script:"") :
            string.Join(";", Route(trigger).Select(effect =>
        {
            string selector = effect.Target switch { SimulationTarget.Self => "Self", SimulationTarget.RandomEnemy => "AllRandomTarget1", _ => "Target" };
            string method = effect.Kind switch { WorkNodeKind.Shield => "ChangeDefence", WorkNodeKind.Heal => "ChangeHp", _ => "Damage" };
            return "self:SetStatus('" + selector + "');self:" + method + "('" + effect.Amount.ToString(CultureInfo.InvariantCulture) + "')";
        }));
    }

    internal static class WorkCompiler
    {
        internal const int EffectBudget = 64;
        internal static bool BuiltIn(WorkNode node) =>
            (node.Kind == WorkNodeKind.Damage || node.Kind == WorkNodeKind.Shield || node.Kind == WorkNodeKind.Heal) &&
            Enum.IsDefined(typeof(SimulationTarget), node.Target) && node.Amount >= 0 && node.Amount <= 9999;

        internal static WorkCompilation Compile(WorkKind kind, WorkContent content,
            Func<string, string, IReadOnlyList<WorkNode>?> scheme, Func<PublishedResourceRef, Result<PublishedResource>> resolve,
            Func<string, string?>? statusSource = null, Func<string, string?>? statusName = null)
        {
            var result = new WorkCompilation();
            if (string.IsNullOrWhiteSpace(content.Name) || content.Name.Length > 128)
                result.Reject("name", "请填写 1–128 字符的作品名称。");
            if (content.Dependencies == null || content.Dependencies.Count > 128)
                result.Reject("dependencies", "依赖清单须包含至多 128 项。");
            else
            {
                var unique = new HashSet<PublishedResourceRef>();
                foreach (var dependency in content.Dependencies)
                {
                    if (!unique.Add(dependency)) { result.Reject("dependencies", "重复依赖 " + dependency); continue; }
                    var found = resolve(dependency);
                    if (!found.IsSuccess) result.Reject("dependencies", dependency + " " + found.Error.Message);
                }
            }
            if (content.Art != null) ValidateArt(content.Art, kind, result);
            if (kind == WorkKind.PixelEmoji)
            {
                if (content.Art == null) result.Reject("art", "表情至少需要一帧。");
                if (content.Blueprint != null) result.Reject("blueprint", "表情无法发布卡牌流程。");
                if(content.Burnout||content.Retain||!string.IsNullOrEmpty(content.Note)||content.ImportReview?.Count>0)
                    result.Reject("content","卡牌备注与原生卡牌标签仅供卡牌作品使用。");
                return result;
            }
            if(content.Note==null||content.Note.Length>4096)result.Reject("note","风味文字最多可填写 4096 个字符。");
            if (content.Description == null || content.Description.Length > 2048 ||
                (content.Blueprint == null || content.UseCustomDescription) && string.IsNullOrWhiteSpace(content.Description))
                result.Reject("description", "卡牌说明须包含 1–2048 个字符。");
            if (content.Cost < 0 || content.Cost > 99) result.Reject("cost", "费用须介于 0 到 99。");
            if (content.Rarity < 1 || content.Rarity > 3) result.Reject("rarity", "请选择一阶、二阶或三阶。");
            if (content.Art == null && !WorkshopGameArtwork.IsGameIcon(content.GameIcon))
                result.Reject("gameIcon", "请选择游戏 Icon 目录中的卡图。");
            if (content.Blueprint != null)
            {
                if (content.Nodes == null || content.Edges == null || content.Nodes.Count != 0 || content.Edges.Count != 0)
                    result.Reject("blueprint", "卡牌只能包含一张执行图。");
                string? OriginalSource(string id)
                {
                    string? version=statusSource?.Invoke(id);
                    var original=content.OriginalReferences?.FirstOrDefault(r=>r!=null&&r.Kind=="PublishedStatus"&&r.Id==id);
                    if(original==null||original.ObservedVersion==version)return version;
                    result.Diagnostics.Add(new WorkDiagnostic("blueprint."+id,"原状态来源已更换或暂不可用。可恢复原版本，或在作品信息中明确采用当前来源。",
                        kind:WorkDiagnosticKind.StatusSourceChanged));
                    return null;
                }
                var graph = Graph.BlueprintPalette.Compile(content.Blueprint, OriginalSource);
                result.Blueprint = graph;
                result.BlueprintTargeted = content.Blueprint.Targeted;
                if (graph.Success)
                {
                    result.GeneratedText = new Graph.CustomCardDescription(statusName).DescribeRules(graph.Program);
                    graph.Description = content.UseCustomDescription ? content.Description! : result.GeneratedText;
                    if (graph.Description.Length > 2048 && !content.UseCustomDescription)
                        result.Reject("description", "生成的卡面说明过长，请在卡牌属性中填写简短说明。");
                }
                foreach (var issue in graph.Issues)
                    result.Reject("blueprint." + issue.NodeId + (issue.PortId == "" ? "" : "." + issue.PortId), issue.Message,
                        issue.TargetConflictAt switch
                        {
                            Graph.CardRuleTrigger.Use => WorkTrigger.Use,
                            Graph.CardRuleTrigger.Draw => WorkTrigger.Draw,
                            Graph.CardRuleTrigger.Discard => WorkTrigger.Discard,
                            _ => null
                        });
                return result;
            }
            if (content.Nodes == null || content.Edges == null || content.Nodes.Count > 128 || content.Edges.Count > 128 ||
                content.Nodes.Any(n => n == null) || content.Edges.Any(e => e == null))
            { result.Reject("graph", "节点和连线清单无效，或超过各 128 项的上限。"); return result; }

            var nodes = new Dictionary<string, WorkNode>(StringComparer.Ordinal);
            foreach (var node in content.Nodes)
            {
                if (!CatalogRules.Identifier(node.Id) || !nodes.TryAdd(node.Id, node))
                    result.Reject("nodes." + node.Id, "节点 ID 缺失或重复。");
                if (!Enum.IsDefined(typeof(WorkTrigger), node.Trigger) || node.Kind != WorkNodeKind.Start && node.Trigger != WorkTrigger.Use)
                    result.Reject("nodes." + node.Id + ".trigger", "请为入口选择使用、抽到或丢弃。");
            }
            var starts = nodes.Values.Where(n => n.Kind == WorkNodeKind.Start).ToArray();
            if (starts.Length == 0) result.Reject("graph", "请连接至少一个触发入口。");
            foreach (var duplicate in starts.GroupBy(n => n.Trigger).Where(g => g.Count() > 1))
                result.Reject("nodes." + duplicate.Last().Id, "每个触发时点只能有一个入口。");
            var next = new Dictionary<string, string>(StringComparer.Ordinal);
            var incoming = new HashSet<string>(StringComparer.Ordinal);
            foreach (var edge in content.Edges)
            {
                string path = "edges." + edge.From + "." + edge.Output;
                if (edge.From == null || edge.To == null || !nodes.ContainsKey(edge.From) || !nodes.ContainsKey(edge.To) ||
                    edge.Output != "next" || edge.Input != "in" || nodes[edge.To].Kind == WorkNodeKind.Start)
                { result.Reject(path, "请将现有节点的 next 连到一个效果节点的 in。"); continue; }
                if (!next.TryAdd(edge.From, edge.To) || !incoming.Add(edge.To)) result.Reject(path, "一个执行端口只能连接一次。");
            }
            if (result.Diagnostics.Count != 0) return result;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            foreach (var start in starts)
            {
                var effects = new List<WorkNode>();
                var current = start;
                visited.Add(start.Id);
                while (next.TryGetValue(current.Id, out var to))
                {
                    if (!visited.Add(to)) { result.Reject("nodes." + to, "两个入口共享节点或执行路径成环。"); break; }
                    current = nodes[to];
                    if (current.Kind == WorkNodeKind.Named)
                    {
                        var expansion = scheme(current.Scheme, current.SchemeVersion);
                        if (expansion == null) result.Reject("nodes." + to, "具名方案或其指定版本不可用。");
                        else effects.AddRange(expansion);
                    }
                    else if (BuiltIn(current)) effects.Add(current);
                    else result.Reject("nodes." + to, "效果、目标或数值超出支持范围。");
                    if (effects.Count > EffectBudget) { result.Reject("nodes." + to, "本入口展开后超过 64 个效果。"); break; }
                }
                if (effects.Count == 0) result.Reject("nodes." + start.Id, "请为此入口连接一个可执行效果。");
                if (start.Trigger != WorkTrigger.Use && effects.Any(n => n.Target == SimulationTarget.Selected))
                    result.Reject("nodes." + start.Id, "抽到和丢弃时没有使用时选中的角色。");
                result.Add(start.Trigger, effects);
            }
            foreach (var id in nodes.Keys.Where(id => !visited.Contains(id))) result.Reject("nodes." + id, "节点与开始节点不连通。");
            return result;
        }

        internal static void ValidateArt(PixelArt art, WorkKind kind, WorkCompilation result)
        {
            int size = kind == WorkKind.Card ? 128 : 64;
            int frames = kind == WorkKind.Card ? 1 : 24;
            if (art.Width < 1 || art.Width > size || art.Height < 1 || art.Height > size ||
                art.Frames == null || art.Frames.Count < 1 || art.Frames.Count > frames)
            { result.Reject("art", $"图像尺寸须为 1–{size} 像素，帧数须为 1–{frames}。"); return; }
            for (int i = 0; i < art.Frames.Count; i++)
            {
                var frame = art.Frames[i];
                if (frame?.Rgba == null || frame.Rgba.Length != art.Width * art.Height * 4 ||
                    frame.DurationMs < 40 || frame.DurationMs > 5000)
                    result.Reject("art.frames." + i, "每像素需要四个色道，每帧时长须为 40–5000 毫秒。");
            }
        }
    }
}
