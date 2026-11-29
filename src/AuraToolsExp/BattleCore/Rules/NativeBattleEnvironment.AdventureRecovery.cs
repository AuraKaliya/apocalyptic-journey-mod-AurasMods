using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> AdventureRecoveryBindings=>new[]{"restore-begin","restore-lists","escape-begin","escape-player-event","escape-score","escape-level-event","has-event","escape-finish"}.Select(key=>new KeyValuePair<string,RulePrimitive>("native.adventure-recovery."+key,(s,a)=>new NativeBattleEnvironment(s,this).AdventureRecovery(key,a)));
    private long SerializeRoleConfig(long config)=>AdventureObject("serialized-config",state.Entities[config].Fields.Where(p=>p.Key.StartsWith("vars/",StringComparison.Ordinal)||p.Key is "definitionId" or "dataType").Concat(new[]{new KeyValuePair<string,StateValue>("definitionHash",StateValue.Text(state.Entities[config].Definition))}).ToDictionary(p=>p.Key,p=>p.Value));
    private long DeserializeRoleConfig(long backup)
    {var row=state.Entities[backup];var config=NewConfig(row.Fields["definitionId"].AsText(),row.Fields["dataType"].AsText(),PersistentCardOwner,false);RemoveFields(config,key=>key.StartsWith("vars/",StringComparison.Ordinal));foreach(var value in row.Fields.Where(p=>p.Key.StartsWith("vars/",StringComparison.Ordinal)))Write(config,value.Key,value.Value);RemoveFields(Ref(config,"executor"),key=>key.StartsWith("program/",StringComparison.Ordinal));return config;}
    private void SaveRoleForBattle()
    {
        var fields=state.Entities[adventure].Fields.Where(p=>p.Key.StartsWith("role/vars/",StringComparison.Ordinal)||p.Key.StartsWith("role/special/",StringComparison.Ordinal)||p.Key.StartsWith("skillTime/",StringComparison.Ordinal)||p.Key is "role/money" or "role/san" or "role/maxSan" or "role/IsStarted").ToDictionary(p=>p.Key,p=>p.Value);
        fields["career"]=StateValue.Reference(SerializeRoleConfig(Ref(adventure,"career")));fields["cards"]=StateValue.References(Cards(CardZoneKind.PermanentDeck).Select(SerializeRoleConfig));fields["reserve"]=StateValue.References(Cards(CardZoneKind.Reserve).Select(SerializeRoleConfig));foreach(var key in new[]{"relics","blessings"})fields[key]=StateValue.References(Field(adventure,key).AsReferences().Select(SerializeRoleConfig));foreach(var ench in state.Entities[adventure].Fields.Where(p=>p.Key.StartsWith("role/enchantment/",StringComparison.Ordinal)))fields[ench.Key]=StateValue.Reference(SerializeRoleConfig(ench.Value.AsReference()));Write(battle,"entry/roleBackup",StateValue.Reference(AdventureObject("role-backup",fields)));
    }
    private void ReplaceDictionaryIdentity(string pointer,string prefix,string definition)
    {
        if(state.Entities[adventure].Fields.TryGetValue(pointer,out var previous)&&previous.AsReference()!=0)
        {var old=previous.AsReference();var contents=state.Entities[adventure].Fields.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal)).ToDictionary(p=>"value/"+p.Key.Substring(prefix.Length),p=>p.Value);var owner=AdventureObject("detached-map",contents);Write(old,"valueOwner",StateValue.Reference(owner));Write(old,"prefix",StateValue.Text("value/"));}
        var map=CilHeap.Next(state);state.Entities[map]=new StateEntity(map,EntityKind.StateBlock,definition,adventure,StateLifetime.Adventure,new Dictionary<string,StateValue>{["valueOwner"]=StateValue.Reference(adventure),["prefix"]=StateValue.Text(prefix),["comparer"]=StateValue.Text("ordinal")});Write(adventure,pointer,StateValue.Reference(map));
    }
    private void DetachRoleCollection(string field)
    {
        var aliases=state.Entities.Values.Where(row=>row.Definition==NativeCollections.Alias&&row.Fields["source"].AsReference()==adventure&&row.Fields["itemsField"].AsText()==field).ToArray();if(aliases.Length==0)return;
        var owner=AdventureObject("detached-list",new Dictionary<string,StateValue>{[field]=Field(adventure,field),[field+"/version"]=Field(adventure,field+"/version")});foreach(var alias in aliases)Write(alias.Id,"source",StateValue.Reference(owner));
    }
    private StateValue? AdventureRecovery(string key,IReadOnlyList<StateValue>a)
    {
        switch(key)
        {
            case "restore-begin":
                var backup=Ref(battle,"entry/roleBackup");Write(adventure,"role/Reward",StateValue.Int32(0));Write(adventure,"career",StateValue.Reference(DeserializeRoleConfig(Ref(backup,"career"))));Write(adventure,"role/money",Field(backup,"role/money"));RemoveFields(adventure,k=>k.StartsWith("role/vars/",StringComparison.Ordinal));foreach(var field in state.Entities[backup].Fields.Where(p=>p.Key.StartsWith("role/vars/",StringComparison.Ordinal)))Write(adventure,field.Key,field.Value);Write(adventure,"role/isDead",StateValue.Boolean(false));return StateValue.Reference(backup);
            case "restore-lists":
                var source=a[0].AsReference();Zone(CardZoneKind.PermanentDeck,Field(source,"cards").AsReferences().Select(DeserializeRoleConfig));Zone(CardZoneKind.Reserve,Field(source,"reserve").AsReferences().Select(DeserializeRoleConfig));foreach(var collection in new[]{"relics","blessings"}){DetachRoleCollection(collection);Write(adventure,collection,StateValue.References(Field(source,collection).AsReferences().Select(DeserializeRoleConfig)));Write(adventure,collection+"/version",StateValue.Int32(0));RemoveFields(adventure,k=>k=="collections/"+collection);}
                ReplaceDictionaryIdentity("integerMaps/skillTime","skillTime/",NativeIntegerMaps.Definition);ReplaceDictionaryIdentity("stringMaps/special","role/special/",NativeStringMaps.Definition);RemoveFields(adventure,k=>k.StartsWith("skillTime/",StringComparison.Ordinal)||k.StartsWith("role/special/",StringComparison.Ordinal)||k.StartsWith("role/enchantment/",StringComparison.Ordinal));foreach(var field in state.Entities[source].Fields.Where(p=>p.Key.StartsWith("skillTime/",StringComparison.Ordinal)||p.Key.StartsWith("role/special/",StringComparison.Ordinal)))Write(adventure,field.Key,field.Value);
                var enchants=new List<long>();foreach(var field in state.Entities[source].Fields.Where(p=>p.Key.StartsWith("role/enchantment/",StringComparison.Ordinal))){var config=DeserializeRoleConfig(field.Value.AsReference());enchants.Add(config);Write(adventure,field.Key,StateValue.Reference(config));}Write(adventure,"role/enchantmentOrder",StateValue.References(enchants));Write(adventure,"role/IsStarted",Field(source,"role/IsStarted"));return null;
            case "escape-begin":if(Field(battle,"fight/fightType").AsInt64()==0)return StateValue.Boolean(false);Write(battle,"fight/fightType",StateValue.Int64(9));Write(battle,"turn/donePlayers",StateValue.References(Array.Empty<long>()));Write(battle,"turn/announceCount",StateValue.Int32(0));return StateValue.Boolean(true);
            case "escape-player-event":return StateValue.Text("Escape"+Id(player));
            case "escape-score":Write(adventure,"role/sumFeat",StateValue.Int32(unchecked(Int(adventure,"role/sumFeat")+150*Int(battle,"win/rewardMultiplier"))));return null;
            case "escape-level-event":var high=new[]{"level_*0","level_10046","level_10048","level_10051"}.Contains(Field(battle,"fight/level").AsText());Write(adventure,"role/InHighTide",StateValue.Boolean(high));return StateValue.Text(high?"Winlevel_*0":"");
            case "has-event":return StateValue.Boolean(a[0].AsText().Length>0);
            case "escape-finish":Write(battle,"flow/terminal",StateValue.Symbol("BattleEscaped"));return null;
            default:throw new NotSupportedException(key);
        }
    }
}
