using System;

namespace Aura.Core.Companions;

// Takes only values already observed for this candidate. No Unity lookup,
// mutable deck, RNG consumption, or mutation of the preview is allowed here.
internal static class CompanionIntentScoring
{
    internal static bool ResourcesAllow(string eligibility,int magic,int maximum,int preparedCharges)=>eligibility switch
    {
        "missing-magic-at-least-2"=>maximum-magic>=2,
        "no-pending-numeric-bonus"=>preparedCharges<=0,
        "full-magic-and-no-overflow"=>magic==maximum&&preparedCharges<=0,
        _=>true
    };

    internal static int Urgency(int leastRecoveryTargetPercent)=>
        leastRecoveryTargetPercent<=20?60:leastRecoveryTargetPercent<=35?30:0;

    internal static int Priority(int basis,string type,string bonus,int opponents,int combinedThreat,
        bool actorWounded,int targetLife,int targetPercent,int targetBlock,long output,bool alreadyApplied)
    {
        int pressure=5*opponents,missing=Math.Max(0,12-targetBlock);
        int threat=(int)Math.Round(Math.Min(160,combinedThreat)*100d/160,MidpointRounding.AwayFromZero);
        int priority=basis+(type switch
        {
            "Attack"=>16+pressure-(actorWounded?threat/5:0),
            "Defense"=>8+missing+threat/4,
            "Support"=>6+missing/2,
            "Recovery"=>12+Math.Max(0,60-targetPercent)+threat/5,
            "Interference"=>9+pressure/2,
            _=>5
        });
        if(bonus=="execute_low_hp")
        {
            if(targetLife<=output)priority+=40;
            else if(targetPercent<=30)priority+=15;
        }
        if(bonus=="low_hp_or_no_block")
        {
            if(targetPercent<=35)priority+=35;
            if(targetBlock<=0)priority+=10;
        }
        if(alreadyApplied)priority-=25;
        return Math.Max(1,priority);
    }
}
