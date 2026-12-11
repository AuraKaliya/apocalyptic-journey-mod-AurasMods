using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;

namespace Terrias.Presentation;

/// <summary>One open volume resolves the game's text markup against the same catalogue as the record.</summary>
internal sealed class ArchiveText
{
    private readonly IContentApi catalog;
    private readonly ScopeRef scope;
    private readonly Dictionary<string,string> names=new(StringComparer.Ordinal);
    internal ArchiveText(IContentApi catalog,ScopeRef scope){this.catalog=catalog;this.scope=scope;}

    internal string Plain(string value)
    {
        string text=Regex.Replace(value,@"<br\s*/?>","\n",RegexOptions.IgnoreCase);
        text=Regex.Replace(text,@"</?[\w-]+(?:=[^<>]*)?>","").Trim();
        return Regex.Replace(text,@"\{([*\w.-]+)\}",match=>
        {
            string key=match.Groups[1].Value;
            if(names.TryGetValue(key,out string name))return name;
            foreach(var kind in new[]{ContentKind.Buff,ContentKind.Keyword,ContentKind.Card,ContentKind.Blessing})
            {
                var row=catalog.ResolveNative(kind,key,scope);
                if(row.IsSuccess && !string.IsNullOrWhiteSpace(row.Value.Name))return names[key]=row.Value.Name;
            }
            return names[key]=match.Value;
        });
    }
    internal string Skill(string raw,string kind)
    {
        if(string.IsNullOrWhiteSpace(raw))return "";
        string Part(string tag)=>Regex.Match(raw,"<"+tag+">(.*?)</"+tag+">",RegexOptions.Singleline).Groups[1].Value;
        string title=Part("name"),description=Part("des"),cooldown=Part("cd");
        if(title.Length==0 || description.Length==0)return Plain(raw);
        return Plain(kind+"　"+title+(cooldown.Length==0?"":"　　"+cooldown)+"\n"+description);
    }
}
