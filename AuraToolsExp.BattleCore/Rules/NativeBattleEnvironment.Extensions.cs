using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> ExtensionBindings => new[] { "buff-config", "definition", "dynamic", "dynamic-get", "dynamic-get-zero", "dynamic-set", "text-contains", "null", "log", "achievement", "level", "enemy-level", "payload-id", "payload-damageType", "role", "blessings", "truth", "clear-status", "payload", "route", "PureChangeHp", "ChangeMaxHp", "RemoveBuff", "RemoveAllBadBuff", "is-player", "power", "power-empty", "power-payload", "draw-valid", "draw-refill", "shuffle-event", "random-card", "change-skill", "process-effect", "spend", "popularity-buff", "popularity", "refresh-skills", "add-deck-targets", "restore-add-deck", "add-deck", "random-pool", "unarmed-create", "relic-own-finish", "equip-allowed", "relic-context", "equip-move", "dirty-relic-views", "old-relic-views", "old-view-owner", "relic-configs", "relic-view-add", "relic-view-finish" }
        .Concat(new[]{"player-count","enemy-count","repeat-count","repeat-more","difficulty","power-cost","max-power","dynamic-item","dynamic-has","deck-arguments","deck-route","ui-present","cache-tag","has-init","relic-dirty","battle","cache-tag-arg"}).Select(key => new KeyValuePair<string, RulePrimitive>("native.extension." + key, (s,a) => new NativeBattleEnvironment(s,this).ExtensionStep(key,a)));
    private StateValue? ExtensionStep(string op, IReadOnlyList<StateValue> a)
    {
        var owner = a.Count > 0 && a[0].Kind == StateValueKind.EntityReference ? a[0].AsReference() : 0;
        switch (op)
        {
            case "battle":return StateValue.Reference(battle);case "cache-tag-arg":RefreshCardTags(a[1].AsReference());return null;
            case "buff-config": return Field(owner, "config");
            case "definition":
                return StateValue.Reference(DefinitionMap(new JObject { ["hash"] = state.Entities[owner].Definition, ["fields"] = Definition(owner) }));
            case "dynamic": return Field(owner, "status/dynamicMap");
            case "dynamic-get": case "dynamic-get-zero": if (owner == 0) throw new ArgumentNullException("dictionary"); return NativeFloatMaps.Get(state, owner, a[1], op == "dynamic-get" ? a[2] : StateValue.Float32(0));
            case "dynamic-item": return NativeFloatMaps.Get(state, owner, a[1]);
            case "dynamic-has": return StateValue.Boolean(NativeFloatMaps.Contains(state, owner, a[1]));
            case "player-count": return Field(battle,"entry/playerCount");
            case "enemy-count": return Field(battle,"enemy/count");
            case "difficulty": return StateValue.Text(Int(adventure, "save/HardLevel").ToString(culture));
            case "power-cost": return Field(battle, "player/TotalCost");
            case "max-power":
                NativeCommonApi.ChangeMaximumPower(state, player, NativeCombatNumbers.TextToInt(a[0].AsText(), culture)); return null;
            case "repeat-count": return StateValue.Int32(NativeCommonApi.RepeatCount(state, owner, a[1], a[2]));
            case "repeat-more": return StateValue.Boolean(a[0].AsInt32() < a[1].AsInt32());
            case "dynamic-set": NativeFloatMaps.Set(state, owner, a[1], a[2]); return null;
            case "text-contains": return StateValue.Boolean(a[0].AsText().Contains(a[1].AsText()));
            case "null": return StateValue.Boolean(owner == 0 || state.Entities[owner].Fields.TryGetValue("status/isNull", out var missing) && missing.AsBoolean());
            case "log": Trace("script-log:" + a[1].AsText()); return null;
            case "achievement":
                var name = a[0].AsText(); var target = name == "achievement_nana_devour_teammate" ? 1 : name == "achievement_extraordinary_9999" ? 9999 : throw new NotSupportedException("Unbound achievement target: " + name);
                var key = "account/gain/" + name; var before = state.Entities[adventure].Fields.TryGetValue(key, out var old) ? old.AsInt32() : 0;
                if (before != -999) Write(adventure, key, StateValue.Int32(Math.Max(before, Math.Min(target, Math.Max(0,a[1].AsInt32()))))); return null;
            case "level": return Field(battle, "enemy/adventureLevel");
            case "enemy-level": return Field(battle, "enemy/settlementMultiplier");
            case "payload-id": return Field(owner, "field/Id");
            case "payload-damageType": return Field(owner, "field/damageType");
            case "role": return StateValue.Reference(adventure);
            case "blessings":
                if (state.Entities[adventure].Fields.TryGetValue("collections/blessings", out var reference)) return reference;
                var alias = CilHeap.Next(state); state.Entities[alias] = new StateEntity(alias, EntityKind.StateBlock, NativeCollections.Alias, adventure, StateLifetime.Adventure,
                    new Dictionary<string, StateValue> { ["source"] = StateValue.Reference(adventure), ["itemsField"] = StateValue.Text("blessings"), ["versionField"] = StateValue.Text("blessings/version") });
                Write(adventure,"collections/blessings",StateValue.Reference(alias)); return StateValue.Reference(alias);
            case "truth": return StateValue.Boolean(a[0].Kind == StateValueKind.Boolean ? a[0].AsBoolean() : a[0].AsInt32() != 0);
            case "clear-status": Write(owner,"status",StateValue.Reference(0)); return null;
            case "payload": return StateValue.Reference(EventPayloadState.Allocate(state,new RuleEventPayload("ScriptExecuteData",new[]{"ScriptExecuteData","ISourceData","System.ValueType","System.Object"},new Dictionary<string,StateValue>{["MethodName"]=a[2],["Executor"]=a[0],["Arguments"]=a[1]})));
            case "route": return StateValue.Boolean(TrySendOnline(owner,a[2].AsText(),new[]{a[1].AsText()}));
            case "PureChangeHp": return StateValue.Int32(unchecked(Int(owner,"status/curHp")+int.Parse(a[1].AsText(),culture)));
            case "ChangeMaxHp":
                var gain = NativeCombatNumbers.TextToInt(a[1].AsText(),culture);
                if (Bool(owner,"unit/isFightPlayer")) gain=NativeCombatNumbers.UncheckedInt(Math.Round((float)((double)(float)gain*Field(battle,"debug/playerMaxHpGainMultiplier").AsFloat32()),MidpointRounding.ToEven));
                return StateValue.Int32(unchecked(Int(owner,"status/maxHp")+gain));
            case "RemoveBuff": return StateValue.References(Field(owner,"buffs").AsReferences().Where(buff=>Field(buff,"BuffId").AsText()==a[1].AsText()).Take(1));
            case "RemoveAllBadBuff": var type=a[1].AsText()=="1"?"正面":"负面"; return StateValue.References(Field(owner,"buffs").AsReferences().Where(buff=>(string?)Definition(Ref(buff,"config"))["Type"]==type));
            case "is-player": return Field(owner,"unit/isFightPlayer");
            case "power": var delta=NativeCombatNumbers.TextToInt(a[0].AsText(),culture); SetPlayerPower(unchecked(Int(player,"player/curPowerCount")+delta)); return StateValue.Boolean(delta<0);
            case "power-empty": return StateValue.Boolean(a[0].AsBoolean()&&Int(player,"player/curPowerCount")<=0);
            case "power-payload": return a[1].AsText()=="CostPower"?StateValue.Reference(EventPayloadState.Allocate(state,new RuleEventPayload("PowerData",new[]{"PowerData","ISourceData","System.ValueType","System.Object"},new Dictionary<string,StateValue>{["Id"]=StateValue.Text(Id(owner))}))):StateValue.Reference(0);
            case "draw-valid": return StateValue.Boolean(Bool(owner,"unit/isFightPlayer")&&NativeCombatNumbers.TextToInt(a[1].AsText(),culture)>0);
            case "draw-refill": return StateValue.Boolean(Cards(CardZoneKind.Draw).Count==0||Cards(CardZoneKind.Draw).Count<a[0].AsInt32());
            case "shuffle-event": return StateValue.Text("Shuffle"+Id(player));
            case "random-card":
                if (!Bool(owner,"unit/isFightPlayer")) return StateValue.Reference(0);
                var card=NewConfig(a[1].AsText(),"Card",player,false); var pile=Cards(CardZoneKind.Draw); pile.Add(card); Zone(CardZoneKind.Draw,pile); RefreshCardTags(card);
                var index=NativeDiceState.Roll(state,"fight/default",0,pile.Count-1); var last=pile[pile.Count-1]; pile[pile.Count-1]=pile[index]; pile[index]=last; Zone(CardZoneKind.Draw,pile); return StateValue.Reference(card);
            case "change-skill":
                var shift=int.Parse(a[1].AsText(),culture); foreach(var cooldown in state.Entities[adventure].Fields.Keys.Where(k=>k.StartsWith("skillTime/",StringComparison.Ordinal)).ToArray()) Write(adventure,cooldown,StateValue.Int32(Math.Max(0,unchecked(Int(adventure,cooldown)+shift)))); RefreshSkillViews(); return null;
            case "process-effect": NativeEffectRules.Play(state,a[1].AsReference(),new[]{a[1].AsReference()},a[2].AsText()); return null;
            case "spend":
                var config=Ref(owner,"config"); var uses=Variable(config,"IdolPopularitySpendCount"); var basis=NativeCombatNumbers.TextToInt(a[1].AsText(),culture); var step=NativeCombatNumbers.TextToInt(a[2].AsText(),culture); var cost=unchecked(basis+step*uses);
                if (Ref(owner,"Self")==0||Popularity<cost) return StateValue.Boolean(false);
                Write(adventure,"role/special/popularity",StateValue.Text(unchecked(Popularity-cost).ToString(culture))); NativeCilPrimitives.Write(state,config,"IdolPopularitySpendCount",StateValue.Text(unchecked(uses+1).ToString(culture))); NativeCilPrimitives.Write(state,config,"DesVal1",StateValue.Text(unchecked(basis+step*(uses+1)).ToString(culture))); return StateValue.Boolean(true);
            case "popularity-buff": return StateValue.Reference(Field(Ref(owner,"Self"),"buffs").AsReferences().FirstOrDefault(buff=>Field(buff,"BuffId").AsText()=="buff_popularity"));
            case "popularity": return StateValue.Int32(Popularity);
            case "refresh-skills": RefreshSkillViews(); return null;
            case "add-deck-targets":
                var original=Ref(owner,"status"); Write(owner,"extension/deckPrevious",StateValue.Reference(original));
                return StateValue.References(original!=0?new[]{original}:NativeStatusLists.Read(state,NativeStatusLists.ObjectList(state,owner)).Where(unit=>unit!=0&&!Bool(unit,"status/isNull")));
            case "restore-add-deck": Write(owner,"status",Field(owner,"extension/deckPrevious"));RemoveFields(owner,k=>k=="extension/deckPrevious");return null;
            case "add-deck":
                var recipient=Ref(owner,"status");if(recipient==0||Bool(recipient,"unit/isPartner")||Bool(recipient,"unit/destroyed"))return StateValue.Reference(0);
                var created=NewConfig(a[1].AsText(),"Card",player,false);var self=Ref(owner,"Self");if(self==0||!Bool(self,"unit/isFightPlayer"))return StateValue.Reference(0);
                var used=a[2].Kind==StateValueKind.Boolean?a[2].AsBoolean():a[2].AsInt32()!=0;var zone=used?CardZoneKind.Discard:CardZoneKind.Draw;var added=Cards(zone);added.Add(created);
                if(!used){var random=NativeDiceState.Roll(state,"fight/default",0,added.Count-1);added[added.Count-1]=added[random];added[random]=created;}Zone(zone,added);return StateValue.Reference(created);
            case "deck-arguments":var arguments=CilHeap.Next(state);state.Entities[arguments]=new StateEntity(arguments,EntityKind.StateBlock,"native:ScriptArguments",0,StateLifetime.Continuation,new Dictionary<string,StateValue>{["0"]=a[0],["1"]=StateValue.Boolean(a[1].Kind==StateValueKind.Boolean?a[1].AsBoolean():a[1].AsInt32()!=0),["length"]=StateValue.Int32(2)});return StateValue.Reference(arguments);
            case "deck-route":return StateValue.Boolean(TrySendOnline(owner,"AddCardToDeckById",new[]{a[1].AsText(),a[2].AsBoolean().ToString()}));
            case "ui-present":return Field(battle,"ui/present");
            case "cache-tag":RefreshCardTags(owner);return null;
            case "random-pool": return StateValue.References(DrawRewardDefinitions(a[0].AsText(),int.Parse(a[1].AsText(),culture)));
            case "unarmed-create":
                if(!Bool(battle,"role/relicListenersExact"))throw new NotSupportedException("Native relic collection listeners differ.");
                var relic=NewConfig(a[0].AsText(),"Relic",player,false);ReplaceRoleRelics("unarmedRelics",Field(adventure,"unarmedRelics").AsReferences().Concat(new[]{relic}));Write(adventure,"role/relicGets/"+a[0].AsText(),StateValue.Boolean(true));return StateValue.Reference(relic);
            case "relic-own-finish":Write(adventure,"role/relicOwnSc/"+Field(owner,"vars/InstanceID").AsText(),StateValue.Boolean(true));Write(adventure,"account/items/Relic/"+Field(owner,"definitionId").AsText(),StateValue.Boolean(true));return null;
            case "equip-allowed":return StateValue.Boolean(!Bool(adventure,"role/IsMoveOn")&&!Bool(battle,"scene/breaks")&&!Bool(battle,"scene/gameEntry")&&Field(adventure,"relics").AsReferences().Count<6&&Field(adventure,"unarmedRelics").AsReferences().Contains(owner));
            case "relic-context":var task=CilHeap.Next(state);state.Entities[task]=new StateEntity(task,EntityKind.PendingEffect,"aura:relic-acquire/v1",adventure,StateLifetime.Continuation,new Dictionary<string,StateValue>{["config"]=a[0],["flow/destroyToken"]=StateValue.Reference(0)});return StateValue.Reference(task);
            case "equip-move":var unarmed=Field(adventure,"unarmedRelics").AsReferences().ToList();unarmed.Remove(owner);ReplaceRoleRelics("unarmedRelics",unarmed);ReplaceRoleRelics("relics",Field(adventure,"relics").AsReferences().Concat(new[]{owner}));return null;
            case "dirty-relic-views":return StateValue.References(state.Entities.Values.Where(e=>e.Definition=="native:TopBarUI"&&!e.Fields["destroyed"].AsBoolean()&&e.Fields["relicDirty"].AsBoolean()).Select(e=>e.Id));
            case "old-relic-views":var oldViews=Field(owner,"relicViews");Write(owner,"relicDirty",StateValue.Boolean(false));Write(owner,"relicViews",StateValue.References(Array.Empty<long>()));return oldViews;
            case "old-view-owner":Write(owner,"destroyed",StateValue.Boolean(true));return StateValue.Int64(owner);
            case "has-init":return StateValue.Boolean(Definition(owner)["InitScript"]!=null);
            case "relic-dirty":return StateValue.Boolean(state.Entities.Values.Any(e=>e.Definition=="native:TopBarUI"&&!e.Fields["destroyed"].AsBoolean()&&e.Fields["relicDirty"].AsBoolean()));
            case "relic-configs":var relicList=CilHeap.Next(state);state.Entities[relicList]=new StateEntity(relicList,EntityKind.StateBlock,NativeCollections.Alias,adventure,StateLifetime.Continuation,new Dictionary<string,StateValue>{["source"]=StateValue.Reference(adventure),["itemsField"]=StateValue.Text("relics"),["versionField"]=StateValue.Text("relics/version")});return StateValue.Reference(relicList);
            case "relic-view-add":var view=CilHeap.Next(state);state.Entities[view]=new StateEntity(view,EntityKind.StateBlock,"native:RelicView",owner,StateLifetime.Instance,new Dictionary<string,StateValue>{["config"]=a[1],["destroyed"]=StateValue.Boolean(false),["equipped"]=StateValue.Boolean(true)});Write(owner,"relicViews",StateValue.References(Field(owner,"relicViews").AsReferences().Concat(new[]{view})));return null;
            case "relic-view-finish":Write(owner,"moneyDirty",StateValue.Boolean(true));return null;
            default: throw new NotSupportedException(op);
        }
    }
    private long DefinitionMap(JObject row)
    {
        var hash = (string)row["hash"]!;
        if (state.Entities[battle].Fields.TryGetValue("definitions/" + hash, out var existing)) return existing.AsReference();
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:DefinitionMap", 0, StateLifetime.Instance,
            ((JObject)row["fields"]!).Properties().ToDictionary(p => "vars/" + p.Name, p => StateValue.Text((string?)p.Value ?? "")));
        Write(battle, "definitions/" + hash, StateValue.Reference(id)); return id;
    }
    private IReadOnlyList<long> DrawRewardDefinitions(string type,int count)
    {
        if(Field(battle,"runtime/zlinqHash").AsText()!="d82d892059e9b2b15ebb26dd095cca25be30b6106221f66d59bec044230b9649")throw new NotSupportedException("The native weighted-sum implementation differs.");
        var packs=new HashSet<string>(RoleSequence("account/enabledPacks"),StringComparer.OrdinalIgnoreCase);if(Int(battle,"network/connectionCount")<2)packs.Remove("cardpack_13");var unlocks=new HashSet<string>(RoleSequence("account/unlocks"),StringComparer.Ordinal);
        var rows=definitions.Values.Where(d=>(string?)d["type"]==type).OrderBy(d=>(int)d["ordinal"]!).Where(d=>{
            var f=d["fields"]!;var rarity=(string?)f["Rarity"]??"0";var pack=(string?)f["PackBelong"];if(string.IsNullOrWhiteSpace(pack))pack="cardpack_1";
            return packs.Contains(pack!.Trim())&&rarity!="7"&&(!(bool)d["locked"]!||unlocks.Contains((string)d["id"]!))&&(type=="Bless"?int.Parse((string)f["Weight"]!,culture)<=5:int.Parse(rarity,culture)<=3);
        }).ToArray();var selected=new List<long>();if(count<=0||rows.Length==0)return selected;
        var weights=rows.Select(d=>type=="Bless"?(float)(10000d/rows.Length):((string)d["fields"]!["Rarity"]! switch{"1"=>8f,"2"=>5f,"3"=>2f,"4"=>1f,_=>throw new KeyNotFoundException()})).ToArray();
        // The pinned ZLinq Sum<float> uses a double accumulator, then narrows once.
        var accumulated=0d;foreach(var weight in weights)accumulated+=weight;var total=(float)accumulated;var remaining=Enumerable.Range(0,rows.Length).ToList();var repeat=count>rows.Length;
        for(var draw=0;draw<count;draw++)
        {
            var roll=NativeDiceState.Roll(state,"map",0,999999);var boundary=(float)((double)(float)roll/1000000f*total);var sum=0f;
            foreach(var candidate in remaining.ToArray())
            {
                sum=(float)((double)sum+weights[candidate]);if(!(boundary<sum))continue;var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,"aura:reward-definition/v1",adventure,StateLifetime.Continuation,new Dictionary<string,StateValue>{["definition"]=StateValue.Text((string)rows[candidate]["id"]!)});selected.Add(id);
                if(!repeat){remaining.Remove(candidate);total=(float)((double)total-weights[candidate]);}break;
            }
        }
        if(selected.Count<count)Trace("native:reward-command-shortfall");return selected;
    }
}
