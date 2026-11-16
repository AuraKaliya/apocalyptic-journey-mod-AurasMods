using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeAdventureWorldImport
{
    public static BattleSnapshot Import(BattleSnapshot source,RuleArchiveCandidate rules,JObject inventory,IReadOnlyDictionary<string,string> blobs)
    {
        var manifest=NativeAdventureManifest.Read(rules);var role=source.Entities.Single(e=>e.Kind==EntityKind.Adventure);var battle=source.Entities.Single(e=>e.Kind==EntityKind.Battle);
        if(!role.Fields.TryGetValue("adventure/captureVersion",out var version)||version.AsInt32()!=1)throw new NotSupportedException("Recapture the adventure with diagnostic v22.");
        if(battle.Fields["network/connectionCount"].AsInt32()!=1||!battle.Fields["network/playerIsServer"].AsBoolean())throw new NotSupportedException("The ordinary adventure contract requires one local authoritative player.");
        if(battle.Fields.TryGetValue("fight/IsFake",out var fake)&&fake.AsBoolean()&&!battle.Fields.ContainsKey("entry/roleBackup"))throw new NotSupportedException("A mid-fakefight capture requires its pre-fight serialized role; start from the preceding admitted adventure boundary.");
        var imported=NativeBattleWorldImport.Import(source,rules,inventory,blobs).Fork();role=imported.Entities[role.Id];
        foreach(var key in new[]{"map/root","map/current","map/normal/_level","role/enchantmentOrder","relics/version","unarmedRelics/version","blessings/version"})if(!role.Fields.ContainsKey(key))throw new NotSupportedException("Missing adventure source: "+key);
        var assets=(JObject)manifest["assets"]!;if(!role.Fields.ContainsKey("map/layoutVisualCount"))role=role.WithField("map/layoutVisualCount",StateValue.Int32((int)assets["mapLayoutVisualCount"]!));if(!role.Fields.ContainsKey("destiny/baseCost"))role=role.WithField("destiny/baseCost",StateValue.Int32((int)assets["destinyBaseCost"]!));
        if(role.Fields.TryGetValue("adventure/terminal",out var terminal))imported.Entities[terminal.AsReference()]=imported.Entities[terminal.AsReference()].WithField("nativeRules",StateValue.Text(rules.UniverseHash));
        imported.Entities[role.Id]=role.WithField(NativeAdventureContract.Admitted,StateValue.Boolean(true));
        if(!role.Fields.ContainsKey("rest/foodCreated")||!role.Fields.ContainsKey("rest/foods"))throw new NotSupportedException("The shared food lifetime was not captured.");
        var world=imported.Build();var environment=new NativeBattleEnvironment(world,rules,new Dictionary<string,NativeDamageType>());return environment.AdmitAdventureChoices(world);
    }
}
