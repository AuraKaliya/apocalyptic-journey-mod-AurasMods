using System;
using System.Collections.Generic;
namespace Aura.Core.Combat.Cards;

internal sealed partial class NativeCombatCards
{
    internal DataConfig? FormPhysicalData(string instance)=>known.TryGetValue(instance,out var original)?original:null;
    internal DataConfig PrepareFormCard(string instance,string definition,string name,string portrait)
    {
        if(!known.TryGetValue(instance,out var data)||!data.data.TryGetValue("Id",out var original)||original!=definition)
            throw new InvalidOperationException("The newly created physical form card was replaced.");
        // DataConfig(string,DataType) shares its table with the native definition cache.
        data.data=new Dictionary<string,string>(data.data,StringComparer.Ordinal);
        foreach(string suffix in new[]{"","_en","_zh-Hant","_ja"})data.data["Name"+suffix]=name;
        if(!string.IsNullOrWhiteSpace(portrait))data.data["Icon"]=portrait;
        return data;
    }
}
