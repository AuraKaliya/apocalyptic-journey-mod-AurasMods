using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop.Graph;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Presentation;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    // The offline editor owns no battle runtime and can close without loading the game assembly.
    private IDisposable? runningBlueprints;
    private Func<string,string?>? openingBuffVersion;
    private readonly Dictionary<string,WorkPublication> publishedBlueprints=new(StringComparer.Ordinal);
    internal void AttachBlueprints(ScopeCatalog scopes,CombatCardService cards,CareerRuleService careers,NetworkActionService network,ChoiceRouter choices,Aura.Core.Companions.CompanionProjectionService companions)
    {
        if(catalog.NativeGame&&runningBlueprints==null)
        {
            runningBlueprints=new BlueprintRuntime(scopes,cards,careers,network,choices.Bind(storage),publishedBlueprints,DeliverySource,companions,log);
            AttachStatusSource(id=>careers.OpeningBuffVersion(id));
            companions.NeedsWorkshopBodies=()=>publishedBlueprints.Count>0;
            AttachWarehouse(new NativeWorkshopWarehouse());
        }
    }
    private sealed partial class Api : IWorkshopBlueprintApi
    {
        public Result<IReadOnlyList<WorkNodeDefinition>> GetNodeCatalog() =>
            Run(false, () => Result<IReadOnlyList<WorkNodeDefinition>>.Success(BlueprintPalette.Catalog));
        public Result<WorkBlueprintNode> CreateNode(string typeId, string nodeId) =>
            Run(false, () => Result<WorkBlueprintNode>.Success(BlueprintPalette.Create(typeId, nodeId)));
        public Result<WorkBlueprint> ConvertGraph(WorkDraft draft) => Run(false, () =>
        {
            var owned = owner.CheckDraft(access, draft);
            if (!owned.IsSuccess) return Result<WorkBlueprint>.Failure(owned.Error);
            if (draft.Kind != WorkKind.Card) return Result<WorkBlueprint>.Failure(CoreErrorCode.InvalidInput, "请选择自制卡草稿。");
            if (draft.Content.Blueprint is WorkBlueprint original)
                return Result<WorkBlueprint>.Success(BlueprintFormat.Read(BlueprintFormat.Write(original, false)));
            return Result<WorkBlueprint>.Success(owner.ConvertChains(draft.Content));
        });
    }

    private WorkBlueprint ConvertChains(WorkContent source)=>ConvertChains(source,Lookup);
    private static WorkBlueprint ConvertChains(WorkContent source,Func<string,string,IReadOnlyList<WorkNode>?> lookup)
    {
        var graph = new WorkBlueprint { Targeted = false };
        var originals = source.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var edges = source.Edges.ToDictionary(e => e.From, StringComparer.Ordinal);
        if (source.Edges.Any(e => e.Output != "next" || e.Input != "in" || !originals.ContainsKey(e.From) || !originals.ContainsKey(e.To)))
            throw new InvalidDataException("请先修复原简单图的失效连线。");
        int serial = 0;
        WorkBlueprintNode New(string type)
        {
            string id = "n" + (++serial).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var n = BlueprintPalette.Create(type, id); graph.Nodes.Add(n); return n;
        }
        void Connect(WorkBlueprintNode a, string output, WorkBlueprintNode b, string input = "in") =>
            graph.Edges.Add(new WorkEdge { From = a.Id, Output = output, To = b.Id, Input = input });
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in source.Nodes.Where(n => n.Kind == WorkNodeKind.Start))
        {
            if (!Enum.IsDefined(typeof(WorkTrigger), entry.Trigger)) throw new InvalidDataException("原入口类型无效。");
            var tail = New("entry." + entry.Trigger);
            var current = entry;
            visited.Add(entry.Id);
            while (edges.TryGetValue(current.Id, out var next))
            {
                current = originals[next.To];
                if (!visited.Add(current.Id)) throw new InvalidDataException("原执行图重复进入同一节点。");
                var effects = current.Kind == WorkNodeKind.Named ? lookup(current.Scheme, current.SchemeVersion) : new[] { current };
                if (effects == null) throw new InvalidDataException("无法展开原具名方案 " + current.Scheme + "@" + current.SchemeVersion);
                foreach (var effect in effects)
                {
                    if (!WorkCompiler.BuiltIn(effect)) throw new InvalidDataException("原图包含未知效果 " + current.Id);
                    var n = New("effect." + effect.Kind);
                    n.Numbers["a"] = new WorkOperand { Filled = true, Value = effect.Amount };
                    if (effect.Target == SimulationTarget.RandomEnemy)
                    {
                        // A picker owns a branch, so a one-iteration block gives the original chain a common continuation.
                        var once = New("node.Repeat"); once.Numbers["a"] = new WorkOperand { Filled = true, Value = 1 };
                        var pick = New("node.PickEnemy");
                        Connect(tail, "next", once); Connect(once, "body", pick); Connect(pick, "then", n);
                        Connect(pick, "result", n, "object"); tail = once;
                    }
                    else
                    {
                        n.Actor = effect.Target == SimulationTarget.Selected ? "Target" : "Self";
                        if (n.Actor == "Target" && entry.Trigger != WorkTrigger.Use) throw new InvalidDataException("只有使用入口拥有选中目标。");
                        graph.Targeted |= n.Actor == "Target"; Connect(tail, "next", n); tail = n;
                    }
                }
            }
        }
        if (visited.Count != source.Nodes.Count) throw new InvalidDataException("请先连接或移除游离的原节点。");
        if (graph.Nodes.Count == 0) New("entry.Use");
        return graph;
    }
}
