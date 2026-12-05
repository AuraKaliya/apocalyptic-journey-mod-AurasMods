using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Terrias.Adventure;

public sealed partial class SolarMemoryModule
{
    private const string SunId="boss_second_sun_last_day",SaintId="boss_saint_wuna",SunTrait="boss_trait_merciless_daylight",
        SaintTrait="boss_trait_white_radiance_saint",CrownId="boss_white_radiance_crown",Prayer="enemycard_last_day_morning_prayer",
        Noon="enemycard_last_day_noon_burn",Purify="enemycard_saint_purification",Return="enemycard_saint_return_to_court",Edict="enemycard_saint_white_edict";
    private const string Saved="SavedNames",Burned="BurnedNames",Unnamed="NamelessNames";
    private const string Radiance=Prefix+"solar_radiance",Burn="buff_burn",Body=Prefix+"body_burn",Crown=Prefix+CrownId;
    private static ModeFinale Ending()=>new ModeFinale(Prefix+"level_second_sun_last_day",Prefix+"level_saint_wuna",
        Prefix+"blazing_crown_collapse","blazing_crown_collapse",Dialogue("solar_memory_second_sun_end",2),
        Dialogue("solar_memory_saint_wuna_prelude",6),Dialogue("solar_memory_saint_wuna_end",3),
        new Dictionary<string,int>{{Saved,8},{Burned,0},{Unnamed,0}},
        new Dictionary<string,string>{{Saved,"Terrias_SolarFinaleSavedNames"},{Burned,"Terrias_SolarFinaleBurnedNames"},{Unnamed,"Terrias_SolarFinaleNamelessNames"}});
    private static RouteDialogue Dialogue(string id,int pages)=>new RouteDialogue(Prefix+id+"_1",Prefix+id+"_"+pages);
    private static Result<Unit> RegisterFinale(ICoreSession session,ScopeRef scope,List<(ContentKind,string)> rows,List<FixedRouteNode> nodes)
    {
        foreach(var id in new[]{SunId,SaintId})rows.Add((ContentKind.Enemy,id));
        foreach(var id in new[]{SunTrait,SaintTrait,CrownId})rows.Add((ContentKind.Buff,id));
        foreach(var id in new[]{Prayer,Noon,Purify,Return,Edict})rows.Add((ContentKind.EnemyIntent,id));
        foreach(var row in new[]{(4,"second_sun_last_day"),(5,"saint_wuna")})
        {
            string map="solar_memory_boss_"+row.Item2;rows.Add((ContentKind.Map,map));
            nodes.Add(new FixedRouteNode(2,row.Item1,RouteNodeKind.Encounter,Prefix+map,Prefix+"level_"+row.Item2));
        }
        var registry=session.GetService<IRegistrationApi>();if(!registry.IsSuccess)return Result<Unit>.Failure(registry.Error);
        var item=registry.Value.RegisterHook(new HookDeclaration("SolarEndingRules",scope,"SolarEndingRules","1",new[]{"ModeEncounter.Terrias.SolarMemory"}),
            ModeEncounterPoints.Act,c=>Result<EncounterChanges>.Success(new EncounterChanges(Rules(c.Snapshot))));
        return item.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(item.Error);
    }
    private static EncounterAction Action(string id,int cd,int priority,int damage)=>new EncounterAction(Prefix+id,EncounterTarget.Selected,cd,priority,"Damage",damage,
        new[]{new EncounterEffect(EncounterEffectKind.Damage,EncounterTarget.Selected,damage)});
    private static ModeEncounter SecondSun()=>new ModeEncounter(Prefix+SunId,Prefix+SunTrait,Array.Empty<EncounterEffect>(),new[]{
        new EncounterAction(Prefix+Prayer,EncounterTarget.Everyone,0,1,"Buff",5,new[]{new EncounterEffect(EncounterEffectKind.AddBuff,EncounterTarget.Everyone,5,Burn),
            new EncounterEffect(EncounterEffectKind.AddBuff,EncounterTarget.Actor,10,Prefix+"gathered_flame")}), Action(Noon,1,2,28)});
    private static ModeEncounter Saint()=>new ModeEncounter(Prefix+SaintId,Prefix+SaintTrait,Array.Empty<EncounterEffect>(),
        new[]{Action(Purify,0,1,20),Action(Return,2,2,18),Action(Edict,0,3,20)});
    private static IEnumerable<EncounterInstruction> Rules(EncounterObservation fact)
    {
        var result=new List<EncounterInstruction>();
        void Add(EncounterWrite kind,EncounterUnit target,string key="",int count=0)=>result.Add(new EncounterInstruction(kind,target.Id,key,count));
        void Move(string to)=>result.Add(new EncounterInstruction(EncounterWrite.MoveCounter,Saved,to,1));
        void Burning(EncounterUnit target,int amount)=>Add(EncounterWrite.AddBuff,target,Burn,amount);
        var self=fact.Actor;var target=fact.Selected;
        if(fact.Enemy==Prefix+SunId)
        {
            if(fact.Moment==EncounterMoment.RoundStart&&fact.Opponents.Sum(u=>(long)u.Stacks(Burn))>=8)
            {
                if(fact.Counters[Saved]>0)Move(Burned);
                else foreach(var u in fact.Opponents)Add(EncounterWrite.AddBuff,u,Body,10);
            }
            if(fact.Moment==EncounterMoment.AfterAction&&fact.Action==Prefix+Noon&&target!=null&&target.Stacks(Burn)>=8)
            {Add(EncounterWrite.TriggerBuff,target,Burn);Add(EncounterWrite.AddBuff,target,"buff_weak",2);Add(EncounterWrite.AddBuff,target,"buff_cripple",2);}
            return result;
        }
        if(fact.Enemy!=Prefix+SaintId||fact.Moment==EncounterMoment.BeforeAction)return result;
        int tier=self.Stacks(Crown),saved=fact.Counters[Saved];long light=self.Stacks(Radiance);
        void RaiseLight(int amount){Add(EncounterWrite.AddBuff,self,Radiance,amount);light+=amount;}
        void Coronate(int value)
        {
            if(tier==value)return;
            if(tier>0)Add(EncounterWrite.RemoveBuff,self,Crown);
            Add(EncounterWrite.AddBuff,self,Crown,value);tier=value;
        }
        if(fact.Moment==EncounterMoment.RoundStart)
        {
            if(self.Stacks(Body)<=0&&saved>0){Move(Burned);RaiseLight(6);Add(EncounterWrite.Shield,self,count:Math.Max(1,self.MaximumHealth/10));}
            if(tier>0)Coronate(Math.Min(5,tier+1));else if(light>=12)Coronate(1);
            if(tier==0)return result;
            Add(EncounterWrite.AddBuff,self,"buff_extraordinary",8*tier);
            foreach(var u in fact.Opponents)Burning(u,tier);
            long removed=0;foreach(var id in self.Negative){removed+=Math.Max(0,self.Stacks(id));Add(EncounterWrite.RemoveBuff,self,id);}
            if(removed>0)Add(EncounterWrite.AddBuff,self,Prefix+"ember",(int)Math.Min(int.MaxValue,removed));
            if(tier>=2)Add(EncounterWrite.QueueAction,self,Prefix+Edict);
            if(tier>=3)foreach(var u in fact.Opponents)Add(EncounterWrite.TriggerBuff,u,Burn);
            if(tier>=4)Add(EncounterWrite.BurnOwnerCards,self,count:3);
            return result;
        }
        if(fact.Action==Prefix+Return){if(saved>0)Move(Unnamed);else RaiseLight(6);}
        else if(fact.Action==Prefix+Purify||fact.Action==Prefix+Edict)
        {if(target!=null){Add(EncounterWrite.AddBuff,target,Body,3);foreach(var id in target.Positive)Add(EncounterWrite.RemoveBuff,target,id);}RaiseLight(1);}
        else return result;
        if(tier==0&&light>=12)Coronate(1);
        if(tier>=5)foreach(var u in fact.Opponents)Add(EncounterWrite.TrueDamage,u,count:u.MaximumHealth);
        return result;
    }
}
