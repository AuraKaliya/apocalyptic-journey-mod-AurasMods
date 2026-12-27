using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Score=Terrias.Roles.LoneerMorning;
using Effect=Terrias.Roles.LoneerMorning.PhraseEffect;

namespace Terrias.Presentation;

public sealed partial class MorningNotation
{
    private static string Symbols(string key)=>string.Join(" · ",key.Select(c=>"启承转合"[Score.Alphabet.IndexOf(c)]));
    private static string Description(Score.Phrase p)
    {
        string effect=p.Effect switch
        {
            Effect.Resonate=>"友方全体余音 +"+p.Amount,
            Effect.Sustain=>"友方全体护盾翻倍，正面状态层数 +"+p.Amount,
            Effect.Dissonance=>"敌方全体负面状态层数翻倍",
            Effect.Finale=>"对敌方全体造成 "+p.Amount+" + 友方状态种类数 × 敌方状态种类数的伤害",
            Effect.Tune=>"自身余音 +"+p.Amount+"，友方全体余音 +"+p.Amount,
            Effect.Ensemble=>"获得等同友方状态种类总数的超凡",
            Effect.Return=>"友方全体获得 "+p.Amount+" 层重生",
            _=>""
        };
        if(p.Draw!=0)effect+=(effect.Length==0?"":"，")+"友方全体各抽 "+p.Draw+" 张牌";
        return effect;
    }
    private static string[] Row(string pattern)
    {
        var p=Score.ResolvePhrase(pattern);
        return new[]{pattern.Length==0?"其余组合":Symbols(pattern),p.Name,Description(p)};
    }
    internal static readonly NotationLayout Layout=BuildLayout();
    private static NotationLayout BuildLayout()
    {
        var hints=new Dictionary<string,HoverTable>(StringComparer.Ordinal);
        void Add(string key,IEnumerable<string[]> rows)=>hints.Add(key,new HoverTable(
            (key.Length==3?"已成曲　":"当前星谱　")+Symbols(key),new[]{"音列","曲名","效果"},rows));
        foreach(char first in Score.Alphabet)
        {
            Add(first.ToString(),Score.Phrases.Keys.Where(k=>k[0]==first).OrderBy(k=>k,StringComparer.Ordinal).Select(Row).Append(Row("")));
            foreach(char second in Score.Alphabet)
            {
                string pair=first.ToString()+second;
                Add(pair,Score.Alphabet.Select(last=>Row(pair+last)));
                foreach(char last in Score.Alphabet)Add(pair+last,new[]{Row(pair+last)});
            }
        }
        return new NotationLayout(148,326,.61f,6,42,.58f,new[]{
            new NotationSlot(0,146,48,92,46),new NotationSlot(146,80,48,173,45),new NotationSlot(226,100,47,253,45)
        },hints,Score.PrayerSkill,Score.GuidanceLabelKey,"当前指引　",.2f,.52f,.18f);
    }
}
