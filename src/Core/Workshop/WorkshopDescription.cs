using System;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api
    {
        // Keep only the last successful text for this session. A status may be unloaded or
        // renamed without an editor action, so always resolve those graphs against the catalog.
        private (string Key, WorkshopCardText Text)? lastCopy;
        public Result<WorkshopCardText> InspectCardText(WorkDraft draft) => Run(false, () =>
        {
            var guard = owner.CheckDraft(access, draft,true);
            if (!guard.IsSuccess) return Result<WorkshopCardText>.Failure(guard.Error);
            if (draft.Kind != WorkKind.Card) return Result<WorkshopCardText>.Failure(CoreErrorCode.InvalidInput, "请选择卡牌作品。");
            return Result<WorkshopCardText>.Success(ReadText(draft));
        });

        internal WorkshopCardText ReadText(WorkDraft draft)
        {
            var content = draft.Content;
            string? key = null;
            if (content.Blueprint is {Nodes:not null} blueprint && content.Nodes?.Count == 0 && content.Edges?.Count == 0 &&
                blueprint.Nodes.All(n => n!=null && string.IsNullOrEmpty(n.StatusId)))
            {
                // The graph alone drives the text. Do not encode the live pixel canvas on every stroke.
                var source = Graph.BlueprintFormat.Write(blueprint, true);
                source.Remove("groups");
                foreach (var node in source["nodes"]!.Cast<JObject>())
                {
                    node.Remove("x"); node.Remove("y"); node.Remove("width"); node.Remove("height"); node.Remove("group");
                }
                foreach (var edge in source["edges"]!.Cast<JObject>()) edge.Remove("waypoints");
                key = AtomicFileStore.Key(draft.Resource + "/" + source.ToString(Formatting.None));
                if (lastCopy is {} prior && prior.Key == key) return prior.Text;
            }
            var compiled = owner.Compile(draft);
            var issues = compiled.Diagnostics.Where(i => i.Path.StartsWith("blueprint", StringComparison.Ordinal)).ToArray();
            if (compiled.Blueprint is not {Success:true} graph || issues.Length != 0)
                return new WorkshopCardText("", "", Array.AsReadOnly(issues));
            var effects = new JArray(graph.Scripts.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Concat(graph.BuffReferences.OrderBy(p => p.Key, StringComparer.Ordinal)).Select(p => new JArray(p.Key, p.Value)));
            var copy = new WorkshopCardText(compiled.GeneratedText, AtomicFileStore.Key(effects.ToString(Formatting.None)),
                Array.Empty<WorkDiagnostic>());
            if (key != null) lastCopy = (key, copy);
            return copy;
        }
    }
}
