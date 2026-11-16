using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>RoleTable's ordered multicast subscriptions, distinct from EventCenter owner groups.</summary>
public static class NativeRoleWatchers
{
    public const string HandlerDefinition = "native:PropertyHandler";
    public const string Subscriptions = "watcher/subscriptions";
    public const string NotifyProgram = "native:framework/role/notify";
    public const string TopBarComplete = "native:framework/role/topbar-complete";
    public const string TopBarFlush = "native:framework/role/topbar-flush";
    public const string TopBarContext = "aura:topbar-refresh-context/v1";
    public static string? PropertyField(string property) => property switch {
        "San" => "role/san", "MaxSan" => "role/maxSan", "Money" => "role/money",
        "Reward" or "sumFeat" or "CardCount" or "CardBottomCount" or "CardTopCount" or "MainVarUpperBound" or "SecondaryVarUpperBound" or "OtherVarUpperBound" => "role/" + property,
        _ => null
    };
    public static void Clear(SnapshotBuilder state, long executor)
    {
        var owner = state.Entities[executor]; var count = owner.Fields["handlers/count"].AsInt32();
        if (!owner.Fields.TryGetValue("handlers/items", out var inventory))
        { if (count == 0) return; throw new NotSupportedException("Nonempty property handlers require captured identities."); }
        var handlers = inventory.AsReferences(); if (handlers.Count != count) throw new InvalidOperationException("Property handler inventory differs from its count.");
        var role = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        if (handlers.Count != 0)
        {
            if (!role.Fields.TryGetValue(Subscriptions, out var value)) throw new NotSupportedException("RoleTable subscriptions were not captured.");
            var subscriptions = value.AsReferences().ToList();
            foreach (var handler in handlers)
            {
                if (state.Entities[handler].Definition != HandlerDefinition) throw new NotSupportedException("Unbound property handler identity.");
                var index = subscriptions.LastIndexOf(handler); if (index >= 0) subscriptions.RemoveAt(index);
            }
            state.Entities[role.Id] = role.WithField(Subscriptions, StateValue.References(subscriptions));
        }
        state.Entities[executor] = owner.WithField("handlers/items", StateValue.References(Array.Empty<long>())).WithField("handlers/count", StateValue.Int32(0));
    }
    private static StateValue? Add(SnapshotBuilder state, IReadOnlyList<StateValue> arguments, string kind)
    {
        if (arguments.Count != 3) throw new ArgumentException("Invalid watcher registration.");
        var owner = state.Entities[arguments[0].AsReference()]; var role = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        if (!role.Fields.TryGetValue(Subscriptions, out var subscribed) || !owner.Fields.TryGetValue("handlers/items", out var inventory))
            throw new NotSupportedException("Property subscription inventories were not captured.");
        if (inventory.AsReferences().Count != owner.Fields["handlers/count"].AsInt32()) throw new InvalidOperationException("Property handler count differs.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, HandlerDefinition, role.Id, StateLifetime.Adventure,
            new Dictionary<string, StateValue> { ["property"] = arguments[1], ["argument"] = StateValue.Text(kind), ["action"] = arguments[2] });
        state.Entities[role.Id] = role.WithField(Subscriptions, StateValue.References(subscribed.AsReferences().Concat(new[] { id })));
        state.Entities[owner.Id] = owner.WithField("handlers/items", StateValue.References(inventory.AsReferences().Concat(new[] { id })))
            .WithField("handlers/count", StateValue.Int32(inventory.AsReferences().Count + 1)); return null;
    }
    public static IReadOnlyList<RuleProgram> Programs { get; } = new[] { Build(), BuildTopBarComplete(), BuildTopBarFlush() };
    private static RuleProgram BuildTopBarComplete()
    {
        var b = new NativeFlowBuilder("native.watchers."); b.I("topbar-consume", "view", "context"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "view", "nil");
        b.Branch("none", "done"); b.Call(TopBarFlush, "", "view"); b.Label("done"); b.Return(); return b.Build(TopBarComplete, "context");
    }
    private static RuleProgram BuildTopBarFlush()
    {
        var b = new NativeFlowBuilder("native.watchers."); b.I("topbar-begin", "alive", "view"); b.Branch("alive", "flush"); b.Return();
        b.Label("flush"); b.Read("relic", "view", "relicDirty"); b.Branch("relic", "relic"); b.Jump("finish");
        b.Label("relic"); b.Call(NativeCombatExtensionPrograms.Prefix + "refresh-relics"); b.Label("finish"); b.I("topbar-finish", "", "view"); b.Return(); return b.Build(TopBarFlush, "view");
    }
    private static void ScheduleTopBar(SnapshotBuilder state, long view)
    {
        if (state.Entities[view].Fields["topBarRefreshScheduled"].AsBoolean()) return;
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        var context = CilHeap.Next(state);
        state.Entities[context] = new StateEntity(context, EntityKind.PendingEffect, TopBarContext, view, StateLifetime.Continuation,
            new Dictionary<string, StateValue> { ["actor"] = StateValue.Reference(view), ["kind"] = StateValue.Text("topbar") });
        var promise = NativePromiseLifetime.RentDelay(state, context, battle.Fields["flow/pool/NextFrame"].AsReference(), NativeDelayKind.NextFrame, battle.Fields["clock/frame"].AsInt32());
        state.Entities[promise] = state.Entities[promise].WithField("cancellation", StateValue.Reference(0));
        state.Entities[context] = state.Entities[context].WithField("source", StateValue.Reference(promise)).WithField("token", StateValue.Int32(NativeTaskCompletion.Version(state, promise)));
        var callback = NativeTaskCompletion.CreateCallback(state, context, Programs.Single(p => p.Id == TopBarComplete));
        NativeTaskCompletion.OnCompleted(state, promise, NativeTaskCompletion.Version(state, promise), callback);
        NativePlayerLoop.Add(state, battle.Fields["flow/updateRunner"].AsReference(), promise);
        state.Entities[view] = state.Entities[view].WithField("topBarRefreshScheduled", StateValue.Boolean(true));
    }
    private static RuleProgram Build()
    {
        var b=new NativeFlowBuilder("native.watchers.");b.I("snapshot","handlers");b.Count("count","handlers");b.C("index",StateValue.Int32(0));b.Label("loop");b.Equal("done","index","count");b.Branch("done","done");b.Label("handler");b.I("at","handler","handlers","index");b.I("matches","matches","handler","property");b.Branch("matches","matches");b.Jump("next");b.Label("matches");b.I("native","handled","handler","property");b.Branch("handled","native");b.Read("callback","handler","action");b.I("has-argument","hasArgument","handler");b.Branch("hasArgument","argument");b.Delegate("","callback");b.Jump("next");b.Label("argument");b.I("value","value","handler");b.Delegate("","callback","value");b.Jump("next");b.Label("native");b.I("needs-adventure-ui","schedule","handler");b.Branch("schedule","schedule");b.Jump("next");b.Label("schedule");b.Call(NativeAdventureUiPrograms.Prefix+"schedule","","handler");b.Label("next");b.Increment("index");b.Jump("loop");b.Label("done");b.Return();return b.Build(NotifyProgram,"property");
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new Dictionary<string, RulePrimitive> {
        ["native.watchers.topbar-consume"] = (s,a) => { var row=s.Entities[a[0].AsReference()]; var result=NativePromiseLifetime.GetResult(s,row.Fields["source"].AsReference(),checked((short)row.Fields["token"].AsInt32())); if(result.Status!=NativeTaskStatus.Succeeded)throw new InvalidOperationException("TopBar NextFrame did not complete successfully.");return row.Fields["actor"]; },
        ["native.watchers.topbar-begin"] = (s,a) => { var view=s.Entities[a[0].AsReference()]; var alive=!view.Fields["destroyed"].AsBoolean(); view=view.WithField("topBarRefreshScheduled",StateValue.Boolean(false)).WithField("sanDirty",StateValue.Boolean(false)); if(!alive)foreach(var flag in new[]{"moneyDirty","varsDirty","relicDirty"})view=view.WithField(flag,StateValue.Boolean(false));s.Entities[view.Id]=view;return StateValue.Boolean(alive); },
        ["native.watchers.topbar-finish"] = (s,a) => { var id=a[0].AsReference();s.Entities[id]=s.Entities[id].WithField("moneyDirty",StateValue.Boolean(false)).WithField("varsDirty",StateValue.Boolean(false));return null; },
        ["native.watchers.needs-adventure-ui"]=(s,a)=>StateValue.Boolean(TopBar(s,s.Entities[a[0].AsReference()]).Definition=="native:ShopUI"),
        ["native.watchers.add"] = (s, a) => Add(s, a, "none"),
        ["native.watchers.add-int"] = (s, a) => Add(s, a, "int"),
        ["native.watchers.snapshot"] = (s, a) => s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields[Subscriptions],
        ["native.watchers.at"] = (s, a) => StateValue.Reference(a[0].AsReferences()[a[1].AsInt32()]),
        ["native.watchers.matches"] = (s, a) => {
            var handler = s.Entities[a[0].AsReference()];
            if (handler.Definition != HandlerDefinition) throw new NotSupportedException("Unbound RoleTable PropertyChanged subscriber.");
            if (!handler.Fields.TryGetValue("property", out var property)) { _ = TopBar(s, handler); return StateValue.Boolean(true); }
            if (property.Kind == StateValueKind.EntityReference && property.AsReference() == 0) return StateValue.Boolean(a[1].Kind == StateValueKind.EntityReference && a[1].AsReference() == 0);
            return StateValue.Boolean(a[1].Kind == StateValueKind.Text && property.AsText() == a[1].AsText()); },
        ["native.watchers.native"] = (s, a) => {
            var handler = s.Entities[a[0].AsReference()]; if (handler.Fields.ContainsKey("property")) return StateValue.Boolean(false);
            var target = TopBar(s, handler);if(target.Definition=="native:ShopUI"){s.Entities[target.Id]=target.WithField("shopBackpackDirty",StateValue.Boolean(true));return StateValue.Boolean(true);} var property = NativeCilPrimitives.Text(a[1]);
            var flag = property switch { "San" or "MaxSan" => "sanDirty", "Money" => "moneyDirty", "VarsMap" => "varsDirty", "relicList" => "relicDirty", _ => null };
            if (flag != null) { s.Entities[target.Id] = target.WithField(flag, StateValue.Boolean(true)); ScheduleTopBar(s, target.Id); }
            return StateValue.Boolean(true); },
        ["native.watchers.has-argument"] = (s, a) => StateValue.Boolean(s.Entities[a[0].AsReference()].Fields["argument"].AsText() != "none"),
        ["native.watchers.value"] = (s, a) => {
            var handler = s.Entities[a[0].AsReference()]; var role = s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
            var field = PropertyField(handler.Fields["property"].AsText()) ?? throw new NotSupportedException("Unbound RoleTable property getter.");
            if (!role.Fields.TryGetValue(field, out var value)) throw new NotSupportedException("Observed role property was not captured.");
            var text = value.Kind == StateValueKind.Int32 ? value.AsInt32().ToString(CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText())) : value.AsText();
            return handler.Fields["argument"].AsText() switch { "int" => StateValue.Int32(int.Parse(text, CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText()))), "string" => StateValue.Text(text), _ => throw new NotSupportedException("Unbound watcher argument type.") }; }
    };
    private static StateEntity TopBar(SnapshotBuilder state, StateEntity handler)
    {
        if (!handler.Fields.TryGetValue("callback", out var reference)) throw new NotSupportedException("Native property callback is not captured.");
        var callback = state.Entities[reference.AsReference()];
        if (callback.Definition != "native:Delegate" || callback.Fields["assembly"].AsText() != "Witch" || !new[]{"Witch.UI.Window.TopBarUI.OnRoleTableChanged","Witch.UI.Window.ShopUI.OnRoleTableChanged"}.Contains(callback.Fields["method"].AsText()))
            throw new NotSupportedException("Unbound native property subscriber.");
        var target = state.Entities[callback.Fields["target"].AsReference()];
        if (target.Definition != "native:TopBarUI"&&target.Definition!="native:ShopUI") throw new NotSupportedException("Top-bar observer state was not captured."); return target;
    }
}
