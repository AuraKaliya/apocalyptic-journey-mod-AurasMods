using Aura.Core.Api.Content;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;

namespace Terrias.Roles;

internal static partial class ColumbinaMoon
{
    private static int Product(int a,int n)=>(int)Math.Min(int.MaxValue,(long)Math.Max(a,0)*Math.Max(n,0));
    private static void World(ICareerAuthorityTurn t,PublishedResourceRef program)
    {
        if(t.Moment==CareerAuthorityMoment.AfterAction){GravityStep(t,program);return;}
        if(t.Definition==Tide){t.AddBuff(t.Actor.Unit,Ripple,20);return;}
        if(t.Definition==Row+"kuutar_morning_mist"){t.AddBuff(t.Actor.Unit,Ripple,3);return;}
        if(t.Definition==Row+"moon_homecoming_night"){if(t.OriginalHandCondition)t.AddBuff(t.Actor.Unit,Ripple,5);return;}
        if(t.Definition==Row+"frostmoon_new_god"){if(t.OwnerStatus(Marrow)==0)t.AddBuff(t.Actor.Unit,Marrow,1);return;}
        bool home=t.Definition==Home;if(!home&&t.Definition!=Row+"flower_sea_moon_night")return;
        var actor=t.Actor;
        foreach(var target in t.Enemies())Element(t,program,target.Unit,home?"hydro":"dendro",home?Math.Max(1,Percent(actor.MaxHp,30)):0,true,"Field."+target.Unit.Generation);
        if(!home)
        {
            int shield=Percent(((ICareerElementTurn)t).ProjectedMaximumHealth,20);
            if(shield>0)t.GiveOwner(CareerOwnerBenefit.Shield,shield,"FlowerShield");
        }
    }
    private static void GravityStep(ICareerAuthorityTurn t,PublishedResourceRef program)
    {
        var actor=t.Actor;if(t.OwnerStatus(Ripple)<=0)return;
        var foes=t.Enemies();
        if(foes.Count>0)
        {
            var selected=RollUnit(t,foes,"Gravity.Ripple");
            int damage=Element(t,program,selected,"hydro",Math.Max(1,Percent(actor.MaxHp,3)),false,"Ripple");
            int old=t.OwnerStatus(Gravity),next=(int)Math.Min(100L,(long)old+damage%10);
            if(next>old)t.AddBuff(actor.Unit,Gravity,next-old);
            if(old<50&&next>=50)
            {
                t.GiveOwner(CareerOwnerBenefit.Power,1,"Gravity50");
                if(MoonConstellations.CanInterfereAtFifty(t))Interference(t,program,"Gravity50");
            }
            if(old<75&&next>=75)t.GiveOwner(CareerOwnerBenefit.Draw,1,"Gravity75");
            if(next>=100){Interference(t,program,"Gravity100");t.RemoveBuff(actor.Unit,Gravity,100,true);}
        }
        t.RemoveBuff(actor.Unit,Ripple,1);
    }
    private static CombatUnitRef RollUnit(ICareerAuthorityTurn t,IReadOnlyList<CombatUnitSnapshot> candidates,string channel)
    {
        string id=t.Pick(channel,candidates.Select(u=>u.InstanceId).ToArray());return candidates.Single(u=>u.InstanceId==id).Unit;
    }
    private static void Interference(ICareerAuthorityTurn t,PublishedResourceRef program,string origin)
    {
        if(t.Enemies().Count==0)return;
        string element=t.Pick("Gravity.Interference",new[]{"electro","dendro","geo"});int hp=t.Actor.MaxHp;
        if(element=="electro")
        {
            foreach(var u in t.Enemies())Element(t,program,u.Unit,"electro",Math.Max(1,Percent(hp,6)),true,origin+".Electro."+u.Unit.Generation);
        }
        else if(element=="geo")Element(t,program,RollUnit(t,t.Enemies(),"Gravity.Geo"),"geo",Math.Max(1,Percent(hp,10)),false,origin+".Geo");
        else for(int i=0;i<5;i++)
        {var foes=t.Enemies();if(foes.Count==0)break;Element(t,program,RollUnit(t,foes,"Gravity.Dendro"),"dendro",Math.Max(1,Percent(hp,2)),false,origin+".Dendro."+i);}
        MoonConstellations.Signal(t,MoonConstellations.Gravity,origin);
    }
    private static int Element(ICareerAuthorityTurn t,PublishedResourceRef program,CombatUnitRef target,string element,int baseDamage,bool wholeSide,string step)
    {
        return ((ICareerElementTurn)t).Element(program,target,element,baseDamage,wholeSide,step,(victim,effect,moon,origin)=>
        {
            if(effect is not ("charged" or "bloom" or "crystal"))return;
            if(moon)
            {
                if(effect=="charged")
                {
                    int n=Math.Min(int.MaxValue-1,t.State("LunarCharged"))+1;
                    t.SetState("LunarCharged",n);
                    for(int hit=0;hit<(t.HasCareer?2:1);hit++)
                        foreach(var u in t.Enemies())t.Damage(u.Unit,Product(n,2),"True");
                }
                else if(effect=="bloom")
                {
                    if(t.Read(victim) is { Dead:false,CurHp:>0 })t.AddBuff(victim,Row+"dendro_core",1);
                    if(t.HasCareer)t.GiveOwner(CareerOwnerBenefit.Power,2,origin+".LunarBloom");
                }
                else
                {
                    int sum=t.State("LunarCrystal")+(t.HasCareer?2:1);
                    t.SetState("LunarCrystal",sum%3);
                    if(sum>=3){int shield=t.Actor.Defend;foreach(var u in t.Enemies())t.Damage(u.Unit,shield);}
                }
                MoonConstellations.Signal(t,MoonConstellations.Lunar,origin+".RankReaction");
            }
            if(t.OwnerStatus(Marrow)>0)t.GiveOwner(CareerOwnerBenefit.AdventureHealth,1+Percent(((ICareerElementTurn)t).ProjectedMaximumHealth,1),origin+".Marrow");
        });
    }
}
