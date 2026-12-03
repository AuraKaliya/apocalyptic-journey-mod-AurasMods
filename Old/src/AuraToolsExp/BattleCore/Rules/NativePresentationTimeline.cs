using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Owned completion/kill fences for the declared game presentation recipes. Geometry is a separate projection.</summary>
public static class NativePresentationTimeline
{
    public const string Definition = "aura:presentation-fence/v1";
    public const string Root = "flow/presentation";
    public const string Prefix = "native:framework/presentation/";
    public static IReadOnlyList<RuleProgram> Programs { get; } = Build();
    public static long Request(SnapshotBuilder state, long owner, string recipe, float duration, string completion, bool unscaled = false)
    {
        if (!state.Entities.ContainsKey(owner) || duration < 0 || float.IsNaN(duration) || float.IsInfinity(duration)) throw new ArgumentException("Invalid presentation recipe.");
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, Definition, owner, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["recipe"] = StateValue.Symbol(recipe), ["program"] = StateValue.Text(completion), ["duration"] = StateValue.Float32(duration), ["elapsed"] = StateValue.Float32(0),
            ["unscaled"] = StateValue.Boolean(unscaled), ["unscaledElapsed"] = StateValue.Float32(0), ["timeout"] = StateValue.Float32(0), ["active"] = StateValue.Boolean(true), ["killed"] = StateValue.Boolean(false), ["delivered"] = StateValue.Boolean(false), ["killProgram"] = StateValue.Text("") });
        NativeTaskCompletion.Initialize(state, id, StateValue.Reference(0));
        state.Entities[battle.Id] = battle.WithField(Root, StateValue.References(Read(state).Concat(new[] { id }))); return id;
    }
    public static IReadOnlyList<long> Read(SnapshotBuilder state)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        return battle.Fields.TryGetValue(Root, out var values) ? values.AsReferences() : Array.Empty<long>();
    }
    public static void KillOwner(SnapshotBuilder state, long owner, string? recipePrefix = null)
    {
        foreach (var id in Read(state).Where(id => state.Entities[id].OwnerId == owner && (recipePrefix == null || state.Entities[id].Fields["recipe"].AsText().StartsWith(recipePrefix, StringComparison.Ordinal))).ToArray())
        { var row = state.Entities[id]; if (row.Fields["active"].AsBoolean() && !row.Fields["delivered"].AsBoolean()) state.Entities[id] = row.WithField("killed", StateValue.Boolean(true)); }
    }
    private static RuleProgram[] Build()
    {
        var b = new NativeFlowBuilder("native.presentation."); b.I("snapshot", "items"); b.C("index", StateValue.Int32(0)); b.C("nil", StateValue.Reference(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "items", "index"); b.Branch("more", "item"); b.Return();
        b.Label("item"); b.Primitive("native.flow.at", "item", "items", "index"); b.I("step", "ready", "item", "delta", "unscaled"); b.Branch("ready", "ready"); b.Jump("next");
        b.Label("ready"); b.I("program", "program", "item"); b.I("has-program", "call", "program"); b.Branch("call", "call"); b.Jump("complete");
        b.Label("call"); b.I("owner", "owner", "item"); b.DynamicCall("program", "owner");
        b.Label("complete"); b.I("complete", "invocation", "item"); b.Equal("none", "invocation", "nil"); b.Branch("none", "next"); b.Call(NativeAsyncPrograms.Prefix + "completion", "", "invocation");
        b.Label("next"); b.Increment("index"); b.Jump("loop"); b.Return();
        return new[] { b.Build(Prefix + "tick", "delta", "unscaled") };
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new[] { "snapshot", "step", "program", "has-program", "owner", "complete" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.presentation." + key, (state, args) => Apply(state, key, args)));
    private static StateValue? Apply(SnapshotBuilder state, string operation, IReadOnlyList<StateValue> args)
    {
        if (operation == "snapshot") return StateValue.References(Read(state));
        if (operation == "has-program") return StateValue.Boolean(args[0].AsText().Length != 0);
        var id = args[0].AsReference(); var row = state.Entities[id];
        if (row.Definition != Definition) throw new NotSupportedException("Unknown presentation fence.");
        switch (operation)
        {
            case "step":
                if (row.Fields["delivered"].AsBoolean()) return StateValue.Boolean(false);
                var elapsed = row.Fields["elapsed"].AsFloat32() + args[row.Fields["unscaled"].AsBoolean() ? 2 : 1].AsFloat32();
                var unscaled = row.Fields["unscaledElapsed"].AsFloat32() + args[2].AsFloat32(); var timeout = row.Fields["timeout"].AsFloat32();
                if(row.Fields["recipe"].AsText()=="dice-text")NativeDicePresentation.Step(state,row,elapsed);
                var ready = row.Fields["killed"].AsBoolean() || elapsed >= row.Fields["duration"].AsFloat32() ||
                    (timeout > 0 || row.Fields.TryGetValue("timeoutEnabled", out var enabled) && enabled.AsBoolean()) && unscaled >= timeout;
                state.Entities[id] = row.WithField("elapsed", StateValue.Float32(elapsed)).WithField("unscaledElapsed", StateValue.Float32(unscaled)).WithField("active", StateValue.Boolean(!ready)); return StateValue.Boolean(ready);
            case "program": return row.Fields["killed"].AsBoolean() ? row.Fields["killProgram"] : row.Fields["program"];
            case "owner": return StateValue.Reference(row.OwnerId);
            case "complete":
                if (row.Fields["delivered"].AsBoolean() || row.Fields["active"].AsBoolean()) throw new InvalidOperationException("Presentation completion is stale or premature.");
                state.Entities[id] = row.WithField("delivered", StateValue.Boolean(true));
                var invocation = NativeTaskCompletion.TrySet(state, id, row.Fields["killed"].AsBoolean() ? NativeTaskStatus.Cancelled : NativeTaskStatus.Succeeded, StateValue.Reference(0)).Invocation;
                var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
                state.Entities[battle.Id] = battle.WithField(Root, StateValue.References(Read(state).Where(work => work != id)));
                // Awaiters and callback invocations retain the completed source
                // until consumption; the active presentation list no longer owns it.
                return StateValue.Reference(invocation);
            default: throw new NotSupportedException(operation);
        }
    }
}
