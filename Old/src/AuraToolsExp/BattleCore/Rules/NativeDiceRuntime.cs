using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeDiceRuntime
{
    public const string Wrapper = "native:DiceWrapper";
    public const string Die = "native:Dice";
    public const string Result = "native:DiceState";
    public const string Multicast = "aura:multicast-delegate/v1";
    public const string Empty = "aura:dice-empty-callback/v1";
    public static long CreateWrapper(SnapshotBuilder state,string alias,string type,int minimum,int maximum,string callbackType)
    {
        if(!state.RandomAliases.ContainsKey(alias))throw new NotSupportedException("Dice cursor alias is absent.");var battle=state.Entities.Values.Single(e=>e.Kind==EntityKind.Battle).Id;
        var die=CilHeap.Next(state);state.Entities[die]=new StateEntity(die,EntityKind.StateBlock,Die,battle,StateLifetime.Instance,new Dictionary<string,StateValue>{["alias"]=StateValue.Text(alias),["type"]=StateValue.Text(type),["min"]=StateValue.Int32(minimum),["max"]=StateValue.Int32(maximum)});
        long empty;if(state.Entities[battle].Fields.TryGetValue("dice/constructorCallback",out var cached))empty=cached.AsReference();else{empty=CilHeap.Next(state);state.Entities[empty]=new StateEntity(empty,EntityKind.StateBlock,Empty,0,StateLifetime.Instance,new Dictionary<string,StateValue>{["delegateType"]=StateValue.Text(callbackType),["noOp"]=StateValue.Boolean(true)});state.Entities[battle]=state.Entities[battle].WithField("dice/constructorCallback",StateValue.Reference(empty));}
        var wrapper=CilHeap.Next(state);state.Entities[wrapper]=new StateEntity(wrapper,EntityKind.StateBlock,Wrapper,battle,StateLifetime.Instance,new Dictionary<string,StateValue>{["dice"]=StateValue.Reference(die),["OnRoll"]=StateValue.Reference(empty),["callbackType"]=StateValue.Text(callbackType),["result"]=StateValue.Reference(0)});return wrapper;
    }
    public static IReadOnlyList<long> InvocationList(SnapshotBuilder state, long callback)
    {
        if (callback == 0) return Array.Empty<long>(); var row = state.Entities[callback];
        if (row.Definition == Multicast) return row.Fields["items"].AsReferences().SelectMany(id => InvocationList(state, id)).ToArray();
        if (row.Definition == "native:Delegate" && row.Fields.TryGetValue("invocation", out var parts)) return parts.AsReferences().SelectMany(id => InvocationList(state, id)).ToArray();
        return new[] { callback };
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new[] { "get-check", "get-default", "get-callback", "set-callback", "combine", "state", "value", "bonus", "copy", "with-range", "direct-roll", "check-event", "has-event", "callbacks", "sample", "is-check", "icon", "store-result", "reset-callbacks", "no-op" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.dice." + key, (s, a) => Apply(s, key, a)));
    private static StateValue Apply(SnapshotBuilder state, string key, IReadOnlyList<StateValue> a)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var role = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        StateEntity Object(long id, string kind) { var row = state.Entities[id]; if (row.Definition != kind) throw new NotSupportedException("Unexpected native dice object."); return row; }
        void Set(long id, string field, StateValue value) => state.Entities[id] = state.Entities[id].WithField(field, value);
        long Allocate(string kind, IReadOnlyDictionary<string, StateValue> fields) { var id = CilHeap.Next(state); state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, kind, battle.Id, StateLifetime.Instance, fields); return id; }
        long Dice(long wrapper) => Object(wrapper, Wrapper).Fields["dice"].AsReference();
        long Roll(long die)
        {
            var row = Object(die, Die); var check = row.Fields["type"].AsText() == "Check";
            if (!check && row.Fields["type"].AsText() != "Default") throw new NativeRuleFaultException("Unknown dice type.");
            var value = NativeDiceState.Roll(state, row.Fields["alias"].AsText(), row.Fields["min"].AsInt32(), row.Fields["max"].AsInt32(), !check);
            var bonus = check ? (battle.Fields["fight/present"].AsBoolean() && battle.Fields["fight/fightType"].AsInt64() != 0 ? battle.Fields["temporaryAttributes/Lucky"].AsInt32() : role.Fields["role/vars/Lucky"].AsInt32()) : 0;
            return Allocate(Result, new Dictionary<string, StateValue> { ["Value"] = StateValue.Int32(unchecked(value + bonus)), ["Bonus"] = StateValue.Int32(bonus) });
        }
        void Icon(long wrapper, long result, StateValue target)
        {
            var die = Object(Dice(wrapper), Die); var value = Object(result, Result);
            Set(battle.Id, "diceIcon/min", die.Fields["min"]); Set(battle.Id, "diceIcon/max", die.Fields["max"]); Set(battle.Id, "diceIcon/value", value.Fields["Value"]); Set(battle.Id, "diceIcon/bonus", value.Fields["Bonus"]);
            if (target.Kind == StateValueKind.Int32) Set(battle.Id, "diceIcon/target", StateValue.Text(target.AsInt32().ToString(System.Globalization.CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText()))));
            Set(battle.Id, "diceIcon/rolling", StateValue.Boolean(die.Fields["type"].AsText() == "Check"));
            if(die.Fields["type"].AsText()=="Check")NativeDicePresentation.Begin(state,value.Fields["Value"].AsInt32(),value.Fields["Bonus"].AsInt32());
        }
        switch (key)
        {
            case "get-check":return battle.Fields["dice/check"];
            case "get-default":var existing=battle.Fields["dice/default"];return existing.AsReference()!=0?existing:StateValue.Reference(CreateWrapper(state,"map","Default",battle.Fields["randomAlias/map/min"].AsInt32(),battle.Fields["randomAlias/map/max"].AsInt32(),battle.Fields["dice/callbackType"].AsText()));
            case "get-callback": return Object(a[0].AsReference(), Wrapper).Fields["OnRoll"];
            case "set-callback": Set(a[0].AsReference(), "OnRoll", a[1]); return StateValue.Reference(0);
            case "combine":
                if (a[0].AsReference() == 0) return a[1]; if (a[1].AsReference() == 0) return a[0];
                var left = state.Entities[a[0].AsReference()]; var right = state.Entities[a[1].AsReference()];
                if (left.Fields["delegateType"].AsText() != right.Fields["delegateType"].AsText()) throw new NativeRuleFaultException("Delegates must be of the same type.", typeof(ArgumentException).FullName!);
                return StateValue.Reference(Allocate(Multicast, new Dictionary<string, StateValue> { ["delegateType"] = left.Fields["delegateType"], ["items"] = StateValue.References(InvocationList(state, left.Id).Concat(InvocationList(state, right.Id))) }));
            case "state": return StateValue.Reference(Allocate(Result, new Dictionary<string, StateValue> { ["Value"] = a[0], ["Bonus"] = a[1] }));
            case "value": return Object(a[0].AsReference(), Result).Fields["Value"];
            case "bonus": return Object(a[0].AsReference(), Result).Fields["Bonus"];
            case "copy": var source = Object(a[0].AsReference(), Result); _ = Object(a[1].AsReference(), Result); Set(a[1].AsReference(), "Value", source.Fields["Value"]); Set(a[1].AsReference(), "Bonus", source.Fields["Bonus"]); return StateValue.Reference(0);
            case "with-range":
                var basis = Object(Dice(a[0].AsReference()), Die); if (basis.Fields["type"].AsText() == "Check") throw new NativeRuleFaultException("Check dice can't set range");
                return StateValue.Reference(Allocate(Die, new Dictionary<string, StateValue> { ["type"] = basis.Fields["type"], ["alias"] = basis.Fields["alias"], ["min"] = a[1], ["max"] = a[2] }));
            case "direct-roll": return StateValue.Reference(Roll(a[0].AsReference()));
            case "check-event": return StateValue.Text(Object(Dice(a[0].AsReference()), Die).Fields["type"].AsText() == "Check" ? "OnDiceCheck" + state.Entities[battle.Fields["localPlayer"].AsReference()].Fields["unit/InstanceId"].AsText() : "");
            case "has-event": return StateValue.Boolean(a[0].AsText().Length != 0);
            case "callbacks": return StateValue.References(InvocationList(state, Object(a[0].AsReference(), Wrapper).Fields["OnRoll"].AsReference()));
            case "sample":return StateValue.Reference(Roll(Dice(a[0].AsReference())));
            case "is-check":return StateValue.Boolean(Object(Dice(a[0].AsReference()),Die).Fields["type"].AsText()=="Check");
            case "icon":Icon(a[0].AsReference(),a[1].AsReference(),a[2]);return StateValue.Reference(0);
            case "store-result": Set(a[0].AsReference(), "result", a[1]); return StateValue.Reference(0);
            case "reset-callbacks":
                if(!state.Entities[battle.Id].Fields.TryGetValue("dice/resetCallback",out var empty))
                {empty=StateValue.Reference(Allocate(Empty,new Dictionary<string,StateValue>{["delegateType"]=Object(a[0].AsReference(),Wrapper).Fields["callbackType"],["noOp"]=StateValue.Boolean(true)}));Set(battle.Id,"dice/resetCallback",empty);}
                Set(a[0].AsReference(), "OnRoll", empty); return StateValue.Reference(0);
            case "no-op": return StateValue.Boolean(state.Entities[a[0].AsReference()].Fields.TryGetValue("noOp", out var noop) && noop.AsBoolean());
            default: throw new NotSupportedException(key);
        }
    }
}
