using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> RoleApiBindings=>new[]{"get-Hp","get-MaxHp","get-Power","get-MaxPower","get-MoneyMultiplier","set-MoneyMultiplier","get-MainVarUpperBound","get-SecondaryVarUpperBound","get-OtherVarUpperBound","choose-vars","unarmed","set-power"}
        .Select(key=>new KeyValuePair<string,RulePrimitive>("native.role-api."+key,(s,a)=>new NativeBattleEnvironment(s,this).RoleApi(key,a)));
    private StateValue? RoleApi(string key,IReadOnlyList<StateValue>a)
    {
        if(key.StartsWith("get-",StringComparison.Ordinal)){var name=key.Substring(4);return name=="Power"?Field(player,"player/curPowerCount"):name=="MaxPower"?Field(player,"player/maxPowerCount"):Field(adventure,name=="Hp"?"role/san":name=="MaxHp"?"role/maxSan":"role/"+name);}
        if(key=="set-MoneyMultiplier"){Write(adventure,"role/MoneyMultiplier",a[0]);return null;}
        if(key=="unarmed")return StateValue.Reference(NativeCollections.Create(state,Field(adventure,"unarmedRelics").AsReferences()));
        if(key=="set-power"){SetPlayerPower(a[0].AsInt32());return null;}
        var list=NativeCollections.Create(state,Array.Empty<long>());foreach(var value in RoleSequence("role/chooseVars")){var cell=CilHeap.Next(state);state.Entities[cell]=new StateEntity(cell,EntityKind.StateBlock,"aura:string-cell/v1",0,StateLifetime.Instance,new Dictionary<string,StateValue>{["value"]=StateValue.Text(value)});Write(list,"items",StateValue.References(Field(list,"items").AsReferences().Concat(new[]{cell})));}return StateValue.Reference(list);
    }
    private void SetPlayerPower(int value)
    {var old=Int(player,"player/curPowerCount");if(value<old)Write(battle,"player/TotalCost",StateValue.Int32(unchecked(Int(battle,"player/TotalCost")+old-value)));Write(player,"player/curPowerCount",StateValue.Int32(Math.Max(0,value)));}
}
