using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Companions;

// A captured form and its entry card must agree even if the source only
// supplies translations, or the selected locale has a blank value.
internal static class CompanionNames
{
    internal static bool IsName(string key)=>key=="Name"||key.StartsWith("Name_",StringComparison.Ordinal);

    internal static Dictionary<string,string> Labels(IDictionary<string,string> source,bool captured)
    {
        var labels=source.Where(p=>IsName(p.Key)&&!string.IsNullOrWhiteSpace(p.Value))
            .ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        if(labels.Count==0&&captured)
        {
            labels["Name"]="未命名精灵";labels["Name_zh-Hant"]="未命名精靈";
            labels["Name_en"]="Unnamed Spirit";labels["Name_ja"]="名もなき精霊";
        }
        if(labels.Count>0&&!labels.ContainsKey("Name"))labels["Name"]=labels.Values.First();
        return labels;
    }

    internal static void FormatEntry(IDictionary<string,string> fields,IReadOnlyDictionary<string,string> formats,
        IDictionary<string,string> species)
    {
        var names=Labels(species,captured:true);
        foreach(string suffix in new[]{"","_en","_zh-Hant","_ja"})
        {
            string label=names.TryGetValue("Name"+suffix,out var translated)?translated:names["Name"];
            foreach(string prop in new[]{"Name"+suffix,"Description"+suffix})
                if(formats.TryGetValue(prop,out var text))fields[prop]=text.Replace("{name}",label);
        }
    }
}
