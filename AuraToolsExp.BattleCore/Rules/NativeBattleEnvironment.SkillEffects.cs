using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> SkillEffectBindings => new[] {
        "create-blessing", "money", "money-audio", "money-achievement", "attribute-write", "attribute-blessings", "career-one", "career-arguments", "career-payload", "clear-status", "set-status-id", "payload-source", "money-callback", "add-int", "unit-id", "destroy-detached-view", "hp-payload", "hp-route", "negative", "negate",
        "get-Money", "get-Strength", "get-Perceive", "get-Lucky", "get-Wisdom", "get-TempStrength", "get-TempPerceive", "set-TempStrength", "set-TempPerceive", "attribute-special", "wisdom-present", "wisdom-bottom", "wisdom-top", "wisdom-reserve", "role-property", "selected-attributes", "attribute-value", "attribute-program"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.skill-effect." + key, (s, a) => new NativeBattleEnvironment(s, this).SkillEffectStep(key, a)));
    private IReadOnlyList<string> RoleSequence(string prefix)
    {
        if (!state.Entities[adventure].Fields.ContainsKey(prefix + "/chunks")) throw new NotSupportedException("Required role sequence was not captured: " + prefix);
        return Field(adventure, prefix + "/chunks").AsReferences().SelectMany(id => state.Entities[id].Fields.Where(p => p.Key.StartsWith("item/", StringComparison.Ordinal)).OrderBy(p => int.Parse(p.Key.Substring(5))).Select(p => p.Value.Kind==StateValueKind.Int32?p.Value.AsInt32().ToString(culture):p.Value.AsText())).ToArray();
    }
    private void AppendRoleSequence(string prefix, string value)
    {
        var count = Int(adventure, prefix + "/count"); var chunks = Field(adventure, prefix + "/chunks").AsReferences().ToList(); long chunk;
        if (count % 256 == 0)
        {
            chunk = CilHeap.Next(state); chunks.Add(chunk); state.Entities[chunk] = new StateEntity(chunk, EntityKind.StateBlock, "native:ScalarSequence", adventure, StateLifetime.Adventure,
                new Dictionary<string, StateValue> { ["offset"] = StateValue.Int32(count) }); Write(adventure, prefix + "/chunks", StateValue.References(chunks));
        }
        else chunk = chunks.Last();
        Write(chunk, "item/" + count % 256, StateValue.Text(value)); Write(adventure, prefix + "/count", StateValue.Int32(count + 1));
    }
    private StateValue? SkillEffectStep(string op, IReadOnlyList<StateValue> a)
    {
        if (op.StartsWith("get-", StringComparison.Ordinal))
        {
            var key = op.Substring(4); return key.StartsWith("Temp", StringComparison.Ordinal) ? Bool(battle, "fight/present") ? Field(battle, "temporaryAttributes/" + key.Substring(4)) : StateValue.Int32(0) : Field(adventure, key == "Money" ? "role/money" : "role/vars/" + key);
        }
        if (op.StartsWith("set-Temp", StringComparison.Ordinal))
        {
            if (Bool(battle, "fight/present"))
            {
                Write(battle, "temporaryAttributes/" + op.Substring(8), a[0]);
                // Native ChangeVar is an immediate display update; it does not enqueue PropertyChanged/NextFrame.

            }
            return null;
        }
        switch (op)
        {
            case "destroy-detached-view": Write(a[0].AsReference(), "destroyed", StateValue.Boolean(true)); return null;
            case "add-int": return StateValue.Int32(unchecked(a[0].AsInt32() + a[1].AsInt32()));
            case "unit-id": return Field(a[0].AsReference(), "unit/InstanceId");
            case "money-callback": return StateValue.Reference(CilHeap.CreateDelegate(state, programs[NativeSkillEffectsPrograms.Prefix + "blessing-win-money"], 0, 0));
            case "create-blessing":
                if (!Bool(battle, "role/blessingAddListenerExact") || !Bool(battle, "role/blessingItemsCaptured")) throw new NotSupportedException("The native blessing collection callback or item catalogue was not captured exactly.");
                var config = NewConfig(a[0].AsText(), "Bless", player, false);
                Write(adventure, "blessings", StateValue.References(Field(adventure, "blessings").AsReferences().Concat(new[] { config })));
                Write(adventure,"blessings/version",StateValue.Int32(unchecked(Int(adventure,"blessings/version")+1)));
                var key = "account/items/Bless/" + a[0].AsText(); Write(adventure, key, StateValue.Boolean(true));
                if (Field(battle, "fight/fightType").AsInt64() != 0 && !Bool(player, "unit/destroyed")) Write(Ref(config, "executor"), "Self", StateValue.Reference(player));
                return StateValue.Reference(config);
            case "money":
                var value = a[0].AsInt32(); var old = Int(adventure, "role/money"); if (value == old) return StateValue.Boolean(false);
                var wrapped = value < -1073741824 && old > 1073741823;
                var next = wrapped ? 2147483646L : value > old ? ((long)value - old) * Int(adventure, "role/MoneyMultiplier") / 100 + old : value;
                Write(adventure, "role/money", StateValue.Int32((int)Math.Max(0, Math.Min(2147483646L, next)))); Write(battle, "flow/moneyGained", StateValue.Boolean(wrapped || value > old)); return StateValue.Boolean(true);
            case "money-audio": if (Bool(battle, "flow/moneyGained")) Trace("presentation:money-gain"); return null;
            case "money-achievement":
                // RoleTable.set_Money runs OnMoneyChanged after its setter, including no-op writes.
                UpdateNativeAchievement("gold_1", Int(adventure, "role/money"), 10000);
                return null;
            case "attribute-write":
                var attribute = a[0].AsText(); var chosen = RoleSequence("role/chooseVars"); var position = chosen.ToList().IndexOf(attribute);
                var cap = Int(adventure, "role/" + (position < 0 ? "OtherVarUpperBound" : position == 0 ? "MainVarUpperBound" : "SecondaryVarUpperBound"));
                Write(adventure, "role/vars/" + attribute, StateValue.Int32(Math.Min(a[1].AsInt32(), cap)));
                return null;
            case "attribute-special":Write(adventure,"role/SpecialCount",StateValue.Int32(a[0].AsText()=="Strength"?1:a[0].AsText()=="Lucky"?2:a[0].AsText()=="Wisdom"?3:4));return null;
            case "wisdom-present":if(!state.Entities[battle].Fields.TryGetValue("mode/type",out var mode)||mode.AsText()=="")return StateValue.Boolean(false);if(mode.AsText()!="Witch.NormalMapManager")throw new NotSupportedException("Wisdom needs the owning mode's card-limit rule.");return StateValue.Boolean(true);
            case "wisdom-bottom":var bottom=13-Int(adventure,"role/vars/Wisdom")/5+(state.Entities[adventure].Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix+"ExCardBottom",out var extra)?NativeCombatNumbers.TextToInt(extra.AsText(),culture):0);var changed=Int(adventure,"role/CardBottomCount")!=bottom;Write(adventure,"role/CardBottomCount",StateValue.Int32(bottom));return StateValue.Boolean(changed);
            case "wisdom-top":var top=Math.Max(unchecked(Int(adventure,"role/vars/Wisdom")+18),Int(adventure,"role/CardBottomCount"));var updated=Int(adventure,"role/CardTopCount")!=top;Write(adventure,"role/CardTopCount",StateValue.Int32(top));return StateValue.Boolean(updated);
            case "wisdom-reserve":var useless=state.Entities[adventure].Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix+"UselessWis",out var flag)&&bool.TryParse(flag.AsText(),out var enabled)&&enabled;Write(adventure,"role/MaxAlCardCount",StateValue.Int32(useless?5:Int(adventure,"role/vars/Wisdom")/2+2));return null;
            case "role-property":var property="role/"+a[0].AsText();var different=Int(adventure,property)!=a[1].AsInt32();Write(adventure,property,a[1]);return StateValue.Boolean(different);
            case "selected-attributes":var attributes=new List<long>();foreach(var name in RoleSequence("role/chooseVars")){var node=CilHeap.Next(state);state.Entities[node]=new StateEntity(node,EntityKind.StateBlock,"aura:attribute-name/v1",adventure,StateLifetime.Continuation,new Dictionary<string,StateValue>{["key"]=StateValue.Text(name)});attributes.Add(node);}return StateValue.References(attributes);
            case "attribute-value":return Field(adventure,"role/vars/"+a[0].AsText());
            case "attribute-program":return StateValue.Symbol(NativeSkillEffectsPrograms.Prefix+"set-"+a[0].AsText());
            case "attribute-blessings":
                var contexts = new List<long>(); var amount = Int(adventure, "role/vars/" + a[0].AsText()); var special = Int(adventure, "role/SpecialCount");
                foreach (var threshold in new[] { 10, 20, 30, 40 })
                {
                    if (amount < threshold) break; var name = "blessing_" + (100 + 4 * (threshold / 10 - 1) + special);
                    if (RoleSequence("role/extraordinaryBlessings").Contains(name)) continue;
                    AppendRoleSequence("role/extraordinaryBlessings", name);
                    var context = CilHeap.Next(state); state.Entities[context] = new StateEntity(context, EntityKind.PendingEffect, "aura:attribute-blessing/v1", adventure, StateLifetime.Continuation,
                        new Dictionary<string, StateValue> { ["definition"] = StateValue.Text(name), ["flow/destroyToken"] = Field(battle, "flow/configToken") }); contexts.Add(context);
                }
                return StateValue.References(contexts);
            case "clear-status": Write(a[0].AsReference(), "status", StateValue.Reference(0)); return null;
            case "career-arguments":
                var arguments = CilHeap.Next(state); state.Entities[arguments] = new StateEntity(arguments, EntityKind.StateBlock, "native:ScriptArguments", 0, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["0"] = a[0], ["length"] = StateValue.Int32(1) }); return StateValue.Reference(arguments);
            case "negative": return StateValue.Boolean(a[0].AsInt32() < 0);
            case "negate": return StateValue.Int32(unchecked(-a[0].AsInt32()));
            case "hp-route": return StateValue.Boolean(TrySendOnline(a[0].AsReference(), "ChangeHp", new[] { NativeCilPrimitives.Text(a[1]) ?? throw new NullReferenceException() }));
            case "hp-payload": case "career-payload": return StateValue.Reference(EventPayloadState.Allocate(state, new RuleEventPayload("ScriptExecuteData", new[] { "ScriptExecuteData", "ISourceData", "System.ValueType", "System.Object" },
                new Dictionary<string, StateValue> { ["MethodName"] = StateValue.Text(op == "hp-payload" ? "ChangeHp" : "ChangeCareer"), ["Executor"] = a[0], ["Arguments"] = a[1] })));
            case "career-one":
                var executor = a[0].AsReference(); var target = Ref(executor, "status"); var career = a[1].AsText();
                if (target == 0) throw new NullReferenceException();
                if (target != player || !Bool(battle, "network/playerIsServer")) throw new NotSupportedException("Remote or non-player career replacement requires its actor adapter.");
                var definition = definitions.Values.Single(d => (string?)d["id"] == career && (string?)d["type"] == "Career");
                Write(target, "player/id", StateValue.Text((string)definition["fields"]!["Id"]!));
                Write(target, "unit/localizedName", StateValue.Text((string?)definition["localizedName"] ?? (string?)definition["fields"]?["Name"] ?? ""));
                Write(target, "unit/vocalLocation", StateValue.Text((string?)definition["fields"]?["Vocal"] ?? ""));
                Write(target, "presentation/animatorCareer", StateValue.Text(career)); Write(target, "presentation/animatorReplaceImmediate", StateValue.Boolean(false)); Trace("presentation:local-career-reset:" + career); return null;
            case "set-status-id": NativeTargetRules.SelectById(state, Ref(a[0].AsReference(), "config"), a[1].AsText()); return null;
            case "payload-source":
                var payload = state.Entities[a[0].AsReference()]; if (payload.Definition != "aura:event-payload/v1" || payload.Fields["type"].AsText() != "HurtData") throw new NotSupportedException("Unexpected native event payload."); return payload.Fields["field/sourceId"];
            default: throw new NotSupportedException(op);
        }
    }
}
