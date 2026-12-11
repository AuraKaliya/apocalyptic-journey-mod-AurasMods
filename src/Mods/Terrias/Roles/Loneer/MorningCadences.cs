using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    internal const string PrayerSkill=Prayer;
    internal const string Alphabet=Notes;
    internal enum PhraseEffect { Draw,Resonate,Sustain,Dissonance,Finale,Tune,Ensemble,Return }
    internal sealed class Phrase
    {
        internal readonly string Pattern,Name;
        internal readonly int Draw,Amount;
        internal readonly PhraseEffect Effect;
        internal Phrase(string pattern,string name,PhraseEffect effect,int amount=0,int draw=0)
        {Pattern=pattern;Name=name;Effect=effect;Amount=amount;Draw=draw;}
    }
    internal static readonly Phrase Ordinary=new("","三声和弦",PhraseEffect.Draw,draw:1);
    internal static readonly IReadOnlyDictionary<string,Phrase> Phrases=new[]{
        new Phrase("SSS","急板",PhraseEffect.Resonate,1,2),
        new Phrase("UUU","长音",PhraseEffect.Sustain,2),
        new Phrase("TTT","失调",PhraseEffect.Dissonance),
        new Phrase("CCC","终止式",PhraseEffect.Finale,1),
        new Phrase("SUT","调律",PhraseEffect.Tune,1),
        new Phrase("UTC","合奏",PhraseEffect.Ensemble),
        new Phrase("TUS","回时",PhraseEffect.Return,30)
    }.ToDictionary(p=>p.Pattern,StringComparer.Ordinal);
    internal static Phrase ResolvePhrase(string pattern)=>Phrases.TryGetValue(pattern,out var p)?p:Ordinary;
    private static int PartyDrawCount(string pattern)=>ResolvePhrase(pattern).Draw;
    private static void Cadence(ICareerBoardTurn t,string pattern)
    {
        // Shared draws are applied by the party order, including repeated phrases.
        var p=ResolvePhrase(pattern);
        switch(p.Effect)
        {
            case PhraseEffect.Resonate:t.AddBuff(Resonance,p.Amount,CareerTargets.Allies);break;
            case PhraseEffect.Sustain:t.DoubleShields(CareerTargets.Allies);t.AdjustBuffs(CareerTargets.Allies,CareerBuffPolarity.Positive,p.Amount);break;
            case PhraseEffect.Dissonance:t.AdjustBuffs(CareerTargets.Enemies,CareerBuffPolarity.Negative,0,true);break;
            case PhraseEffect.Finale:
                int hit=(int)Math.Min(int.MaxValue,p.Amount+(long)t.BuffKinds(CareerTargets.Allies)*t.BuffKinds(CareerTargets.Enemies));
                t.Damage(hit,CareerTargets.Enemies);break;
            case PhraseEffect.Tune:t.AddBuff(Resonance,p.Amount);t.AddBuff(Resonance,p.Amount,CareerTargets.Allies);break;
            case PhraseEffect.Ensemble:t.AddBuff("buff_extraordinary",t.BuffKinds(CareerTargets.Allies));break;
            case PhraseEffect.Return:t.AddBuff("buff_rebirth",p.Amount,CareerTargets.Allies);break;
        }
    }
}
