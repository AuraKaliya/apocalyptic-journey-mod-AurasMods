using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    // This state belongs to one deployed individual. A preview uses its own copy; the authoritative copy advances only on an acknowledged slot.
    private sealed class PassiveState
    {
        public string Term="",LastType="";
        public int Progress,Ready,Hits,Stacks;
        public bool Armed,OpeningUsed,DiscountUsed,BarrierUsed;
        internal PassiveState Copy()=>(PassiveState)MemberwiseClone();
        internal bool Valid()=>Term!=null&&(Term.Length==0||Digest(Term))&&LastType is "" or "Attack" or "Defense" or "Recovery" or "Support" or "Interference"&&
            Progress>=0&&Ready>=0&&Hits>=0&&Stacks>=0;
    }
    private PassiveRule? DeployedPassive(Actor actor)
    {
        var s=actor.Data.School;if(s==null)return null;
        try{return OriginalSchoolTable(actor.Data.Collection,s.TrainingSource,s.ElementSource).Passives.TryGetValue(s.Passive,out var rule)?rule:null;}
        catch(Exception e){Diag.For(log, "companion.passive-source-unavailable")?.Write(("original", actor.Data.Token), ("reason", e.GetBaseException()));return null;}
    }
    private static string PassiveTerm(TrainingOffer s)=>Hash(s.Personal,s.Species,s.Profile,s.TrainingSource,s.Passive);
    private static bool SchoolNumeric(string kind)=>DirectIntent(kind)||kind=="magic.recover";
    private static int SchoolPrice(IntentDeck deck,DeclaredIntent intent)=>deck.Passive?.Handler=="efficient-casting"&&intent.Cost>=2&&!deck.School.DiscountUsed?intent.Cost-1:intent.Cost;
    private static double SchoolSpeed(IntentDeck deck,double speed)=>deck.Passive?.Handler=="swift-calculation"&&speed>0?speed*1.5:speed;
    private static int BoundedScale(int n,int percent)=>(int)Math.Max(1,Math.Min(int.MaxValue,Math.Round((long)n*(100L+percent)/100d,MidpointRounding.AwayFromZero)));
    private bool SchoolAfflicted(Actor actor,IEnumerable<StatusManager> targets)=>targets.Any(t=>OriginalSchoolVital(actor,t)?.Afflicted==true);
    private void ApplySchoolModifiers(Actor actor,IntentDeck deck,DeclaredIntent intent,List<IntentPortion> effects,out bool used)
    {
        used=false;var rule=deck.Passive;
        if(!effects.Any(e=>SchoolNumeric(e.Kind)))return;
        int preparation=deck.PreparedCharges>0?deck.PreparedPercent:0,bonus=0;
        if(rule!=null&&actor.Model?.Status is StatusManager self)
        {
            var s=deck.School;
            bool applies=rule.Handler switch
            {
                "opening-calibration"=>!s.OpeningUsed,
                "alternating-tactics"=>s.LastType.Length!=0&&s.LastType!=intent.Type,
                "guardian-contract"=>s.Armed&&intent.Type is "Defense" or "Recovery",
                "mana-tide" or "species.mana-balance"=>deck.Magic>=deck.Maximum,
                "desperate-echo"=>OriginalSchoolVital(actor,self)?.Life<=30,
                "combo-resonance"=>s.Armed&&intent.Type is "Attack" or "Defense",
                "exploit-opening" or "species.debuff-hunter"=>(rule.Handler!="exploit-opening"||intent.Type=="Attack")&&SchoolAfflicted(actor,effects.SelectMany(e=>IntentBodies(actor,e)).Distinct()),
                "species.low-health-drive"=>OriginalSchoolVital(actor,self)?.Life<=Math.Max(10,rule.Threshold),
                "species.shielded-drive"=>OriginalSchoolVital(actor,self)?.Shield>0,
                "species.owner-guard"=>s.Armed&&(rule.Type.Length==0?intent.Type is "Defense" or "Recovery" or "Support":intent.Type==rule.Type),
                "species.rhythm" or "species.interference-feedback" or "species.waiting-drive" or "species.alternating-drive"=>s.Armed,
                "species.momentum"=>s.Stacks>0,
                _=>false
            };
            if(applies)bonus=rule.Handler=="species.momentum"?(int)Math.Min(75L,(long)s.Stacks*Math.Max(1,rule.Value)):rule.Percent;
            used=bonus>0;
        }
        int gain=Math.Min(75,bonus+preparation);if(gain<=0)return;
        foreach(var e in effects.Where(e=>SchoolNumeric(e.Kind)))e.Value=BoundedScale(e.Value,gain);
    }
    private static int AdvanceSchool(IntentDeck deck,FrozenIntent plan)
    {
        if(deck.Passive is not PassiveRule rule||plan.PassiveTerm!=deck.School.Term)return 0;
        var s=deck.School;
        if(plan.Wait)
        {
            if(rule.Handler=="recovery-loop")return 1;
            if(rule.Handler!="species.waiting-drive")return 0;
            if(++s.Progress>=Math.Max(1,rule.Threshold)){s.Progress=0;s.Armed=true;}
            return Math.Max(0,rule.Value);
        }
        if(plan.Discounted)s.DiscountUsed=true;
        if(plan.PassiveBonus)
        {
            if(rule.Handler=="opening-calibration")s.OpeningUsed=true;
            if(rule.Handler is "guardian-contract" or "combo-resonance" or "species.rhythm" or "species.interference-feedback" or
                "species.waiting-drive" or "species.alternating-drive" or "species.owner-guard")s.Armed=false;
        }
        int magic=0;
        switch(rule.Handler)
        {
            case "combo-resonance" when plan.AbilityType is "Support" or "Recovery":s.Armed=true;break;
            case "species.rhythm":
                if(++s.Progress>=Math.Max(2,rule.Threshold)){s.Progress=0;s.Armed=true;}break;
            case "species.interference-feedback" when plan.AbilityType=="Interference":
                if(++s.Progress>=Math.Max(1,rule.Threshold)){s.Progress=0;s.Armed=true;magic=Math.Max(1,rule.Value);}break;
            case "species.alternating-drive":
                s.Progress=s.LastType.Length>0&&s.LastType!=plan.AbilityType?s.Progress+1:1;
                if(s.Progress>=Math.Max(2,rule.Threshold)){s.Progress=0;s.Armed=true;}break;
            case "species.momentum":s.Stacks=Math.Min(Math.Max(1,rule.Max),s.Stacks+1);break;
        }
        s.LastType=plan.AbilityType;return magic;
    }
    private static void StartSchoolTurn(IntentDeck deck)
    {
        if(deck.Passive==null||deck.Magic!=0)return;
        int gain=deck.Passive.Handler switch{"mana-tide"=>1,"species.mana-balance"=>Math.Max(1,deck.Passive.Value),_=>0};
        deck.Magic=Math.Min(deck.Maximum, Math.Max(0,gain));
    }
    private static int SchoolBarrier(IntentDeck deck,int armor,bool before)
    {
        if(deck.Passive==null)return 0;var r=deck.Passive;
        double amount=r.Handler switch
        {
            "stable-structure" when before=>2+armor*.4,
            "emergency-barrier" when !before=>3+armor*.8,
            "species.guard-cycle" when before=>r.Value+(long)armor*r.Secondary/100,
            "species.first-hit-ward" when !before=>r.Value+(long)armor*r.Secondary/100,
            _=>0
        };
        return amount<=0?0:(int)Math.Max(1,Math.Min(int.MaxValue,Math.Round(amount,MidpointRounding.AwayFromZero)));
    }
}
