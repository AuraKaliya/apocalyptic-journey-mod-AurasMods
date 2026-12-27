using System;
using System.Collections.Generic;
namespace Aura.Core.Combat.Cards;

// The host wraps data in a ReadOnlyDictionary on every assignment. Finish the
// private row before publishing it, including all translations used by Localize.
internal static class RoleCardFace
{
    internal static readonly string[] Labels={"Name","Name_zh-Hant","Name_en","Name_ja","Icon"};
    internal static void Apply(DataConfig card,string template,IDictionary<string,string> career,
        string fallback,string portrait,IReadOnlyDictionary<string,string>? titles=null)
    {
        var row=new Dictionary<string,string>(card.data,StringComparer.Ordinal){["Id"]=template};
        string Name(string key,string other)=>career.TryGetValue(key,out var name)&&!string.IsNullOrWhiteSpace(name)?name:other;
        var primary=Name("Name",fallback);
        foreach(var suffix in new[]{"","_zh-Hant","_en","_ja"})
        {
            var name=Name("Name"+suffix,primary);
            row["Name"+suffix]=titles!=null&&titles.TryGetValue(suffix,out var pattern)?pattern.Replace("{role}",name):name;
        }
        if(!string.IsNullOrWhiteSpace(portrait))row["Icon"]=portrait;
        card.data=row;
    }
}

internal sealed partial class NativeCombatCards
{
    internal DataConfig? FormPhysicalData(string instance)=>known.TryGetValue(instance,out var original)?original:null;
    internal DataConfig PrepareFormCard(string definition,string career,string name,string portrait)
    {
        var row=GameConfigManager.Instance.AllowedRow(DataType.Career,career)??throw new InvalidOperationException("所选职业已失效。");
        var data=new DataConfig(definition,DataType.Card);
        if(!data.data.TryGetValue("Id",out var original)||original!=definition)
            throw new InvalidOperationException("化身牌模板已变更。");
        RoleCardFace.Apply(data,definition,row,name,portrait);
        return data;
    }
}
