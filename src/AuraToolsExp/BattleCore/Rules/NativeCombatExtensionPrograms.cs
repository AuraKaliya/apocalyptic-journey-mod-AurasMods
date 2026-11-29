using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeCombatExtensionPrograms
{
    public const string Prefix = "native:framework/extension/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static NativeFlowBuilder B() => new("native.extension.");
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>();
        foreach (var method in new[] { "PureChangeHp", "SetHp", "ChangeMaxHp", "Resurrection", "RemoveBuff", "RemoveAllBadBuff", "ChangePower", "ChangeMaxPower", "DrawCount", "RandomAddCard" })
        {
            var b = B(); b.Read("target", "executor", "status"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "target", "nil"); b.Branch("none", "targets"); b.Call(Prefix + method + "-one", "", "executor", "value"); b.Return();
            b.Label("targets"); b.Defer("clear-status", "executor"); b.Read("self", "executor", "Self"); b.Primitive("native.buff.script-valid-target", "valid", "self"); b.Branch("valid", "start"); b.Return();
            b.Label("start"); b.Primitive("native.buff.script-targets", "targets", "executor"); b.Primitive("native.skill-effect.career-arguments", "arguments", "value"); b.C("method", StateValue.Text(method)); b.I("payload", "payload", "executor", "arguments", "method"); b.Primitive("native.buff.script-event", "event", "self"); b.Emit("event", "nil", "payload"); b.C("index", StateValue.Int32(0));
            b.Label("loop"); b.Primitive("native.flow.more", "more", "targets", "index"); b.Branch("more", "target"); b.Return();
            b.Label("target"); b.Primitive("native.flow.at", "target", "targets", "index"); b.Primitive("native.buff.script-valid-target", "valid", "target"); b.Branch("valid", "execute"); b.Jump("next");
            b.Label("execute"); b.Write("executor", "status", "target"); b.I("payload", "payload", "executor", "arguments", "method"); b.Primitive("native.buff.script-event", "event", "target"); b.Emit("event", "nil", "payload"); b.Read("value", "arguments", "0"); b.I("route", "sent", "executor", "value", "method"); b.Branch("sent", "next"); b.Call(Prefix + method + "-one", "", "executor", "value");
            b.Label("next"); b.Increment("index"); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + method, "executor", "value"));
            b = B(); b.Read("owner", "executor", "status");
            if (method == "PureChangeHp" || method == "ChangeMaxHp")
            { b.I(method, "amount", "owner", "value"); b.Call(NativeVitalPrograms.Prefix + (method == "PureChangeHp" ? "hp" : "max-hp"), "", "owner", "amount"); }
            else if (method == "SetHp") { b.Primitive("native.scalar.text-to-int", "amount", "value"); b.Call(NativeVitalPrograms.Prefix + "hp", "", "owner", "amount"); }
            else if (method == "ChangeMaxPower") { b.I("is-player", "local", "owner"); b.Branch("local", "change"); b.Return(); b.Label("change"); b.I("max-power", "", "value"); }
            else if (method == "Resurrection") { b.Primitive("native.scalar.text-to-int", "amount", "value"); b.Call(NativeLifecyclePrograms.Prefix + "resurrect", "", "owner", "amount"); }
            else if (method == "RemoveBuff" || method == "RemoveAllBadBuff")
            {
                b.I(method, "buffs", "owner", "value"); b.C("index", StateValue.Int32(0)); b.Label("loop"); b.Primitive("native.flow.more", "more", "buffs", "index"); b.Branch("more", "buff"); b.Return();
                b.Label("buff"); b.Primitive("native.flow.at", "buff", "buffs", "index"); b.Call(NativeBuffPrograms.Prefix + "clear", "", "buff"); b.Increment("index"); b.Jump("loop");
            }
            else if (method == "ChangePower")
            {
                b.I("is-player", "local", "owner"); b.Branch("local", "change"); b.Return(); b.Label("change"); b.I("power", "negative", "value"); b.Branch("negative", "cost"); b.C("name", StateValue.Text("AddPower")); b.Jump("event");
                b.Label("cost"); b.C("name", StateValue.Text("CostPower")); b.Label("event"); b.Primitive("native.flow.event", "event", "owner", "name"); b.I("power-payload", "payload", "owner", "name"); b.C("nil", StateValue.Reference(0)); b.Emit("event", "nil", "payload");
                b.I("power-empty", "empty", "negative"); b.Branch("empty", "empty"); b.Return(); b.Label("empty"); b.C("name", StateValue.Text("NoPower")); b.Primitive("native.flow.event", "event", "owner", "name"); b.Emit("event", "nil", "nil");
            }
            else if (method == "DrawCount")
            {
                b.I("draw-valid", "valid", "owner", "value"); b.Branch("valid", "draw"); b.Return(); b.Label("draw"); b.Primitive("native.scalar.text-to-int", "count", "value"); b.I("draw-refill", "refill", "count"); b.Branch("refill", "refill"); b.Jump("request");
                b.Label("refill"); b.I("shuffle-event", "event"); b.C("nil", StateValue.Reference(0)); b.Emit("event", "nil", "nil"); b.Primitive("native.turn-card.shuffle"); b.Label("request"); b.Call(NativeTurnCardPrograms.Prefix + "draw", "", "owner", "count");
            }
            else if (method == "RandomAddCard") { b.I("random-card", "config", "owner", "value"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "config", "nil"); b.Branch("none", "done"); b.C("phase", StateValue.Text("InitScript")); b.Primitive("native.action.script", "program", "config", "phase"); b.DynamicCall("program", "config"); b.Label("done"); }
            b.Return(); result.Add(b.Build(Prefix + method + "-one", "executor", "value"));
        }
        var a = B(); a.I("spend", "paid", "executor", "base", "step"); a.Branch("paid", "buff"); a.Return("paid"); a.Label("buff"); a.I("popularity-buff", "buff", "executor"); a.C("nil", StateValue.Reference(0)); a.Equal("none", "buff", "nil"); a.Branch("none", "done"); a.I("popularity", "level"); a.Call(NativeBuffPrograms.Prefix + "set-level", "", "buff", "level"); a.Label("done"); a.I("refresh-skills"); a.Return("paid"); result.Add(a.Build(Prefix + "spend", "executor", "base", "step"));
        a = B(); a.I("blessings", "list"); a.Return("list"); result.Add(a.Build(Prefix + "blessings", "role"));
        a = B(); a.Primitive("native.collection.enumerator", "iterator", "list"); a.C("no", StateValue.Boolean(false)); a.C("yes", StateValue.Boolean(true));
        a.Label("loop"); a.Primitive("native.collection.move-next", "more", "iterator"); a.Branch("more", "item"); a.Return("no"); a.Label("item"); a.Primitive("native.collection.current", "item", "iterator"); a.Call(Prefix + "predicate", "match", "predicate", "item"); a.Branch("match", "match"); a.Jump("loop"); a.Label("match"); a.Return("yes"); result.Add(a.Build(Prefix + "any", "list", "predicate"));
        result.Add(new RuleProgram(Prefix + "predicate", new[] { "predicate", "item" }, new[] { new RuleInstruction(RuleCode.CallDelegate, "value", arguments:new[]{"predicate","item"}), new RuleInstruction(RuleCode.Invoke, "result", key:"native.extension.truth", arguments:new[]{"value"}), new RuleInstruction(RuleCode.Return, input:"result") }));
        a=B();a.Read("target","executor","status");a.C("nil",StateValue.Reference(0));a.Equal("indirect","target","nil");a.Branch("indirect","targets");a.Call(Prefix+"add-deck-one","","executor","definition","used");a.Return();
        a.Label("targets");a.Defer("clear-status","executor");a.Read("self","executor","Self");a.Primitive("native.buff.script-valid-target","valid","self");a.Branch("valid","start");a.Return();a.Label("start");a.Primitive("native.buff.script-targets","targets","executor");a.I("deck-arguments","arguments","definition","used");a.C("method",StateValue.Text("AddCardToDeckById"));a.I("payload","payload","executor","arguments","method");a.Primitive("native.buff.script-event","event","self");a.Emit("event","nil","payload");a.C("index",StateValue.Int32(0));
        a.Label("loop");a.Primitive("native.flow.more","more","targets","index");a.Branch("more","item");a.Return();a.Label("item");a.Primitive("native.flow.at","target","targets","index");a.Primitive("native.buff.script-valid-target","valid","target");a.Branch("valid","execute");a.Jump("next");
        a.Label("execute");a.Write("executor","status","target");a.I("payload","payload","executor","arguments","method");a.Primitive("native.buff.script-event","event","target");a.Emit("event","nil","payload");a.Read("definition","arguments","0");a.Read("used","arguments","1");a.I("deck-route","sent","executor","definition","used");a.Branch("sent","next");a.Call(Prefix+"add-deck-one","","executor","definition","used");a.Label("next");a.Increment("index");a.Jump("loop");a.Return();result.Add(a.Build(Prefix+"add-deck","executor","definition","used"));
        a=B();a.I("add-deck","card","executor","definition","used");a.C("nil",StateValue.Reference(0));a.Equal("none","card","nil");a.Branch("none","done");a.I("ui-present","show");a.Branch("show","init");a.Jump("cache");a.Label("init");a.C("phase",StateValue.Text("InitScript"));a.Primitive("native.action.script","program","card","phase");a.DynamicCall("program","card");a.Label("cache");a.I("cache-tag","","card");a.Label("done");a.Return();result.Add(a.Build(Prefix+"add-deck-one","executor","definition","used"));
        foreach(var kind in new[]{"Bless","Relic"})
        {
            a=B();a.C("kind",StateValue.Text(kind));a.I("random-pool","choices","kind","count");a.C("index",StateValue.Int32(0));
            a.Label("loop");a.Primitive("native.flow.more","more","choices","index");a.Branch("more","item");a.Return();a.Label("item");a.Primitive("native.flow.at","choice","choices","index");a.Read("definition","choice","definition");
            if(kind=="Bless")a.Call(NativeSkillEffectsPrograms.Prefix+"add-blessing","","definition");
            else a.Call(Prefix+"add-unarmed","","definition");
            a.Increment("index");a.Jump("loop");a.Return();result.Add(a.Build(Prefix+"RandomAdd"+kind,"count"));
        }
        a=B();a.I("unarmed-create","config","definition");a.C("phase",StateValue.Text("OwnScript"));a.Primitive("native.action.script","program","config","phase");a.DynamicCall("program","config");a.I("relic-own-finish","","config");a.I("equip-allowed","allowed","config");a.Branch("allowed","schedule");a.Jump("notify");
        a.Label("schedule");a.I("relic-context","context","config");a.C("entry",StateValue.Symbol(Prefix+"auto-equip"));a.C("nil",StateValue.Reference(0));a.C("no",StateValue.Boolean(false));a.Event("task-spawn-inline","task","entry","context","nil","no","context");
        a.Label("notify");a.C("property",StateValue.Text("WithoutArmedRelicList"));a.Call(NativeRoleWatchers.NotifyProgram,"","property");a.Return();result.Add(a.Build(Prefix+"add-unarmed","definition"));
        a=B();a.Yield("context");a.Read("config","context","config");a.I("equip-allowed","allowed","config");a.Branch("allowed","equip");a.Return();a.Label("equip");a.I("equip-move","","config");a.C("property",StateValue.Text("WithoutArmedRelicList"));a.Call(NativeRoleWatchers.NotifyProgram,"","property");a.C("event",StateValue.Text("RelicAdd"));a.C("nil",StateValue.Reference(0));a.Emit("event","nil","nil");a.C("property",StateValue.Text("relicList"));a.Call(NativeRoleWatchers.NotifyProgram,"","property");a.Return();result.Add(a.Build(Prefix+"auto-equip","context"));
        a=B();a.Label("scan");a.I("dirty-relic-views","views");a.C("index",StateValue.Int32(0));a.Label("loop");a.Primitive("native.flow.more","more","views","index");a.Branch("more","view");a.I("relic-dirty","dirty");a.Branch("dirty","scan");a.Return();
        a.Label("view");a.Primitive("native.flow.at","view","views","index");a.I("old-relic-views","old","view");a.C("oldIndex",StateValue.Int32(0));a.Label("old-loop");a.Primitive("native.flow.more","more","old","oldIndex");a.Branch("more","old");a.Jump("configs");
        a.Label("old");a.Primitive("native.flow.at","oldView","old","oldIndex");a.I("old-view-owner","nativeOwner","oldView");a.Event("clear-native-owner","","nativeOwner");a.Increment("oldIndex");a.Jump("old-loop");
        a.Label("configs");a.I("relic-configs","configs");a.Primitive("native.collection.enumerator","configIterator","configs");a.Label("config-loop");a.Primitive("native.collection.move-next","more","configIterator");a.Branch("more","config");a.I("relic-view-finish","","view");a.Increment("index");a.Jump("loop");
        a.Label("config");a.Primitive("native.collection.current","config","configIterator");a.I("relic-view-add","","view","config");a.I("has-init","hasInit","config");a.Branch("hasInit","init");a.Jump("config-loop");a.Label("init");a.C("phase",StateValue.Text("InitScript"));a.Primitive("native.action.script","program","config","phase");a.DynamicCall("program","config");a.Jump("config-loop");a.Return();result.Add(a.Build(Prefix+"refresh-relics"));
        // The native method captures the initial buff level once. The callback may
        // suspend, mutate/remove the buff, or reenter; its loop state belongs to this frame.
        a = B(); a.I("repeat-count", "count", "executor", "buffId", "callback"); a.C("index", StateValue.Int32(0));
        a.Label("loop"); a.I("repeat-more", "more", "index", "count"); a.Branch("more", "invoke"); a.Return();
        a.Label("invoke"); a.Delegate("", "callback"); a.Increment("index"); a.Jump("loop"); a.Return();
        result.Add(a.Build(Prefix + "repeat-buff", "executor", "buffId", "callback"));
        a = B(); a.C("nil", StateValue.Reference(0)); a.Emit("name", "nil", "nil"); a.Return(); result.Add(a.Build(Prefix + "emit-global", "name"));
        return result.ToArray();
    }
}
