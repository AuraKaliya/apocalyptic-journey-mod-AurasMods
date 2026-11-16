using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>DiceIcon's three numeral-scramble tweens share Unity RNG and DOTween's last seed.</summary>
public static class NativeDicePresentation
{
    public static long Add(SnapshotBuilder state,long owner,float delay,float duration,int length)
    {
        var battle=state.Entities.Values.Single(e=>e.Kind==EntityKind.Battle);
        if(!battle.Fields.TryGetValue("presentation/stringScrambleKnown",out var known)||!known.AsBoolean())throw new NotSupportedException("Capture the observed DOTween scramble state before admitting dice presentation.");
        if(battle.Fields["presentation/dotweenDefaultEase"].AsText()!="OutQuad")throw new NotSupportedException("Dice text uses a different global DOTween ease.");
        var id=NativePresentationTimeline.Request(state,owner,"dice-text",delay+duration,"");state.Entities[id]=state.Entities[id].WithField("dice/delay",StateValue.Float32(delay)).WithField("dice/duration",StateValue.Float32(duration)).WithField("dice/length",StateValue.Int32(length));return id;
    }
    public static void Begin(SnapshotBuilder state,int value,int bonus)
    {
        var battle=state.Entities.Values.Single(e=>e.Kind==EntityKind.Battle);var role=state.Entities.Values.Single(e=>e.Kind==EntityKind.Adventure);var culture=CultureInfo.GetCultureInfo(role.Fields[NativeDifficultyPrograms.CultureField].AsText());
        if(!battle.Fields["presentation/diceContainerPresent"].AsBoolean())throw new NullReferenceException("Missing native dice icon container.");
        if(!battle.Fields["presentation/diceRangePresent"].AsBoolean()){NativePresentationTimeline.Request(state,battle.Id,"dice-missing-range",.4f,"");return;}
        if(bonus!=0){Add(state,battle.Id,.6f,.2f,1);Add(state,battle.Id,.8f,.1f,value.ToString(culture).Length);}
        Add(state,battle.Id,.2f,battle.Fields["presentation/diceDuration"].AsFloat32(),unchecked(value-bonus).ToString(culture).Length);
    }
    internal static void Step(SnapshotBuilder state,StateEntity tween,float elapsed)
    {
        if(tween.Fields["killed"].AsBoolean()||elapsed<tween.Fields["dice/delay"].AsFloat32())return;
        var duration=tween.Fields["dice/duration"].AsFloat32();var position=Math.Min(duration,Math.Max(0,elapsed-tween.Fields["dice/delay"].AsFloat32()));var t=duration<=0?1f:(float)((double)position/duration);var ease=(float)(-(double)t*(t-2f));var length=tween.Fields["dice/length"].AsInt32();
        if(length-Math.Max(0,Math.Min(length,(int)Math.Round((double)(float)length*ease,MidpointRounding.ToEven)))<=0)return;
        var battle=state.Entities.Values.Single(e=>e.Kind==EntityKind.Battle);var last=battle.Fields["presentation/stringScrambleSeed"].AsInt32();int next;
        do{next=NativeCapturedRandom.UnityRange(state,0,10);}while(next==last);
        state.Entities[battle.Id]=state.Entities[battle.Id].WithField("presentation/stringScrambleSeed",StateValue.Int32(next));
    }
}
