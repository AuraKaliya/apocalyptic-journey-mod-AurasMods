using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

/// <summary>Native capture surface at a drained player boundary. Async ownership has a separate comparison.</summary>
internal static class NativeMechanicalSurface
{
    private static readonly HashSet<string> AdapterFields = new HashSet<string>(StringComparer.Ordinal) {
        "flow/admitted", "flow/boredToken", "flow/chatToken", "flow/configToken", "flow/destroyToken", "flow/cancellationBucket", "flow/cancellationBuckets",
        "flow/pool/AutoReset", "flow/pool/Frames", "flow/pool/NextFrame", "flow/pool/Scaled", "flow/pool/Unscaled", "flow/updateRunner",
        "grave/enterDuration", "grave/prefabAvailable", "grave/reviveDuration", "rule/async/frame-schedule", "rule/async/pools", "rule/async/runners", "rule/async/yielders",
        "enemy/spawnStatusBarX", "enemy/spawnStatusBarY",
        "turn/resumeIndex", "turn/resumeOrder", "rule/coroutines", "rule/coroutine-next-frame", "flow/unity-ready",
        "rule/async/invocations",
        "flow/presentation",
        "simulation/basic-action/tracePages", "simulation/basic-action/afterHit", "simulation/basic-action/dirty", "simulation/basic-action/presentationUnityDraws"
    };
    internal static BattleSnapshot Project(BattleSnapshot snapshot)
    {
        var state = snapshot.Fork(); var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        foreach (var key in new[] { "simulation/basic-action/afterHit", "simulation/basic-action/dirty" })
            if (battle.Fields.TryGetValue(key, out var queue) && queue.AsReferences().Count != 0) throw new InvalidOperationException("Undrained action obligations cannot be projected away.");
        if (battle.Fields.TryGetValue("simulation/basic-action/presentationUnityDraws", out var draws) && draws.AsInt32() != 0)
            throw new InvalidOperationException("Unconsumed shared RNG cannot be projected away.");
        if (battle.Fields.TryGetValue(NativeUnityCoroutineQueue.Root, out var ready) && ready.AsReferences().Count != 0 || NativeCoroutineState.HasBlockingWork(state) || NativeCommandQueue.Read(state).Count != 0)
            throw new InvalidOperationException("A foreground continuation is still pending at the comparison boundary.");
        bool Pool(string key, StateValue value) => key.StartsWith("rule/random-pool/", StringComparison.Ordinal) && value.Kind == StateValueKind.EntityReference &&
            state.Entities[value.AsReference()].Definition == "aura:native-random-pool/v1" && state.Entities[value.AsReference()].Fields["hash"].AsText() == key.Substring("rule/random-pool/".Length);
        state.Entities[battle.Id] = new StateEntity(battle.Id, battle.Kind, battle.Definition, battle.OwnerId, battle.Lifetime,
            battle.Fields.Where(p => !AdapterFields.Contains(p.Key) && !Pool(p.Key, p.Value)));
        var control = state.Entities.Values.Single(e => e.Kind == EntityKind.ControlBudget);
        state.Entities[control.Id] = new StateEntity(control.Id, control.Kind, control.Definition, control.OwnerId, control.Lifetime, control.Fields.Where(p => p.Key != "rule/coroutine-next-frame"));
        if (battle.Fields.TryGetValue("rule/async/invocations", out var invocations) && invocations.AsReferences().Count != 0)
            throw new InvalidOperationException("Unfinished completion callbacks cannot be projected away.");
        if (NativePresentationTimeline.Read(snapshot.Fork()).Any(id => !state.Entities[id].Fields["delivered"].AsBoolean()))
            throw new InvalidOperationException("Unfinished presentation fences cannot be projected away.");
        // OtherObj.UpdataActionShow -> Description.Highlight -> TextTranslator.Translate
        // mutates only the tooltip keyword list's enumeration version. Keep its
        // items and aliases; reject exclusion if any other consumer holds the list.
        foreach (var list in snapshot.Entities.Where(e => e.Definition == NativeCollections.List && e.Fields.ContainsKey("version")))
        {
            if (snapshot.Entities.Any(e => e.OwnerId == list.Id || e.Fields.Values.Any(v => v.Kind == StateValueKind.ReferenceList && v.AsReferences().Contains(list.Id)))) continue;
            if (!list.Fields.TryGetValue("items", out var items) || items.AsReferences().Any(id => state.Entities[id].Definition != "aura:string-cell/v1")) continue;
            var owners = snapshot.Entities.SelectMany(e => e.Fields.Where(p => p.Value.Kind == StateValueKind.EntityReference && p.Value.AsReference() == list.Id)
                .Select(p => new { entity = e, field = p.Key })).ToArray();
            if (owners.Length == 0 || owners.Any(o => o.field != "keywords" || o.entity.Definition != "native:Closure" ||
                !o.entity.Fields.TryGetValue("type", out var type) || type.AsText() != "Witch.UI.KeywordDisplay+<>c__DisplayClass21_0")) continue;
            bool NativeText(StateEntity closure, string field)
            {
                if (!closure.Fields.TryGetValue(field, out var reference) || !state.Entities.TryGetValue(reference.AsReference(), out var callback)) return false;
                return callback.Definition == "native:Delegate" && callback.Fields["assembly"].AsText() == "Witch" &&
                    callback.Fields["method"].AsText().StartsWith("OtherObj+<>c__DisplayClass56_0.<UpdataActionShow>", StringComparison.Ordinal);
            }
            if (owners.All(o => NativeText(o.entity, "localiedTitle") && NativeText(o.entity, "localizedContent")))
                state.Entities[list.Id] = list.WithField("version", StateValue.Int32(0));
        }
        NativeSnapshotReachability.Collect(state);
        return state.Build();
    }
}
