using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal static partial class WunaSolar
{
    private static readonly string[] SolarRelics={"morning_shard","ember_cloak_lining","sun_orbit_mirror","sun_bottle","solar_phase_dial","miniature_sunwheel",
        "blazing_crown_heart","solar_prism","coronation_throne","gathered_flame_charm","ash_charm","blazing_sundial","burning_calamity_wind_belt"};
    private static readonly string[] SolarBlessings={"solar_witch","white_radiance_saint","sun_priest"};

    private static string? DrawEquipmentTarget(ICareerBoardTurn turn,string pool,IEnumerable<string> candidates)
    {
        var entries=candidates.Distinct(StringComparer.Ordinal).OrderBy(s=>s,StringComparer.Ordinal).Select(s=>new RandomCandidate(s)).ToArray();
        return entries.Length==0?null:turn.DrawRandom(pool,entries);
    }

    private static void HandleSolarEquipment(ICareerCardOperations turn)
    {
        if(turn is not ICareerWorldTurn world)return;
        bool Has(string relic)=>turn.OwnsRelic(Solar+relic);
        switch(turn.Moment)
        {
            case CareerMoment.BattleOpened:
                if(turn.OwnsBlessing(Solar+"sun_priest"))turn.AddBuff(Radiance,3);
                if(Has("morning_shard"))turn.AddBuff(Radiance,2);
                if(Has("blazing_crown_heart")){turn.AddBuff(Radiance,8);turn.AddBuff(Crown,1);}
                if(Has("solar_prism")){turn.AddBuff(Radiance,1);turn.SetBattleValue("PrismPrevious",turn.Buff(Radiance));}
                turn.SetBattleValue("CharmBurn",turn.Buff(Burn));
                if(Has("coronation_throne"))ObserveThrone(turn);
                break;
            case CareerMoment.RoundStarted:
                if(Has("solar_prism")){turn.SetBattleValue("PrismThisRound",0);turn.SetBattleValue("PrismPrevious",turn.Buff(Radiance));}
                if(Has("ember_cloak_lining")&&turn.Buff(Burn)>0){int before=turn.Buff(Burn);Reduce(turn,Burn,1);if(turn.Buff(Burn)<before)turn.AddBuff(Flame,2);}
                if(Has("miniature_sunwheel"))
                {
                    int levels=Capped(turn.NegativeBuffs().Sum(id=>(long)turn.Buff(id)));
                    if(levels>0)turn.AddBuff(Flame,levels);
                }
                if(Has("coronation_throne"))ObserveThrone(turn);
                if(Has("gathered_flame_charm"))ObserveCharm(turn);
                break;
            case CareerMoment.EquipmentOffsetConsumed:
                if(turn.Definition==Ember&&turn.Debit>0)
                {
                    SyncEmber(turn);
                    if(turn.HasCareer){turn.Heal((int)Math.Max(1L,(long)turn.MaxHealth*turn.Debit/100));turn.ChangeMaxHealth(turn.Debit);}
                }
                break;
            case CareerMoment.ActionStarted:
                if(Has("solar_prism"))
                {
                    int actual=turn.Buff(Radiance);
                    if(turn.ReadBattleValue("PrismThisRound")==0&&actual>turn.ReadBattleValue("PrismPrevious"))
                    {turn.SetBattleValue("PrismThisRound",1);turn.AddBuff("buff_elements",1);}
                    turn.SetBattleValue("PrismPrevious",turn.Buff(Radiance));
                }
                if(Has("coronation_throne"))ObserveThrone(turn);
                if(Has("gathered_flame_charm"))ObserveCharm(turn);
                break;
            case CareerMoment.BuffApplied:
            case CareerMoment.BuffChanged:
            case CareerMoment.BuffCleared:
                if(turn.Definition==Crown&&Has("coronation_throne"))ObserveThrone(turn);
                if(turn.Definition==Burn&&Has("gathered_flame_charm"))ObserveCharm(turn);
                break;
            case CareerMoment.RoundEnded:
                if(Has("ash_charm")){int burn=turn.Buff(Burn);if(burn>0){turn.AddBuff(Ember,burn);turn.GainShield(burn);}}
                break;
        }
    }
    private static void ObserveCharm(ICareerTurn turn)
    {
        int before=turn.ReadBattleValue("CharmBurn"),now=turn.Buff(Burn);
        turn.SetBattleValue("CharmBurn",now);
        if(now>before)turn.AddBuff(Flame,now-before);
    }
    private static void ObserveThrone(ICareerTurn turn)
    {
        int now=turn.Buff(Crown),prior=turn.ReadBattleValue("ThroneCrown");
        turn.SetBattleValue("ThroneCrown",now);
        if(now<=prior||turn.ReadBattleValue("ThroneUsed")!=0)return;
        turn.SetBattleValue("ThroneUsed",1);turn.Draw(2);turn.ChangeEnergy(2);
    }
    private static readonly HashSet<string> ProtectedSolarStates=new(StringComparer.Ordinal)
    {
        Solar+"scorching_canopy",Solar+"ember_cloak",Solar+"solar_crown",Solar+"solar_crown_tier",Solar+"origin_core_radiance",
        Solar+"cycle_gathered_flame",Solar+"afterglow_omen",Solar+"star_stone_pouch",Solar+"miracle_clock",Solar+"starlight",
        Solar+"star_blessing",Solar+"star_score",Solar+"resonance",Solar+"star_clay_body",Solar+"star_clay_doll_trait",
        Solar+"sandrone_cat_trait",Solar+"polymorph_trait","Terrias_thousand_selves_record"
    };
    internal static IEnumerable<string> ProtectedStatusIds=>ProtectedSolarStates;
    private static void HostEquipment(ICareerEquipmentTurn t)
    {
        bool Has(string id)=>t.Holds(Solar+id);
        var enemies=t.Enemies().ToArray();
        var burning=enemies.Where(u=>u.Buffs.Any(b=>b.Id==Burn&&b.Level>0)).ToArray();
        if(t.Moment==EquipmentMoment.PaidAction)
        {
            if(!Has("sun_orbit_mirror")||t.Increment("SunOrbit",3)!=0)return;
            t.GiveHolder(Flame,1,"OrbitFlame");if(enemies.Length==0)return;
            string id=t.Pick("OrbitBurn",enemies.Select(e=>e.InstanceId).ToArray());
            t.Add(enemies.First(e=>e.InstanceId==id).Unit,Burn,3);return;
        }
        int radiance=t.ActorStacks(Radiance);
        if(Has("miniature_sunwheel")&&radiance>0)foreach(var foe in enemies)t.Add(foe.Unit,Burn,radiance);
        if(Has("solar_phase_dial"))
        {
            if(radiance>=4)t.GiveHolder(CareerOwnerBenefit.Draw,1,"DialDraw");
            if(radiance>=8)t.GiveHolder(CareerOwnerBenefit.Power,1,"DialPower");
            if(radiance>=12)foreach(var original in t.LivingUnits())t.Trigger(original.Unit,Burn,"StartRound",Ember);
        }
        burning=t.Enemies().Where(u=>u.Buffs.Any(b=>b.Id==Burn&&b.Level>0)).ToArray();
        if(Has("sun_bottle")&&burning.Length>0)
        {var id=t.Pick("SunBottle",burning.Select(e=>e.InstanceId).ToArray());t.Trigger(burning.First(e=>e.InstanceId==id).Unit,Burn,"StartRound",Ember);}
        enemies=t.Enemies().ToArray();
        burning=enemies.Where(u=>u.Buffs.Any(b=>b.Id==Burn&&b.Level>0)).Take(4).ToArray();
        bool dial=Has("blazing_sundial"),belt=Has("burning_calamity_wind_belt");
        foreach(var e in burning)
        {
            if(dial){t.Add(e.Unit,"buff_weak",1);t.Add(e.Unit,"buff_rotten",1);}
            if(!belt)continue;
            var candidates=t.Enemies().Where(u=>u.InstanceId!=e.InstanceId).ToArray();if(candidates.Length==0)continue;
            string target=t.Pick("WindBelt/"+e.InstanceId,candidates.Select(u=>u.InstanceId).ToArray());
            t.Add(candidates.First(u=>u.InstanceId==target).Unit,Burn,3);
        }
        if(!Has("solar_witch"))return;
        var eligible=t.Enemies().Select(e=>new{Unit=e,Buffs=t.PositiveBuffs(e.Unit).Where(id=>!ProtectedSolarStates.Contains(id)).ToArray()}).Where(x=>x.Buffs.Length!=0).ToArray();
        if(eligible.Length==0)return;
        var chosen=t.Pick("SolarWitch/Target",eligible.Select(x=>x.Unit.InstanceId).ToArray());var targetBuffs=eligible.First(x=>x.Unit.InstanceId==chosen);
        string buff=t.Pick("SolarWitch/Buff",targetBuffs.Buffs);int removed=t.Remove(targetBuffs.Unit.Unit,buff);
        if(removed>0)t.IncreaseHolderMaximum(removed,"SolarWitch");
    }
}
