using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed class NativeCilBindings : ICilInstructionBindings
{
    internal static readonly NativeCilBindings Instance = new();
    public string TypeOf(Type type)
    {
        if (type.IsArray && type.GetArrayRank() == 1 && !type.GetElementType()!.IsValueType) { var element = TypeOf(type.GetElementType()!); if (!element.StartsWith("opaque:", StringComparison.Ordinal)) return "array:" + element; }
        var collection=CollectionType(type);if(collection!=null)return collection;
        if (type.IsByRef) return "&" + TypeOf(type.GetElementType()!);
        if (type == typeof(GameRuntimeData)) return "runtime-data";
        if (type == typeof(object)) return "object";
        if (typeof(OtherObj).IsAssignableFrom(type)) return "actor";
        if (type == typeof(IntPtr)) return "method";
        if (typeof(Delegate).IsAssignableFrom(type)) return "delegate:" + type.AssemblyQualifiedName;
        if (type == typeof(int) || type == typeof(uint) || type == typeof(bool) || type == typeof(IStatusManager.State)) return "i4";
        if (type == typeof(string)) return "text";
        if(typeof(CardItem).IsAssignableFrom(type))return "card-view";
        if(type==typeof(UnityEngine.Object))return "unity-object";
        if(type==typeof(HashSet<string>))return "string-set";
        if(type==typeof(DataType))return "i4";
        if (type == typeof(float)) return "f4";
        if (type == typeof(double)) return "f8";
        if (type == typeof(Dictionary<string, float>) || type == typeof(IReadOnlyDictionary<string,float>) || type == typeof(IDictionary<string,float>)) return "float-map";
        if (type == typeof(List<IStatusManager>.Enumerator)) return "status-enumerator";
        if (type == typeof(IBuffItemConfig[]) || type == typeof(IBuffItem[])) return "array:buff";
        if (type == typeof(RoleTable)) return "role";if(type==typeof(FightCardManager))return "card-manager";
        if (type == typeof(IEnumerable<DataConfig>) || type == typeof(System.Collections.ObjectModel.ObservableCollection<DataConfig>)) return "config-list";
        if (type == typeof(List<(IDataConfig, Action)>) || type == typeof(IEnumerable<(IDataConfig, Action)>) || type == typeof(System.Collections.ObjectModel.ObservableCollection<(IDataConfig,Action)>)) return "effect-list";
        if (type == typeof((IDataConfig, Action))) return "effect-entry";
        if (type == typeof(ScriptExecutor.DiceWrapper)) return "dice-wrapper";
        if (type == typeof(Dice)) return "dice";
        if (type == typeof(Dice.State)) return "dice-state";
        if (type == typeof(int?)) return "nullable-i4";
        if (type == typeof(ScriptExecutor) || type == typeof(IScriptExecutor)) return "executor";
        if (typeof(IDataConfig).IsAssignableFrom(type)) return "config";
        if (type == typeof(IDictionary<string, string>) || type == typeof(IReadOnlyDictionary<string, string>) || type == typeof(Dictionary<string, string>)) return "vars";
        if (type == typeof(IDictionary<string, int>) || type == typeof(IReadOnlyDictionary<string, int>) || type == typeof(Dictionary<string, int>)) return "int-map";
        if (typeof(IStatusManager).IsAssignableFrom(type)) return "status";
        if (type == typeof(List<IStatusManager>) || type == typeof(IEnumerable<IStatusManager>) || type == typeof(ICollection<IStatusManager>)) return "status-list";
        if (type == typeof(IBuffItem) || type == typeof(IBuffItemConfig)) return "buff";
        if (type.FullName == "HurtData" || type.FullName == "ActionData") return "payload:" + type.FullName;
        if(type.IsValueType&&typeof(ISourceData).IsAssignableFrom(type))return "payload:"+type.FullName;
        return "opaque:" + type.FullName;
    }
    public CilEffectBinding? Resolve(MemberInfo member)
    {
        if(member is FieldInfo gain && gain.DeclaringType == typeof(GameRuntimeData) && gain.Name == "Gain") return new CilEffectBinding(new[]{"runtime-data"}, "int-map", "native.runtime.gain");
        if(member is FieldInfo pile&&pile.DeclaringType==typeof(FightCardManager)&&pile.Name=="cardList")return new CilEffectBinding(new[]{"card-manager"},TypeOf(pile.FieldType),"native.card-object.deck");
        if(member is FieldInfo payload&&payload.DeclaringType!.IsValueType&&typeof(ISourceData).IsAssignableFrom(payload.DeclaringType))return new CilEffectBinding(new[]{TypeOf(payload.DeclaringType)},TypeOf(payload.FieldType),"native.payload."+payload.Name,booleanResult:payload.FieldType==typeof(bool));
        if(member is FieldInfo viewField&&typeof(CardItem).IsAssignableFrom(viewField.DeclaringType!))
        {var key=viewField.Name switch{"dataConfig"=>"config","Vars"=>"config","data"=>"data",_=>null};if(key!=null)return new CilEffectBinding(new[]{TypeOf(viewField.DeclaringType!)},TypeOf(viewField.FieldType),"native.card-object."+key);}
        if(member is FieldInfo actionCard&&actionCard.DeclaringType?.FullName=="ActionData"&&actionCard.Name=="data")return new CilEffectBinding(new[]{"payload:ActionData"},"config","native.card-object.payload-card");
        if (member is FieldInfo tuple && tuple.DeclaringType == typeof((IDataConfig, Action)) && tuple.Name == "Item2") return new CilEffectBinding(new[] { "effect-entry" }, TypeOf(typeof(Action)), "native.collection.effect-callback");
        if (member is FieldInfo actionField && actionField.DeclaringType?.FullName == "ActionData" && actionField.Name == "Id") return new CilEffectBinding(new[]{"payload:ActionData"},"text","native.extension.payload-id");
        if (member is FieldInfo damageField && damageField.DeclaringType?.FullName == "HurtData" && damageField.Name == "damageType") return new CilEffectBinding(new[]{"payload:HurtData"},"text","native.extension.payload-damageType");
        if (member is FieldInfo blessField && blessField.DeclaringType == typeof(RoleTable) && blessField.Name == "blessingConfigs") return new CilEffectBinding(new[]{"role"},"config-list","native.extension.blessings");
        if (member is FieldInfo payloadField && payloadField.DeclaringType?.FullName == "HurtData" && payloadField.Name == "sourceId")
            return new CilEffectBinding(new[] { "payload:HurtData" }, "text", "native.skill-effect.payload-source");
        if (member is FieldInfo field && field.DeclaringType == typeof(ScriptExecutor) && field.Name == "GetStatus")
            return new CilEffectBinding(new[] { "executor" }, TypeOf(field.FieldType), constant: StateValue.Symbol("unobserved:GetStatus"));
        if (member is not MethodInfo method) return null;
        var type = method.DeclaringType; var name = method.Name; var parameters = method.GetParameters().Select(p => p.ParameterType).ToArray();
        var inputs = (method.IsStatic ? Array.Empty<string>() : new[] { type!.IsValueType ? "&" + TypeOf(type) : TypeOf(type!) }).Concat(parameters.Select(TypeOf)).ToArray();
        var result = method.ReturnType == typeof(void) ? null : TypeOf(method.ReturnType);
        CilEffectBinding Primitive(string key, Func<IReadOnlyList<CilValue>, string?>? validate = null) => new(inputs, result, key, booleanResult: method.ReturnType == typeof(bool), validate: validate);
        if(type!=null&&CollectionType(type)is string collectionType)
        {
            if(collectionType.EndsWith("-enumerator",StringComparison.Ordinal)){if(name=="MoveNext")return Primitive("native.collection.move-next");if(name=="get_Current")return Primitive("native.collection.current");}
            else {if(name=="get_Count")return Primitive("native.collection.count");if(name=="get_Item")return Primitive(collectionType=="text-list"?"native.collection.at-string":"native.collection.at");if(name=="GetEnumerator")return Primitive("native.collection.enumerator");if(name=="Add")return Primitive(collectionType=="text-list"?"native.collection.add-string":collectionType=="effect-list"?"native.card-object.effect-add":"native.collection.add");if(name=="Contains")return Primitive("native.collection.contains-value");if(name=="Remove")return Primitive("native.collection.remove-value");if(name=="AddRange")return Primitive("native.collection.add-range");if(name=="RemoveAt")return Primitive("native.collection.remove-at");if(name=="Clear")return Primitive("native.collection.clear");if(name=="Find")return new CilEffectBinding(inputs,result,NativeEnumerablePrograms.Prefix+"first-if",operation:RuleCode.Call);}
        }
        if(type==typeof(Enumerable)&&method.IsGenericMethod&&parameters.Length>0&&(inputs[0].EndsWith("-list",StringComparison.Ordinal)||inputs[0].StartsWith("array:",StringComparison.Ordinal)))
        {
            if(name=="ToArray" && parameters.Length==1)return new CilEffectBinding(inputs,result,NativeEnumerablePrograms.Prefix+"to-array",operation:RuleCode.Call);
            if(name=="Where")return Primitive("native.collection.where");
            if(name=="Select")return Primitive("native.collection.select");
            if(name=="Distinct"&&parameters.Length==1)return Primitive("native.collection.distinct");
            if(name=="Reverse")return Primitive("native.collection.reverse");
            var entry=name switch{"ToList"=>result=="status-list"?"to-status":"to-list","Count"=>"count","FirstOrDefault"=>"first","Any"=>"any",_=>null};
            if(entry!=null)return new CilEffectBinding(inputs,result,NativeEnumerablePrograms.Prefix+entry+(parameters.Length==2?"-if":""),operation:RuleCode.Call,booleanResult:method.ReturnType==typeof(bool));
        }
        if (type == typeof(OtherObj) && new[] { "get_Attack", "set_Attack", "get_Defend", "set_Defend", "get_ActionCount", "set_ActionCount", "get_MaxActionCount", "set_MaxActionCount" }.Contains(name))
            return Primitive("native.actor." + name.Replace('_', '-'));
        if(type==typeof(HashSet<string>)&&name=="Contains")return Primitive("native.card-object.tag");
        if(type==typeof(UnityEngine.Object)&&(name=="op_Equality"||name=="op_Inequality"))return Primitive(name=="op_Equality"?"native.card-object.equal":"native.card-object.not-equal");
        if(type!=null&&typeof(CardItem).IsAssignableFrom(type))
        {
            if(name=="Reverse")return Primitive("native.p3.reverse");if(name=="get_Tags")return Primitive("native.card-object.tags");if(name=="get_scriptExecutor")return Primitive("native.card-object.executor");if(name=="get_isReverse")return Primitive("native.card-object.reverse");
            if(name=="DataUpdate")return new CilEffectBinding(inputs,result,NativeCardObjectPrograms.Prefix+"data-update",operation:RuleCode.Call);
            if(name=="InternalBurning")return new CilEffectBinding(inputs,result,NativeCardObjectPrograms.Prefix+"internal-burn",operation:RuleCode.Call);
            if(name=="Burning")return new CilEffectBinding(inputs,result,NativeCardObjectPrograms.Prefix+"burn",operation:RuleCode.Call);
            if(name=="RefreshTag")return new CilEffectBinding(inputs,result,NativeCardObjectPrograms.Prefix+"refresh",operation:RuleCode.Call);
            if(name=="TransformToConfiguredType")return new CilEffectBinding(inputs,result,NativeCardObjectPrograms.Prefix+"transform",operation:RuleCode.Call);
        }
        if((type==typeof(IScriptExecutor)||type==typeof(ScriptExecutor))&&name=="RunScript")return new CilEffectBinding(inputs,result,NativeCardObjectPrograms.Prefix+"run-script",operation:RuleCode.Call);
        if(type==typeof(FightCardManager)&&name=="get_Instance")return Primitive("native.extension.battle");if(type==typeof(FightCardManager)&&name=="CardTagCheck")return Primitive("native.extension.cache-tag-arg");
        if((type==typeof(DataConfig)||type==typeof(IDataConfig))&&name=="get_scriptExecutor")return Primitive("native.adventure-script.config-executor");if((type==typeof(DataConfig)||type==typeof(IDataConfig))&&name=="get_InstanceID")return Primitive("native.adventure-script.instance-id");
        if(type==typeof(DataConfig)&&name=="Clone")return Primitive("native.card-object.clone");
        if (type==typeof(RoleTable) && name=="get_Instance") return Primitive("native.extension.role");
        if (type==typeof(Enumerable) && name=="Any" && inputs.Length==2 && inputs[0]=="config-list") return new CilEffectBinding(inputs,result,NativeCombatExtensionPrograms.Prefix+"any",operation:RuleCode.Call,booleanResult:true);
        if (type?.Name=="IsNullExtension" && name=="IsNull" && inputs.SequenceEqual(new[]{"status"})) return Primitive("native.extension.null");
        if (type == typeof(List<IStatusManager>.Enumerator) && (name == "MoveNext" || name == "get_Current")) return Primitive(name == "MoveNext" ? "native.collection.move-next" : "native.collection.current");
        if (type == typeof(List<IStatusManager>) && name == "GetEnumerator") return Primitive("native.collection.enumerator");
        if (type == typeof(List<(IDataConfig, Action)>))
        { if (name == "get_Item") return Primitive("native.collection.at"); if (name == "get_Count") return Primitive("native.collection.count"); if (name == "RemoveAt") return Primitive("native.collection.remove-at"); }
        if (type == typeof(Enumerable) && name == "ToList" && inputs.SequenceEqual(new[] { "effect-list" })) return Primitive("native.collection.copy");
        if (type == typeof(IBuffItem) && name == "get_effectList") return Primitive("native.collection.effect-list");
        if (type == typeof(IBuffItemConfig) && name == "get_dataConfig") return Primitive("native.extension.buff-config");
        if (type == typeof(IDataConfig) || type == typeof(DataConfig)) { if (name == "get_data") return Primitive("native.extension.definition"); }
        if (type == typeof(IStatusManager) && name == "GetBuffs") return Primitive("native.collection.buffs");
        if (type == typeof(IStatusManager) && name == "get_dynamicVariables") return Primitive("native.extension.dynamic");
        if (type == typeof(Dictionary<string,float>) || type == typeof(IDictionary<string,float>) || type == typeof(IReadOnlyDictionary<string,float>))
        {
            if (name == "get_Item") return Primitive("native.extension.dynamic-item");
            if (name == "ContainsKey") return Primitive("native.extension.dynamic-has");
        }
        if (type == typeof(Dictionary<string,float>) && name == "set_Item") return Primitive("native.extension.dynamic-set");
        if (name == "GetValueOrDefault" && method.IsStatic && inputs.SequenceEqual(new[] { "float-map", "text", "f4" })) return Primitive("native.extension.dynamic-get");
        if (name == "GetValueOrDefault" && method.IsStatic && inputs.SequenceEqual(new[] { "float-map", "text" })) return Primitive("native.extension.dynamic-get-zero");
        if (type == typeof(Delegate) && name == "Combine" && parameters.SequenceEqual(new[] { typeof(Delegate), typeof(Delegate) })) return Primitive("native.dice.combine");
        if (type == typeof(Dice.State))
        {
            if (name == "get_Value") return Primitive("native.dice.value"); if (name == "get_Bonus") return Primitive("native.dice.bonus"); if (name == "CopyTo") return Primitive("native.dice.copy");
        }
        if (type == typeof(ScriptExecutor.DiceWrapper))
        {
            if (name == "Roll" || name == "InternalRoll") return new CilEffectBinding(inputs, result, NativeDicePrograms.Prefix + (name == "Roll" ? "roll" : "internal"), operation: RuleCode.Call);
            if (name == "WithRange") return Primitive("native.dice.with-range");
        }
        if (type == typeof(Dice) && name == "Roll") return Primitive("native.dice.direct-roll");
        if (type == typeof(ScriptExecutor.PlayerInfo) && name == "get_SkillTime" && parameters.Length == 0) return Primitive("native.int-map.skill-time");
        if (type == typeof(ScriptExecutor.PlayerInfo))
        {
            if (name == "Getsave") return Primitive("native.runtime.instance");
            if (name == "AddEvent" && parameters.SequenceEqual(new[] { typeof(string), typeof(Action), typeof(object) }))
                return new CilEffectBinding(inputs, result, "native-add-global", operation: RuleCode.Event);
            if (name == "EventTrigger") return new CilEffectBinding(inputs, result, NativeCombatExtensionPrograms.Prefix + "emit-global", operation: RuleCode.Call);
            if (name == "get_PlayerCount") return Primitive("native.extension.player-count");
            if (name == "get_enemyCount") return Primitive("native.extension.enemy-count");
            if (name == "GetTagDiff") return Primitive("native.extension.difficulty");
            if (name == "get_PowerCost") return Primitive("native.extension.power-cost");
            if(new[]{"get_Hp","get_MaxHp","get_Power","get_MaxPower","get_MoneyMultiplier","get_MainVarUpperBound","get_SecondaryVarUpperBound","get_OtherVarUpperBound"}.Contains(name))return Primitive("native.role-api."+name.Replace('_','-'));
            if(name=="set_Hp"||name=="set_MaxHp")return new CilEffectBinding(inputs,result,NativeVitalPrograms.Prefix+(name=="set_Hp"?"role-san":"role-max"),operation:RuleCode.Call);
            if(name=="set_MoneyMultiplier")return Primitive("native.role-api.set-MoneyMultiplier");
            if(new[]{"set_MainVarUpperBound","set_SecondaryVarUpperBound","set_OtherVarUpperBound"}.Contains(name))return new CilEffectBinding(inputs,result,NativeSkillEffectsPrograms.Prefix+name.Replace('_','-'),operation:RuleCode.Call);
            if(name=="ChangeSelected")return new CilEffectBinding(inputs,result,NativeSkillEffectsPrograms.Prefix+"change-selected",operation:RuleCode.Call);
            if(new[]{"AddCard","AddRelic","RemoveRelic","RandomRemoveCard","DelayAddCard","DelayAddBless","DelayAddRelic"}.Contains(name))return new CilEffectBinding(inputs,result,NativeRewardPrograms.Prefix+name,operation:RuleCode.Call);
            if(new[]{"RandomAddCard","RandomAddCardByDeck","RandomcardByRarity","RandomrelicByRarity","Goodbless"}.Contains(name))return new CilEffectBinding(inputs,result,NativeAdventureScriptPrograms.Prefix+name,operation:RuleCode.Call);
            if(name=="ChangeAllVars")return new CilEffectBinding(inputs,result,NativeAdventureScriptPrograms.Prefix+"all-vars",operation:RuleCode.Call);
            if(name=="ContinueEvent")return new CilEffectBinding(inputs,result,NativeAdventurePrograms.Prefix+"event-continue",operation:RuleCode.Call);
            if(name=="StartLevel")return new CilEffectBinding(inputs,result,NativeAdventurePrograms.Prefix+"start-level",operation:RuleCode.Call);
            if(name=="CopyCard"||name=="AddCardByData")return new CilEffectBinding(inputs,result,NativeAdventureScriptPrograms.Prefix+(name=="CopyCard"?"copy-card":"add-card-data"),operation:RuleCode.Call);
            var adventureOperation=name switch{"EndEvent"=>"event-end","LockChoice"=>"event-lock","AnnounceEventDone"=>"event-announced","EventTryChangeMap"=>"event-map","ChangeEventSubtip"=>"event-subtip",_=>null};if(adventureOperation!=null)return Primitive("native.adventure."+adventureOperation);
            var api=name switch{"SetGameVar"=>"set-game-var","GetGameVar"=>"get-game-var","get_TrueCount"=>"truth","set_TrueCount"=>"set-truth","get_DefaultRoll"=>"default-roll","get_Reward"=>"reward","set_Reward"=>"set-reward","get_RelicCount"=>"relic-count","get_CardTotalCount"=>"card-count","RemoveCard"=>"remove-card","RemoveBless"=>"remove-bless","get_TempWisdom"=>"get-temp-wisdom","get_TempLucky"=>"get-temp-lucky","set_TempWisdom"=>"set-temp-wisdom","set_TempLucky"=>"set-temp-lucky",_=>null};if(api!=null)return Primitive("native.adventure-script."+api);
            if(name=="get_ChooseVars")return Primitive("native.role-api.choose-vars");if(name=="get_WithoutArmedRelicList")return Primitive("native.role-api.unarmed");
            if(name=="get_CardList")return Primitive("native.card-object.permanent");if(name=="get_RelicList")return Primitive("native.card-object.relics");
            if (name=="get_Level") return Primitive("native.extension.level"); if(name=="get_enemylevel")return Primitive("native.extension.enemy-level"); if(name=="UpdateAch")return Primitive("native.extension.achievement");
            if(name=="AddBless"&&parameters.SequenceEqual(new[]{typeof(string)}))return new CilEffectBinding(inputs,result,NativeSkillEffectsPrograms.Prefix+"add-blessing",operation:RuleCode.Call);
            if(name=="RandomAddBless"||name=="RandomAddRelic") return new CilEffectBinding(inputs,result,NativeCombatExtensionPrograms.Prefix+name,operation:RuleCode.Call);
            if (name == "get_SpecialVars") return Primitive("native.string-map.special");
            if (parameters.Length == 0 && new[] { "get_Money", "get_Strength", "get_Perceive", "get_Lucky", "get_Wisdom", "get_TempStrength", "get_TempPerceive" }.Contains(name)) return Primitive("native.skill-effect." + name.Replace('_', '-'));
            if (parameters.SequenceEqual(new[] { typeof(int) }) && (name == "set_TempStrength" || name == "set_TempPerceive")) return Primitive("native.skill-effect." + name.Replace('_', '-'));
            if (parameters.SequenceEqual(new[] { typeof(int) }) && new[] { "set_Money", "set_Strength", "set_Perceive", "set_Lucky", "set_Wisdom" }.Contains(name))
                return new CilEffectBinding(inputs, result, NativeSkillEffectsPrograms.Prefix + (name == "set_Money" ? "money" : name.Replace('_', '-')), operation: RuleCode.Call);
        }
        if (type == typeof(Dictionary<string, int>) || type == typeof(IDictionary<string, int>) || type == typeof(IReadOnlyDictionary<string, int>))
        {
            if (name == "Add") return Primitive("native.int-map.add");
            if (name == "ContainsKey") return Primitive("native.int-map.has");
            if (name == "get_Item") return Primitive("native.int-map.get");
            if (name == "set_Item") return Primitive("native.int-map.set");
            if (name == "get_Count") return Primitive("native.int-map.count");
            if (name == "TryGetValue") return new CilEffectBinding(inputs, result, "native.int-map.has", booleanResult: true, outArgument: 2,
                outPrimitive: "native.int-map.get-or-zero", runtimeArguments: new[] { 0, 1 });
        }
        if (type == typeof(ScriptExecutor) || type == typeof(IScriptExecutor))
        {
            if (name == "BurnCardByData") return new CilEffectBinding(inputs,result,NativeCardObjectPrograms.Prefix+"burn-by-data",operation:RuleCode.Call);
            if (name == "UpdateSkillTime") return Primitive("native.extension.refresh-skills");
            if (name == "GetEnemy" || name == "GetPartner") return Primitive("native.actor." + (name == "GetEnemy" ? "enemy" : "partner"));
            if (name == "GetcardsByRarity") return Primitive("native.p3.cards-by-rarity");
            if (name == "AddDamageFilter") return Primitive("native.p3.add-damage-filter");
            if (name == "RepeatByBuffLevel" && parameters.SequenceEqual(new[] { typeof(string), typeof(Action) }))
                return new CilEffectBinding(inputs, result, NativeCombatExtensionPrograms.Prefix + "repeat-buff", operation: RuleCode.Call);
            if(name=="Resentment")return new CilEffectBinding(inputs,result,NativeAdventureScriptPrograms.Prefix+"resentment",operation:RuleCode.Call);if(name=="OutFightSelectCardToAction")return new CilEffectBinding(inputs,result,NativeAdventureScriptPrograms.Prefix+"out-deck",operation:RuleCode.Call);if(name=="MoonUse")return new CilEffectBinding(inputs,result,NativeAdventureScriptPrograms.Prefix+"moon",operation:RuleCode.Call);if(name=="EnchGetCard")return Primitive("native.adventure-script.ench-card");if(name=="GetMainOriginKey")return Primitive("native.adventure-script.main-origin");if(name=="EndTheGame")return Primitive("native.adventure-script.end-game");if(name=="set_Self")return Primitive("native.adventure-script.set-self");
            if(NativeP3OperationPrograms.ForEach.ContainsKey(name))return new CilEffectBinding(inputs,result,NativeP3OperationPrograms.Prefix+name,operation:RuleCode.Call);
            if(name=="DiceCheck"||name=="UseCard")return new CilEffectBinding(inputs,result,NativeP3OperationPrograms.Prefix+(name=="DiceCheck"?"dice-check":"use-card"),operation:RuleCode.Call);
            if(name=="ChooseCardToAction")return new CilEffectBinding(inputs,result,NativeHandSelectionPrograms.Prefix+"choose",operation:RuleCode.Call);
            if(name=="DesEnemyAllAction")return Primitive("native.p3.destroy-actions");if(name=="SetDamageFilter")return Primitive("native.p3.damage-filter");if(name=="GetcardsOutLock")return Primitive("native.p3.available-cards");if(name=="UpdateRelicShow")return Primitive("native.p3.update-relic-show");
            if((name=="AddEvent"||name=="AddTempEvent")&&method.IsGenericMethod&&typeof(ISourceData).IsAssignableFrom(method.GetGenericArguments().Single()))return new CilEffectBinding(inputs,result,(name=="AddEvent"?"native-add-payload/":"native-add-temp-payload/")+method.GetGenericArguments().Single().FullName,operation:RuleCode.Event);
            if(name=="ReplaceSelfRelicWithRandomRelic")return new CilEffectBinding(inputs,result,NativeRewardPrograms.Prefix+"replace-request",operation:RuleCode.Call);if(name=="RandomAddGoodBuff")return new CilEffectBinding(inputs,result,NativeRewardPrograms.Prefix+"random-buffs",operation:RuleCode.Call);if(name=="AddCardToFightManager")return new CilEffectBinding(inputs,result,NativeRewardPrograms.Prefix+"add-fight-card",operation:RuleCode.Call);
            if(name=="get_HandCard")return Primitive("native.card-object.hand");if(name=="get_DeckCard")return Primitive("native.card-object.deck");if(name=="get_UsedCard")return Primitive("native.card-object.used");if(name=="CardGetEnch")return Primitive("native.card-object.ench");if(name=="TagCheck")return Primitive("native.card-object.tag-check");if(name=="CreateCard")return Primitive("native.card-object.create");
            if (new[]{"PureChangeHp","SetHp","ChangeMaxHp","Resurrection","RemoveBuff","RemoveAllBadBuff","ChangePower","ChangeMaxPower","DrawCount","RandomAddCard"}.Contains(name)&&parameters.SequenceEqual(new[]{typeof(string)})) return new CilEffectBinding(inputs,result,NativeCombatExtensionPrograms.Prefix+name,operation:RuleCode.Call);
            if(name=="ChangeSkill")return Primitive("native.extension.change-skill"); if(name=="ProcessEffect")return Primitive("native.extension.process-effect"); if(name=="Log")return Primitive("native.extension.log");
            if(name=="TrySpendIdolPopularity") return new CilEffectBinding(inputs,result,NativeCombatExtensionPrograms.Prefix+"spend",operation:RuleCode.Call,booleanResult:true);
            if(name=="AddCardToDeckById") return new CilEffectBinding(inputs,result,NativeCombatExtensionPrograms.Prefix+"add-deck",operation:RuleCode.Call);
            if(name=="ComboSc"||name=="ComboCheck")return new CilEffectBinding(inputs,result,NativeComplexCardPrograms.Prefix+(name=="ComboSc"?"combo":"combo-check"),operation:RuleCode.Call,booleanResult:name=="ComboCheck");
            if (parameters.Length == 0)
            {
                if (name == "get_dataConfig" || name == "get_Vars") return Primitive("native.cil.executor-config");
                if (name == "get_Self") return Primitive("native.cil.self");
                if (name == "get_Target") return Primitive("native.cil.target");
                if (name == "get_Object") return Primitive("native.cil.object-list");
                if (name == "atk") return Primitive("native.cil.actor-attack");
                if (name == "def") return Primitive("native.cil.actor-defend");
                if (name == "get_CheckDice" || name == "get_DefaultDice") return Primitive(name == "get_CheckDice" ? "native.dice.get-check" : "native.dice.get-default");
                if (name == "get_ScriptDict")
                    return new CilEffectBinding(inputs, result, constant: StateValue.Symbol("unobserved:" + name));
            }
            if (name == "SetStatus" && parameters.SequenceEqual(new[] { typeof(string) }))
                return new CilEffectBinding(inputs, result, NativeTargetPrograms.Prefix+"select", operation:RuleCode.Call);
            if (name == "SetStatusById" && parameters.SequenceEqual(new[] { typeof(string) })) return Primitive("native.skill-effect.set-status-id");
            if (name == "ChangeCareer" && parameters.SequenceEqual(new[] { typeof(string) })) return new CilEffectBinding(inputs, result, NativeSkillEffectsPrograms.Prefix + "change-career", operation: RuleCode.Call);
            if ((name == "AddEvent" || name == "AddTempEvent") && method.IsGenericMethod && new[]{"HurtData","ActionData"}.Contains(method.GetGenericArguments().Single().FullName) && parameters.Length == 2)
                return new CilEffectBinding(inputs, result, (name == "AddEvent" ? "native-add-" : "native-add-temp-")+(method.GetGenericArguments().Single().Name=="HurtData"?"hurt":"action"), operation: RuleCode.Event);
            if (name == "Damage" && parameters.SequenceEqual(new[] { typeof(string), typeof(string) })) return new CilEffectBinding(inputs, result, NativeVitalPrograms.Prefix + "script-damage", operation: RuleCode.Call);
            if (name == "AddBuff" && parameters.SequenceEqual(new[] { typeof(string), typeof(string) }))
                return new CilEffectBinding(inputs, result, NativeBuffPrograms.Prefix + "script-add", operation: RuleCode.Call);
            if (name == "ChangeDefence" && parameters.SequenceEqual(new[] { typeof(string) })) return new CilEffectBinding(inputs, result, NativeVitalPrograms.Prefix + "script-defence", operation: RuleCode.Call);
            if (name == "ChangeHp" && parameters.SequenceEqual(new[] { typeof(string) })) return new CilEffectBinding(inputs, result, NativeSkillEffectsPrograms.Prefix + "change-hp", operation: RuleCode.Call);
            if ((name == "AddEvent" || name == "AddTempEvent") && parameters.SequenceEqual(new[] { typeof(string), typeof(Action) }))
                return new CilEffectBinding(inputs, result, name == "AddEvent" ? "native-add" : "native-add-temporary", operation: RuleCode.Event);
            if (name == "WatchRoleTable" && parameters.SequenceEqual(new[] { typeof(string), typeof(Action) })) return Primitive("native.watchers.add");
            if (name == "WatchRoleTable" && parameters.SequenceEqual(new[] { typeof(string), typeof(Action<int>) })) return Primitive("native.watchers.add-int");
            if (name == "ChangeDynamicVarPercent" && parameters.SequenceEqual(new[] { typeof(string), typeof(string) })) return new CilEffectBinding(inputs, result, NativeBuffPrograms.Prefix + "dynamic-percent", operation: RuleCode.Call);
            if (name == "ChangeDynamicVar" && parameters.SequenceEqual(new[] { typeof(string), typeof(string) })) return new CilEffectBinding(inputs, result, NativeBuffPrograms.Prefix + "dynamic-flat", operation: RuleCode.Call);
            if (name == "GetDesValue" && parameters.SequenceEqual(new[] { typeof(string) })) return Primitive("native.cil.description-value");
            if (name == "AddDescription" && (parameters.SequenceEqual(new[] { typeof(string), typeof(string), typeof(string) }) || parameters.SequenceEqual(new[] { typeof(string), typeof(string), typeof(int) }) || parameters.SequenceEqual(new[] { typeof(string), typeof(string), typeof(float) })))
                return Primitive(parameters[2] == typeof(int) ? "native.cil.description-int" : parameters[2]==typeof(float)?"native.cil.description-float":"native.cil.description-string",
                    values => values[2].Literal == null || values[2].Literal == "Percent" ? "unbound-description-operands" : null);
        }
        if ((type == typeof(IDataConfig)||type==typeof(DataConfig)) && name == "get_Vars") return new CilEffectBinding(inputs, result, identityArgument: 0);
        if (type == typeof(IStatusManager) || type == typeof(StatusManager))
        {
            if(name=="UnDamageCalucate")return Primitive("native.p3.received-damage");
            if(name=="DamageCalculate")return Primitive("native.p3.damage-calculate");
            if (name == "get_InstanceId" && parameters.Length == 0) return Primitive("native.skill-effect.unit-id");
            if (name == "get_state" && parameters.Length == 0) return Primitive("native.cil.state");
            if ((name == "set_state" || name == "ChangeState") && parameters.SequenceEqual(new[] { typeof(IStatusManager.State) }))
                return new CilEffectBinding(inputs, result, NativeLifecyclePrograms.Prefix + "set-state-i4", operation: RuleCode.Call);
            if (name == "Hit" && parameters.SequenceEqual(new[] { typeof(int), typeof(string), typeof(string), typeof(string) })) return new CilEffectBinding(inputs, result, NativeVitalPrograms.Prefix + "hit", operation: RuleCode.Call);
            if (name == "Heal" && parameters.SequenceEqual(new[] { typeof(int), typeof(string) })) return new CilEffectBinding(inputs, result, NativeVitalPrograms.Prefix + "heal", operation: RuleCode.Call);
            if (parameters.Length == 0 && name is "get_CurHp" or "get_MaxHp" or "get_Defend") return Primitive(name == "get_CurHp" ? "native.cil.hp" : name == "get_MaxHp" ? "native.cil.max-hp" : "native.cil.defend");
            if (parameters.SequenceEqual(new[] { typeof(int) }) && name is "set_CurHp" or "set_MaxHp" or "set_Defend")
                return new CilEffectBinding(inputs, result, NativeVitalPrograms.Prefix + (name == "set_CurHp" ? "hp" : name == "set_MaxHp" ? "max-hp" : "defend"), operation: RuleCode.Call);
        }
        if (type == typeof(IStatusManager) && name == "GetBuff" && parameters.SequenceEqual(new[] { typeof(string) })) return Primitive("native.cil.get-buff");
        if (type == typeof(IStatusManager) && name == "AddBuff" && parameters.SequenceEqual(new[] { typeof(string), typeof(int) }))
            return new CilEffectBinding(inputs, result, NativeBuffPrograms.Prefix + "status-add", operation: RuleCode.Call);
        if (type == typeof(IBuffItem) && name == "ClearBuff" && parameters.Length == 0)
            return new CilEffectBinding(inputs, result, NativeBuffPrograms.Prefix + "clear", operation: RuleCode.Call);
        if (type == typeof(IBuffItem) && name == "get_buffConfig" && parameters.Length == 0) return new CilEffectBinding(inputs, result, identityArgument: 0);
        if (type == typeof(IBuffItemConfig) && name == "get_Level" && parameters.Length == 0) return Primitive("native.cil.buff-level");
        if(type==typeof(IBuffItemConfig)&&name=="get_BuffId")return Primitive("native.card-object.buff-id");
        if (type == typeof(IBuffItemConfig) && name == "set_Level" && parameters.SequenceEqual(new[] { typeof(int) }))
            return new CilEffectBinding(inputs, result, NativeBuffPrograms.Prefix + "set-level", operation: RuleCode.Call);
        if (type == typeof(IDictionary<string, string>) || type == typeof(IReadOnlyDictionary<string, string>) || type == typeof(Dictionary<string, string>))
        {
            if (name == "get_Item") return Primitive("native.cil.vars-get");
            if (name == "set_Item") return Primitive("native.cil.vars-set");
            if (name == "ContainsKey") return Primitive("native.scalar.vars-has");
            if (name == "TryGetValue" && parameters.SequenceEqual(new[] { typeof(string), typeof(string).MakeByRefType() }))
                return new CilEffectBinding(inputs, result, "native.scalar.vars-has", booleanResult: true, outArgument: 2,
                    outPrimitive: "native.cil.vars-get-or-null", runtimeArguments: new[] { 0, 1 });
        }
        if (type?.FullName == "System.Collections.Generic.CollectionExtensions" && name == "TryAdd" && inputs.SequenceEqual(new[] { "vars", "text", "text" }))
            return Primitive("native.scalar.vars-try-add");
        if (name == "GetValueOrDefault" && method.IsStatic && inputs.SequenceEqual(new[] { "vars", "text", "text" }) && (type == typeof(LocalizeEx) || type?.FullName == "System.Collections.Generic.CollectionExtensions"))
            return Primitive("native.cil.vars-get-or-default");
        if (type?.FullName == "System.Collections.Generic.CollectionExtensions" && name == "GetValueOrDefault")
        {
            if (inputs.SequenceEqual(new[] { "vars", "text" })) return Primitive("native.cil.vars-get-or-null");
            if (inputs.SequenceEqual(new[] { "int-map", "text" })) return Primitive("native.int-map.get-or-zero");
            if (inputs.SequenceEqual(new[] { "int-map", "text", "i4" })) return Primitive("native.int-map.get-or-default");
        }
        if (type == typeof(string) && name == "IsNullOrEmpty" && parameters.SequenceEqual(new[] { typeof(string) })) return Primitive("native.cil.text-empty");
        if (type == typeof(CustomConverter) && name == "ToInt" && parameters.SequenceEqual(new[] { typeof(string) })) return Primitive("native.scalar.text-to-int");
        if (type == typeof(int) && name == "Parse" && parameters.SequenceEqual(new[] { typeof(string) })) return Primitive("native.cil.int-parse");
        if (type == typeof(int) && name == "ToString" && parameters.Length == 0) return Primitive("native.scalar.int-to-text");
        if(type==typeof(float)&&name=="ToString"&&parameters.Length==0)return Primitive("native.card-object.float-text");
        if (type == typeof(string) && parameters.SequenceEqual(new[] { typeof(string), typeof(string) }))
        {
            if (name == "op_Equality") return Primitive("native.cil.text-equal");
            if (name == "op_Inequality") return Primitive("native.cil.text-not-equal");
            if (name == "Concat") return Primitive("native.cil.text-concat");
        }
        if(type==typeof(string)&&name=="Concat"&&parameters.Length>2&&parameters.All(t=>t==typeof(string)))return Primitive("native.adventure-script.concat");
        if(type==typeof(string)&&name=="Replace"&&parameters.SequenceEqual(new[]{typeof(string),typeof(string)}))return Primitive("native.adventure-script.string-replace");
        if (type == typeof(string) && name == "Contains" && parameters.SequenceEqual(new[] { typeof(string) })) return Primitive("native.extension.text-contains");
        if(type==typeof(string)&&name=="StartsWith"&&parameters.SequenceEqual(new[]{typeof(string)}))return Primitive("native.card-object.starts-with");
        if (type == typeof(List<IStatusManager>) && name == "get_Count") return Primitive("native.cil.status-count");
        if (type == typeof(List<IStatusManager>) && name == "get_Item" && parameters.SequenceEqual(new[] { typeof(int) })) return Primitive("native.cil.status-at");
        if (type == typeof(System.Linq.Enumerable) && name == "Count" && inputs.SequenceEqual(new[] { "status-list" })) return Primitive("native.cil.enumerable-status-count");
        if (type == typeof(Math) && name == "Ceiling" && parameters.SequenceEqual(new[] { typeof(double) })) return Primitive("native.cil.ceiling");
        if (type == typeof(Math) && (name == "Max" || name == "Min") && parameters.SequenceEqual(new[] { typeof(int), typeof(int) })) return Primitive("native.cil.int-" + name.ToLowerInvariant());
        return null;
    }
    public bool SupportsInstance(Type type) => false;
    private static string? CollectionType(Type type)
    {
        if(!type.IsGenericType)return null;var definition=type.GetGenericTypeDefinition();var full=definition.FullName??"";var iterator=full=="System.Collections.Generic.List`1+Enumerator";
        if(!iterator&&definition!=typeof(List<>)&&definition!=typeof(IEnumerable<>)&&definition!=typeof(ICollection<>)&&definition!=typeof(IReadOnlyList<>)&&definition!=typeof(System.Collections.ObjectModel.ObservableCollection<>)&&definition!=typeof(System.Collections.ObjectModel.Collection<>))return null;
        var element=type.GetGenericArguments()[0];var name=element==typeof(string)?"text":typeof(CardItem).IsAssignableFrom(element)?"card-view":typeof(IDataConfig).IsAssignableFrom(element)?"config":typeof(IStatusManager).IsAssignableFrom(element)?"status":element==typeof((IDataConfig,Action))?"effect":element==typeof(IBuffItem)||element==typeof(IBuffItemConfig)?"buff":element==typeof(Dictionary<string,string>)?"vars":null;
        return name==null?null:name+"-list"+(iterator?"-enumerator":"");
    }
    public CilEffectBinding? ResolveInstruction(System.Reflection.Emit.OpCode operation, MemberInfo member)
    {
        if (member is FieldInfo field && field.DeclaringType == typeof(ScriptExecutor.DiceWrapper) && field.Name == "OnRoll")
            return operation == System.Reflection.Emit.OpCodes.Stfld ? new CilEffectBinding(new[] { "dice-wrapper", TypeOf(field.FieldType) }, null, "native.dice.set-callback") : new CilEffectBinding(new[] { "dice-wrapper" }, TypeOf(field.FieldType), "native.dice.get-callback");
        if (member is ConstructorInfo constructor && operation == System.Reflection.Emit.OpCodes.Newobj)
        {
            if (constructor.DeclaringType == typeof(Dictionary<string, int>) && constructor.GetParameters().Length == 0)
                return new CilEffectBinding(Array.Empty<string>(), "int-map", "native.int-map.new");
            if(CollectionType(constructor.DeclaringType!) is string copied&&constructor.GetParameters().Length==1&&CollectionType(constructor.GetParameters()[0].ParameterType)!=null)return new CilEffectBinding(new[]{TypeOf(constructor.GetParameters()[0].ParameterType)},copied,copied=="status-list"?"native.collection.copy-status":"native.collection.copy");
            if(CollectionType(constructor.DeclaringType!)is string collection&&constructor.GetParameters().Length==0)return new CilEffectBinding(System.Array.Empty<string>(),collection,collection=="text-list"?"native.collection.new-string":collection=="status-list"?"native.collection.new-status":"native.collection.new-reference");
            if(constructor.DeclaringType==typeof((IDataConfig,Action)))return new CilEffectBinding(new[]{"config",TypeOf(typeof(Action))},"effect-entry","native.collection.effect-create");
            if(constructor.DeclaringType==typeof(DataConfig)&&constructor.GetParameters().Select(p=>p.ParameterType).SequenceEqual(new[]{typeof(string),typeof(DataType)}))return new CilEffectBinding(new[]{"text","i4"},"config","native.card-object.new-config");
            if (constructor.DeclaringType == typeof(Dice.State)) return new CilEffectBinding(new[] { "i4", "i4" }, "dice-state", "native.dice.state");
            if (constructor.DeclaringType == typeof(int?)) return new CilEffectBinding(new[] { "i4" }, "nullable-i4", identityArgument: 0);
        }
        if (member is Type target && operation == System.Reflection.Emit.OpCodes.Castclass && typeof(Delegate).IsAssignableFrom(target)) return new CilEffectBinding(new[] { "object" }, TypeOf(target), identityArgument: 0);
        if(member is Type configType&&(operation==System.Reflection.Emit.OpCodes.Isinst||operation==System.Reflection.Emit.OpCodes.Castclass)&&typeof(IDataConfig).IsAssignableFrom(configType))return new CilEffectBinding(new[]{"object"},"config","native.card-object.as-config");
        return Resolve(member);
    }
}
