using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;

namespace Terrias.Roles;

internal static partial class ColumbinaMoon
{
    private enum ElementId { Hydro,Electro,Dendro,Geo }
    private enum Reaction { None,Vaporize,Overload,Superconduct,Charged,Freeze,Bloom,Burning,Quicken,Hyperbloom,Crystallize }
    private const string Fire=Row+"element_pyro",Electric=Row+"element_electro",Ice=Row+"element_cryo",Water=Row+"element_hydro",Grass=Row+"element_dendro",Core=Row+"dendro_core",Frozen=Row+"frozen";
    private static readonly string[] Attachments={Fire,Electric,Ice,Water,Grass,Core,Frozen};
    private static readonly Dictionary<(string,ElementId),Reaction> Pairs=new Dictionary<(string,ElementId),Reaction>{
        [(Fire,ElementId.Hydro)]=Reaction.Vaporize,[(Fire,ElementId.Electro)]=Reaction.Overload,[(Fire,ElementId.Dendro)]=Reaction.Burning,
        [(Electric,ElementId.Hydro)]=Reaction.Charged,[(Water,ElementId.Electro)]=Reaction.Charged,
        [(Electric,ElementId.Dendro)]=Reaction.Quicken,[(Grass,ElementId.Electro)]=Reaction.Quicken,[(Ice,ElementId.Hydro)]=Reaction.Freeze,
        [(Ice,ElementId.Electro)]=Reaction.Superconduct,[(Frozen,ElementId.Electro)]=Reaction.Superconduct,
        [(Water,ElementId.Dendro)]=Reaction.Bloom,[(Grass,ElementId.Hydro)]=Reaction.Bloom,[(Core,ElementId.Electro)]=Reaction.Hyperbloom,
        [(Fire,ElementId.Geo)]=Reaction.Crystallize,[(Electric,ElementId.Geo)]=Reaction.Crystallize,[(Ice,ElementId.Geo)]=Reaction.Crystallize,[(Water,ElementId.Geo)]=Reaction.Crystallize};
    private static int Stacks(CombatUnitSnapshot? u,string id)=>u?.Buffs.FirstOrDefault(b=>b.Id==id)?.Level??0;
    private static int Product(int a,int n)=>(int)Math.Min(int.MaxValue,(long)Math.Max(a,0)*Math.Max(n,0));
    private static void World(ICareerAuthorityTurn t)
    {
        if(t.Moment==CareerAuthorityMoment.AfterAction){GravityStep(t);return;}
        if(t.Definition==Tide){t.AddBuff(t.Actor.Unit,Ripple,20);return;}
        if(t.Definition==Row+"kuutar_morning_mist"){t.AddBuff(t.Actor.Unit,Ripple,3);return;}
        if(t.Definition==Row+"moon_homecoming_night"){if(t.OriginalHandCondition)t.AddBuff(t.Actor.Unit,Ripple,5);return;}
        if(t.Definition==Row+"frostmoon_new_god"){if(t.OwnerStatus(Marrow)==0)t.AddBuff(t.Actor.Unit,Marrow,1);return;}
        bool home=t.Definition==Home;if(!home&&t.Definition!=Row+"flower_sea_moon_night")return;
        var actor=t.Actor;
        foreach(var target in t.Enemies())Element(t,target.Unit,home?ElementId.Hydro:ElementId.Dendro,home?Math.Max(1,Percent(actor.MaxHp,30)):0,true,"Field."+target.Unit.Generation);
        if(!home)MoonConstellations.Signal(t,MoonConstellations.FlowerWard,"FlowerShield");
    }
    private static void GravityStep(ICareerAuthorityTurn t)
    {
        var actor=t.Actor;if(t.OwnerStatus(Ripple)<=0)return;
        var foes=t.Enemies();
        if(foes.Count>0)
        {
            var selected=RollUnit(t,foes,"Gravity.Ripple");
            int damage=Element(t,selected,ElementId.Hydro,Math.Max(1,Percent(actor.MaxHp,3)),false,"Ripple");
            int old=t.OwnerStatus(Gravity),next=(int)Math.Min(100L,(long)old+damage%10);
            if(next>old)t.AddBuff(actor.Unit,Gravity,next-old);
            if(old<50&&next>=50)
            {
                t.GiveOwner(CareerOwnerBenefit.Power,1,"Gravity50");
                if(MoonConstellations.CanInterfereAtFifty(t))Interference(t,"Gravity50");
            }
            if(old<75&&next>=75)t.GiveOwner(CareerOwnerBenefit.Draw,1,"Gravity75");
            if(next>=100){Interference(t,"Gravity100");t.RemoveBuff(actor.Unit,Gravity,100,true);}
        }
        t.RemoveBuff(actor.Unit,Ripple,1);
    }
    private static CombatUnitRef RollUnit(ICareerAuthorityTurn t,IReadOnlyList<CombatUnitSnapshot> candidates,string channel)
    {
        string id=t.Pick(channel,candidates.Select(u=>u.InstanceId).ToArray());return candidates.Single(u=>u.InstanceId==id).Unit;
    }
    private static void Interference(ICareerAuthorityTurn t,string origin)
    {
        if(t.Enemies().Count==0)return;
        string element=t.Pick("Gravity.Interference",new[]{"electro","dendro","geo"});int hp=t.Actor.MaxHp;
        if(element=="electro")
        {
            foreach(var u in t.Enemies())Element(t,u.Unit,ElementId.Electro,Math.Max(1,Percent(hp,6)),true,origin+".Electro."+u.Unit.Generation);
        }
        else if(element=="geo")Element(t,RollUnit(t,t.Enemies(),"Gravity.Geo"),ElementId.Geo,Math.Max(1,Percent(hp,10)),false,origin+".Geo");
        else for(int i=0;i<5;i++)
        {var foes=t.Enemies();if(foes.Count==0)break;Element(t,RollUnit(t,foes,"Gravity.Dendro"),ElementId.Dendro,Math.Max(1,Percent(hp,2)),false,origin+".Dendro."+i);}
        MoonConstellations.Signal(t,MoonConstellations.Gravity,origin);
    }
    private static int Element(ICareerAuthorityTurn t,CombatUnitRef target,ElementId element,int baseDamage,bool wholeSide,string step)
    {
        var initial=t.Read(target);if(initial==null||initial.CurHp<=0||initial.Dead)return 0;
        string? matched=Attachments.FirstOrDefault(id=>Stacks(initial,id)>0&&Pairs.ContainsKey((id,element)));
        var reaction=matched==null?Reaction.None:Pairs[(matched,element)];
        int consumed=0;
        if(matched!=null){consumed=matched==Core?Stacks(initial,matched):1;t.RemoveBuff(target,matched,consumed,true);}
        var side=t.Enemies();int damage=Product(baseDamage,reaction==Reaction.Vaporize||reaction==Reaction.Overload||reaction==Reaction.Quicken?2:1);
        if(damage>0)
        {
            if(!wholeSide&&(reaction==Reaction.Charged||reaction==Reaction.Superconduct))
                foreach(var u in side)t.Damage(u.Unit,damage);
            else t.Damage(target,damage);
        }
        var now=t.Read(target);bool alive=now!=null&&!now.Dead&&now.CurHp>0;
        if(reaction==Reaction.None)
        {
            string? attach=element switch{ElementId.Hydro=>Water,ElementId.Dendro=>Grass,ElementId.Electro=>Electric,_=>null};
            if(now!=null&&attach!=null&&Stacks(now,attach)==0)t.AddBuff(target,attach,1);
            return damage;
        }
        switch(reaction)
        {
            case Reaction.Charged:foreach(var u in t.Enemies())t.AddBuff(u.Unit,"buff_vulnerability",1);break;
            case Reaction.Freeze:if(alive)t.AddBuff(target,Frozen,1);break;
            case Reaction.Bloom:if(alive)t.AddBuff(target,Core,1);break;
            case Reaction.Burning:if(alive)t.AddBuff(target,"buff_burn",4);break;
            case Reaction.Quicken:if(alive)t.AddBuff(target,"buff_vulnerability",1);break;
            case Reaction.Hyperbloom:if(alive)t.Damage(target,Product(t.Magic,consumed));break;
            case Reaction.Crystallize:if(alive)((IBoundedShieldClaimTurn)t).OpenShieldClaim(target,20,4,step+".Crystal",8);break;
        }
        if(reaction!=Reaction.Charged&&reaction!=Reaction.Bloom&&reaction!=Reaction.Crystallize)return damage;
        if(t.Field.Field==Domain)
        {
            if(reaction==Reaction.Charged)
            {
                int n=Math.Min(int.MaxValue-1,t.State("LunarCharged"))+1;t.SetState("LunarCharged",n);
                for(int hit=0;hit<(t.HasCareer?2:1);hit++)foreach(var u in t.Enemies())t.Damage(u.Unit,Product(n,2),"True");
            }
            else if(reaction==Reaction.Bloom)
            {if(alive)t.AddBuff(target,Core,1);if(t.HasCareer)t.GiveOwner(CareerOwnerBenefit.Power,2,step+".LunarBloom");}
            else
            {
                int prior=t.State("LunarCrystal"),sum=prior+(t.HasCareer?2:1);t.SetState("LunarCrystal",sum%3);
                for(int i=0;i<sum/3;i++){int shield=t.Actor.Defend;foreach(var u in t.Enemies())t.Damage(u.Unit,shield);}
            }
            MoonConstellations.Signal(t,MoonConstellations.Lunar,step+".RankReaction");
        }
        if(t.OwnerStatus(Marrow)>0)MoonConstellations.Signal(t,MoonConstellations.MarrowGrowth,step+".Marrow");
        return damage;
    }
}
