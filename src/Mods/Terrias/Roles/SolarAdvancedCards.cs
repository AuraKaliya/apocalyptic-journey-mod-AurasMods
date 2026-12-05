using System;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal static partial class WunaSolar
{
    private const string Cycle=Solar+"cycle_gathered_flame";
    private const string Wheel="flamewheel_recurrence";
    private static readonly string[] AdvancedCards={
        "radiant_flame_slash","solar_prayer","burning_star_hex","solar_phase_tuning","scorching_flow_reclaim",
        "impurity_purge",Wheel,"eclipse_hex","solar_scorching_light","burning_calamity","burning_crown_oath",
        "morning_light_bulwark","solar_origin_core","ember_tower","gathered_flame_cycle","smoke_erosion","afterglow_omen_card"};
    private static int Capped(long value)=>(int)Math.Clamp(value,0L,int.MaxValue);
    private static int SunValue(ICareerTurn turn,int basis,int targetBurn=0,int extraFlame=0)
    {
        long flame=(long)turn.Buff(Flame)+extraFlame;
        long coefficient=2L*turn.Buff(Radiance)+flame/3+targetBurn/2;
        return Capped(basis+coefficient*(turn.Buff(Crown)>0?2:1));
    }
    private static void DescribeSun(ICareerCardOperations turn)
    {
        switch(turn.Definition)
        {
            case Solar+"radiant_flame_slash":turn.SetDamageDisplay(SunValue(turn,10,turn.Buff(Burn,CareerTargets.Selected)));break;
            case Solar+"burning_star_hex":turn.SetDamageDisplay(SunValue(turn,8,turn.Buff(Burn,CareerTargets.Selected),5));break;
            case Solar+"smoke_erosion":turn.SetDamageDisplay(Capped(7L+turn.Buff(Burn,CareerTargets.Selected)));break;
            case Solar+"morning_light_bulwark":turn.SetShieldDisplay(SunValue(turn,6));break;
        }
    }
    private static void ConvertStatuses(ICareerCardOperations turn,string? unit,bool negativeOnly)
    {
        if(unit==null)return;
        var original=turn.GetUnitBuffs(unit,negativeOnly?CareerBuffPolarity.Negative:CareerBuffPolarity.Any);
        long total=0;
        foreach(var source in original)
        {
            if(!negativeOnly&&(source.Key==Burn||source.Key==BodyBurn))continue;
            if(negativeOnly)total+=turn.RemoveUnitBuffStacks(unit,source.Key);
            else if(turn.RemoveUnitBuff(unit,source.Key))total++;
        }
        if(total>0)turn.ChangeUnitBuff(unit,Burn,Capped(total));
    }
    private static void TransferBurn(ICareerCardOperations turn)
    {
        turn.AddBuff(Radiance,2);
        int burn=turn.Buff(Burn);if(burn==0)return;
        var allies=turn.GetUnits(CareerTargets.Allies).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal)
            .Select(id=>new RandomCandidate(id)).ToArray();
        if(allies.Length==0)return;
        string target=turn.DrawRandom("SolarPrayer",allies);
        var self=turn.GetUnits(CareerTargets.Self).SingleOrDefault();
        if(self!=null){int moved=turn.RemoveUnitBuffStacks(self,Burn);if(moved>0)turn.ChangeUnitBuff(target,Burn,moved);}
    }
    private static void SpreadBurn(ICareerCardOperations turn)
    {
        var selected=turn.GetUnits(CareerTargets.Selected).FirstOrDefault();if(selected==null)return;
        int level=turn.GetStacks(selected,Burn);if(level==0)return;
        int share=level/2;
        if(share>0)foreach(var other in turn.GetUnits(CareerTargets.Enemies).Where(id=>id!=selected))
            turn.ChangeUnitBuff(other,Burn,share);
        turn.TriggerBuff(Burn,"StartRound",CareerTargets.Selected);
    }
    private static void PlayAdvanced(ICareerCardOperations turn)
    {
        switch(turn.Definition)
        {
            case Solar+"radiant_flame_slash":
                turn.Damage(SunValue(turn,10,turn.Buff(Burn,CareerTargets.Selected)));break;
            case Solar+"solar_prayer":TransferBurn(turn);break;
            case Solar+"burning_star_hex":
                turn.AddBuff(Flame,5);turn.Damage(SunValue(turn,8,turn.Buff(Burn,CareerTargets.Selected)));
                turn.AddBuff(Burn,2,CareerTargets.Selected);break;
            case Solar+"solar_phase_tuning":
                int discarded=turn.Cards().Where(c=>c.Zone==CardZone.Hand).ToArray().Count(c=>turn.DiscardHandCard(c.InstanceId));
                if(discarded>0)turn.AddBuff(Radiance,discarded);turn.Draw(3);break;
            case Solar+"scorching_flow_reclaim":
                var target=turn.GetUnits(CareerTargets.Selected).FirstOrDefault();
                if(target!=null&&turn.GetStacks(target,Burn)>0)
                {
                    turn.TriggerBuff(Burn,"StartRound",CareerTargets.Selected);
                    int left=turn.RemoveUnitBuffStacks(target,Burn);
                    if(left>0)turn.AddBuff(Flame,left);
                }
                break;
            case Solar+"impurity_purge":ConvertStatuses(turn,turn.GetUnits(CareerTargets.Self).FirstOrDefault(),true);break;
            case Solar+Wheel:
                int use=Capped((long)turn.ReadBattleValue("FlamewheelUses")+1);
                turn.SetBattleValue("FlamewheelUses",use);
                if(turn.PlayId!=null)turn.WriteText("Flamewheel/"+turn.PlayId,use.ToString(System.Globalization.CultureInfo.InvariantCulture));
                turn.ModifyCost(new CostModifierSpec("Solar.Flamewheel",CostLifetime.Battle,CostTarget.Both,CostSelector.Definition,Solar+Wheel,add:use));
                for(long i=0;i<2L*use&&turn.Buff(Burn,CareerTargets.Enemies)>0;i++)turn.TriggerBuff(Burn,"StartRound",CareerTargets.Enemies);
                break;
            case Solar+"eclipse_hex":
                turn.AddBuff(Burn,Math.Max(8,turn.Buff(Burn,CareerTargets.Selected)),CareerTargets.Selected);
                turn.TriggerBuff(Burn,"StartRound",CareerTargets.Selected);break;
            case Solar+"solar_scorching_light":
                int selfBurn=turn.Buff(Burn);turn.TriggerBuff(Burn,"StartRound",CareerTargets.Self);
                if(selfBurn>0)turn.AddBuff(Burn,Capped(selfBurn*2L),CareerTargets.Enemies);break;
            case Solar+"burning_calamity":SpreadBurn(turn);break;
            case Solar+"burning_crown_oath":
                var owner=turn.GetUnits(CareerTargets.Self).FirstOrDefault();
                int fuel=owner==null?0:turn.RemoveUnitBuffStacks(owner,Flame);
                if(fuel>=2){turn.AddBuff(Burn,fuel/2,CareerTargets.Enemies);turn.TriggerBuff(Burn,"StartRound",CareerTargets.Enemies);}break;
            case Solar+"morning_light_bulwark":turn.GainShield(SunValue(turn,6));break;
            case Solar+"solar_origin_core":
                int burned=turn.Cards().Where(c=>c.Zone==CardZone.Hand).ToArray().Count(c=>turn.Burn(c.InstanceId));
                if(burned>0)turn.ChangeEnergy(burned);break;
            case Solar+"ember_tower":
                var subject=turn.GetUnits(CareerTargets.Self).FirstOrDefault();
                if(subject==null)break;
                int embers=turn.RemoveUnitBuffStacks(subject,Ember),burn=turn.RemoveUnitBuffStacks(subject,Burn);
                int converted=Capped((long)embers+burn);
                if(converted>0)turn.AddBuff(Flame,converted);if(converted>=5)turn.Draw(converted/5);break;
            case Solar+"gathered_flame_cycle":turn.AddBuff(Cycle,1);break;
            case Solar+"smoke_erosion":
                bool negative=turn.BuffKinds(CareerTargets.Selected,CareerBuffPolarity.Negative)>0;
                turn.Damage(Capped(7L+turn.Buff(Burn,CareerTargets.Selected)));if(negative)turn.AddBuff(Burn,2,CareerTargets.Selected);break;
            case Solar+"afterglow_omen_card":
                ConvertStatuses(turn,turn.GetUnits(CareerTargets.Selected).FirstOrDefault(),false);
                if(turn.Buff(Crown)==0)ConvertStatuses(turn,turn.GetUnits(CareerTargets.Self).FirstOrDefault(),false);break;
        }
    }
    private static void ObserveFlameCycle(ICareerTurn turn)
    {
        if(turn.Buff(Cycle)==0)return;
        int now=turn.Buff(Burn),previous=turn.ReadBattleValue("CyclePreviousBurn");
        turn.SetBattleValue("CyclePreviousBurn",now);
        if(now>previous)turn.AddBuff(Flame,now-previous);
    }
    private static int PaidRadiance(ICareerTurn turn)
    {
        if(turn.Definition!=Solar+Wheel||turn is not ICareerBoardTurn board||board.PlayId==null)return turn.Debit;
        string key="Flamewheel/"+board.PlayId;
        if(!int.TryParse(board.ReadText(key),out int used))return turn.Debit;
        board.WriteText(key,"");return used;
    }
}
