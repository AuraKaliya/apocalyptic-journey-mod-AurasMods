using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Aura.Core.Combat;

[Flags]
internal enum ExtraTargets { None=0, Friends=1, Enemies=2, All=Friends|Enemies }

internal static class ScriptTargets
{
    internal static readonly Regex Lexemes=new(@"(?x)
        (?<comment>//[^\n]*|/\*[\s\S]*?\*/)
        |(?<literal>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')
        |(?<id>[\p{L}_][\p{L}\p{N}_]*)
        |(?<number>\d+(?:\.\d+)?[fFdDmM]?)
        |(?<symbol>\?\.|=>|\+\+|--|==|!=|<=|>=|&&|\|\||[{}\[\]();:.,?+*/=<>&|%!-])
        |(?<space>\s+)|(?<unknown>.)",RegexOptions.CultureInvariant);

    // Read selector arguments only. Never execute a script or draw a random target for a preview.
    internal static ExtraTargets Read(string? code,bool allFriends=false)
    {
        if(string.IsNullOrEmpty(code)||!code!.Contains("SetStatus"))return ExtraTargets.None;
        var result=ExtraTargets.None;
        var tokens=Lexemes.Matches(code).Cast<Match>().Where(t=>!t.Groups["comment"].Success&&!t.Groups["space"].Success).ToArray();
        for(int i=0;i<tokens.Length;i++)
        {
            if(!tokens[i].Groups["id"].Success)continue;
            if(tokens[i].Value=="SetStatusById")return ExtraTargets.All;
            if(tokens[i].Value!="SetStatus")continue;
            if(i+3>=tokens.Length||tokens[i+1].Value!="("||!tokens[i+2].Groups["literal"].Success||tokens[i+3].Value!=")")
                return ExtraTargets.All;
            string filter=tokens[i+2].Value.Trim('"','\'');
            if(filter=="Self"||filter=="Target")continue;
            if(allFriends)result|=ExtraTargets.Friends;
            else if(filter.Contains("Friends")||filter.Contains("Target"))
            {
                if(filter.Contains("Friends"))result|=ExtraTargets.Friends;
                if(filter.Contains("Target"))result|=ExtraTargets.Enemies;
            }
            else return ExtraTargets.All;
        }
        return result;
    }
}
