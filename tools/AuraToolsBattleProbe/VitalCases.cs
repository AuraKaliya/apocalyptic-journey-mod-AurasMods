using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Fight.StatusCommand;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private class VitalEffects : INativeDeathEffects
    {
        internal SnapshotBuilder State=null!; internal NativeVitalRules Vital=null!; internal LegacyDeathOracle Death=null!;
        internal readonly List<string> Trace=new(); internal readonly List<long> AfterHits=new(); internal readonly List<long> Revivals=new();
        internal Action<string,string,IReadOnlyDictionary<string,StateValue>>? Callback { get; set; }
        internal string Id(long owner)=>State.Entities[owner].Fields["unit/InstanceId"].AsText();
        public NativeDamageType DamageType(string name){var type=ResourceLoader.Load<CustomDamageType>("Configs/DamageType/"+name);if(type==null)throw new NotSupportedException(name);return new(type.ignoreDefend,type.CanUseTough,type.popUpType);}
        public void Emit(string name,string type,IReadOnlyDictionary<string,StateValue> fields)
        {
            if(NativeEventBroadcast.ShouldSend(State,name))Trace.Add(NativeVitalObservation.Line("broadcast",name,type,fields));
            // Native typed dispatch also invokes the earlier untyped listener registered by this fixture.
            if(type=="HealData"){Trace.Add(NativeVitalObservation.Line("event",name,"",NativeVitalObservation.Fields()));Callback?.Invoke(name,"",NativeVitalObservation.Fields());}
            Trace.Add(NativeVitalObservation.Line("event",name,type,fields));Callback?.Invoke(name,type,fields);
        }
        public virtual void Enqueue(string name,long owner,IReadOnlyDictionary<string,StateValue> fields)=>Trace.Add(NativeVitalObservation.Line("command",name,Id(owner),fields));
        // These fixture boundaries contain native UI updates only. Their resulting mechanical role fields are compared separately.
        public void RolePropertyChanged(string name) { }
        public void UpdateStatus(long owner) { }
        public void Resurrect(long owner,int percent)=>Death.Resurrect(owner,percent);
        public void ScheduleAfterHit(long owner)=>AfterHits.Add(owner);
        public void CheckAllBuff(long owner,string way){if(State.Entities[owner].Fields["buffs"].AsReferences().Count!=0)throw new NotSupportedException("Unexpected fixture buff.");}
        public void ScheduleResurrectionFinish(long owner,int milliseconds){if(milliseconds!=200)throw new InvalidOperationException();Revivals.Add(owner);}
        public virtual void EnemyDead(long owner)=>throw new NotSupportedException("Final enemy death is not part of the resurrection fixture.");
        public void MarkRoleDead(string id)=>throw new NotSupportedException("Unexpected terminal role death.");
        public void ResolveFakeDefeat(long owner)=>throw new NotSupportedException("Unexpected fake battle.");
        public void TurnEnd()=>throw new NotSupportedException("Unexpected turn end.");
        public void SchedulePlayerDeathCheck(long owner,int milliseconds)=>throw new NotSupportedException("Unexpected terminal death check.");
        internal static VitalEffects Start(BattleSnapshot snapshot){var hooks=new VitalEffects{State=snapshot.Fork()};hooks.Vital=new NativeVitalRules(hooks.State,hooks);hooks.Death=new LegacyDeathOracle(hooks.State,hooks.Vital,hooks);return hooks;}
    }
    private IEnumerator VitalCase()
    {
        var player=(StatusManager)FightPlayer.Instance.Status;var enemy=(StatusManager)EnemyManager.Instance.enemyList.First().Status;
        var baseline=Capture("vitals-before");var playerId=baseline.Snapshot.Entities.Single(x=>x.Kind==EntityKind.Unit&&x.Fields["unit/InstanceId"].AsText()==player.InstanceId).Id;
        var enemyId=baseline.Snapshot.Entities.Single(x=>x.Kind==EntityKind.Unit&&x.Fields["unit/InstanceId"].AsText()==enemy.InstanceId).Id;
        var originalHp=enemy.curHp;var originalMax=enemy.maxHp;var originalDefend=enemy.defend;var originalPlayerHp=player.curHp;var originalPlayerMax=player.maxHp;var originalPlayerDefend=player.defend;
        var originalSan=RoleTable.Instance.san;var originalMaxSan=RoleTable.Instance.maxSan;
        var oldDynamic=enemy.dynamicVariables.ToArray();var oldPlayerDynamic=player.dynamicVariables.ToArray();var oldFilters=enemy.DamageFilter.ToArray();
        var originalRecord=FightManager.Instance.statusData[enemy.InstanceId];var golden=new JArray();var matrix=0;var setterCases=0;var recordCases=0;
        using var observation=new NativeVitalObservation(player,enemy);
        void Write(VitalEffects model,long id,string key,StateValue value)=>model.State.Entities[id]=model.State.Entities[id].WithField(key,value);
        void Compare(VitalEffects model,string label)
        {
            if(observation.Error!=null)throw observation.Error;
            foreach(var pair in new[]{(Status:enemy,Id:enemyId),(Status:player,Id:playerId)})
            {
                var f=model.State.Entities[pair.Id].Fields;
                if(f["status/curHp"].AsInt32()!=pair.Status.curHp||f["status/maxHp"].AsInt32()!=pair.Status.maxHp||f["status/defend"].AsInt32()!=pair.Status.defend)
                    throw new InvalidOperationException(label+" native HP/shield differs: "+pair.Status.InstanceId+" native="+pair.Status.curHp+","+pair.Status.maxHp+","+pair.Status.defend+" expected="+f["status/curHp"].AsInt32()+","+f["status/maxHp"].AsInt32()+","+f["status/defend"].AsInt32());
            }
            if(!model.Trace.SequenceEqual(observation.Trace))throw new InvalidOperationException(label+" event/command order differs\nexpected:"+string.Join("\n",model.Trace)+"\nactual:"+string.Join("\n",observation.Trace));
        }
        void ResetNative()
        {
            observation.Recording=false;observation.Callback=null;
            enemy.curHp=originalHp;enemy.maxHp=originalMax;enemy.defend=originalDefend;
            player.curHp=originalPlayerHp;player.maxHp=originalPlayerMax;player.defend=originalPlayerDefend;RoleTable.Instance.san=originalSan;RoleTable.Instance.maxSan=originalMaxSan;
            enemy.dynamicVariables.Clear();foreach(var p in oldDynamic)enemy.dynamicVariables[p.Key]=p.Value;
            player.dynamicVariables.Clear();foreach(var p in oldPlayerDynamic)player.dynamicVariables[p.Key]=p.Value;
            enemy.DamageFilter.Clear();foreach(var p in oldFilters)enemy.DamageFilter[p.Key]=p.Value;
        }
        try
        {
            stage="native hit matrix";
            foreach(var damageType in new[]{"Normal","True","Dot"})
            foreach(var amount in new[]{1,17,99,250})
            foreach(var shield in new[]{0,25})
            foreach(var cap in new[]{1f,.1f,.125f})
            foreach(var filter in new[]{0f,50f,100f})
            {
                ResetNative();var model=VitalEffects.Start(baseline.Snapshot);
                enemy.curHp=60;enemy.maxHp=100;enemy.defend=shield;enemy.dynamicVariables["MaxChangeHp"]=cap;enemy.dynamicVariables["thisHP"]=15;
                enemy.dynamicVariables["AttackedDefaultDamage"]=0;enemy.dynamicVariables["AttackedPercentDamage"]=1;enemy.DamageFilter.Clear();enemy.DamageFilter["aura-fixture"]=filter;
                foreach(var item in new[]{("status/curHp",StateValue.Int32(60)),("status/maxHp",StateValue.Int32(100)),("status/defend",StateValue.Int32(shield)),
                    ("status/dynamic/MaxChangeHp",StateValue.Float32(cap)),("status/dynamic/thisHP",StateValue.Float32(15)),("status/dynamic/AttackedDefaultDamage",StateValue.Float32(0)),("status/dynamic/AttackedPercentDamage",StateValue.Float32(1)),("status/damageFilter/aura-fixture",StateValue.Float32(filter))})Write(model,enemyId,item.Item1,item.Item2);
                observation.Reset(true);var result=model.Vital.Hit(enemyId,amount,damageType,"aura-fixture",player.InstanceId);enemy.Hit(amount,damageType,"aura-fixture",player.InstanceId);
                Compare(model,"hit "+matrix);matrix++;
                if(BitConverter.ToInt32(BitConverter.GetBytes(enemy.dynamicVariables["thisHP"]),0)!=model.State.Entities[enemyId].Fields["status/dynamic/thisHP"].AsFloat32Bits())throw new InvalidOperationException("Hit cap accumulation differs.");
                golden.Add(new JObject{["damageType"]=damageType,["ignoreDefend"]=model.DamageType(damageType).IgnoreDefend,["amount"]=amount,["shield"]=shield,["capBits"]=BitConverter.ToInt32(BitConverter.GetBytes(cap),0),["filterBits"]=BitConverter.ToInt32(BitConverter.GetBytes(filter),0),
                    ["hp"]=enemy.curHp,["defend"]=enemy.defend,["thisHpBits"]=BitConverter.ToInt32(BitConverter.GetBytes(enemy.dynamicVariables["thisHP"]),0),["disposition"]=result.Disposition.ToString(),["hit"]=observation.Commands.FirstOrDefault(x=>x.Name=="DamageText").Fields?["hit"].AsInt32()});
            }
            observation.Recording=false;Check(matrix==216,"native hit matrix matches HP shield caps filters event order and commands");details["vitalHitCases"]=matrix;
            File.WriteAllText(Path.Combine(Output,"native-vital-golden.json"),golden.ToString(Formatting.Indented));
            stage="native health setters and healing";
            foreach(var target in new[]{(Status:enemy,Id:enemyId),(Status:player,Id:playerId)})
            foreach(var operation in new[]{"hp","max","defend","heal"})
            foreach(var value in new[]{-9,0,7,220})
            {
                ResetNative();var model=VitalEffects.Start(baseline.Snapshot);var status=target.Status;status.dynamicVariables["ConversionRate"]=.5f;Write(model,target.Id,"status/dynamic/ConversionRate",StateValue.Float32(.5f));
                observation.Reset(true);
                switch(operation){case "hp":model.Vital.SetCurHp(target.Id,value);status.CurHp=value;break;case "max":model.Vital.SetMaxHp(target.Id,value);status.MaxHp=value;break;case "defend":model.Vital.SetDefend(target.Id,value);status.Defend=value;break;default:model.Vital.Heal(target.Id,value,"Heal");status.Heal(value,"Heal");break;}
                Compare(model,operation+" "+value);var adv=model.State.Entities.Values.Single(x=>x.Kind==EntityKind.Adventure);
                if(adv.Fields["role/san"].AsInt32()!=RoleTable.Instance.san||adv.Fields["role/maxSan"].AsInt32()!=RoleTable.Instance.maxSan)throw new InvalidOperationException("Role health persistence differs.");setterCases++;
            }
            observation.Recording=false;Check(setterCases==32,"native HP maximum shield healing and adventure role persistence match");details["vitalSetterCases"]=setterCases;
            details["nativeHealPresentationCommands"]=observation.HealPresentationCommands;
            for(var callbackCase=0;callbackCase<3;callbackCase++)
            {
                ResetNative();var model=VitalEffects.Start(baseline.Snapshot);var maximum=enemy.maxHp;
                if(callbackCase==0)
                {
                    model.Callback=(name,type,data)=>{if(name=="HealOut"+enemy.InstanceId)model.Vital.SetMaxHp(enemyId,maximum+20);};
                    observation.Callback=(name,type,data)=>{if(name=="HealOut"+enemy.InstanceId)enemy.MaxHp=maximum+20;};
                    observation.Reset(true);model.Vital.SetCurHp(enemyId,maximum+10);enemy.CurHp=maximum+10;
                }
                else if(callbackCase==1)
                {
                    model.Callback=(name,type,data)=>{if(name=="HpChange"+enemy.InstanceId)Write(model,enemyId,"status/maxHp",StateValue.Int32(4));};
                    observation.Callback=(name,type,data)=>{if(name=="HpChange"+enemy.InstanceId)enemy.maxHp=4;};
                    observation.Reset(true);model.Vital.SetCurHp(enemyId,-500);enemy.CurHp=-500;
                }
                else
                {
                    model.Callback=(name,type,data)=>{if(type=="HealData")Write(model,enemyId,"status/dynamic/HealMultiplier",StateValue.Float32(4));};
                    observation.Callback=(name,type,data)=>{if(type=="HealData")enemy.dynamicVariables["HealMultiplier"]=4;};
                    observation.Reset(true);model.Vital.Heal(enemyId,3,"Heal");enemy.Heal(3,"Heal");
                }
                Compare(model,"vital callback "+callbackCase);
            }
            observation.Recording=false;observation.Callback=null;Check(true,"native health callbacks reread maximum and retain already computed healing");details["vitalCallbackCases"]=3;
            ResetNative();stage="native server record commands";
            foreach(var current in new[]{-5,60,130})foreach(var value in new[]{-200,-30,0,17,200})foreach(var command in new[]{"CurHp","MaxHp","Defend"})
            {
                var initial=new StatusDataTransfer(enemy,7){maxHp=100,curHp=current,defend=25};FightManager.Instance.statusData[enemy.InstanceId]=initial;
                var predicted=NativeStatusRecords.Apply(new NativeStatusRecord(enemy.InstanceId,100,current,25,(long)initial.state,7),command,value).Last();
                ClientCommandBase actual=command=="CurHp"?new CurHp():command=="MaxHp"?new MaxHp():new Defend();actual.Create(value,enemy.InstanceId);actual.Validate();actual.Execute();
                var record=FightManager.Instance.statusData[enemy.InstanceId];
                if(record.curHp!=predicted.Current||record.maxHp!=predicted.Maximum||record.defend!=predicted.Defend||record.Version!=predicted.Version)throw new InvalidOperationException("Server record differs "+command+" "+current+" "+value);
                recordCases++;
            }
            FightManager.Instance.statusData[enemy.InstanceId]=originalRecord;Check(recordCases==45,"native server HP shield and maximum records preserve copy and version semantics");details["vitalRecordCases"]=recordCases;
        }
        finally{observation.Recording=false;observation.Callback=null;ResetNative();FightManager.Instance.statusData[enemy.InstanceId]=originalRecord;}
        yield return Stable();
        stage="real server lethal hit and resurrection";
        var resurrectionTraces=new List<string[]>();
        foreach(var grantOnDeath in new[]{false,true})
        {
        enemy.dynamicVariables["liveCount"]=grantOnDeath?0:1;enemy.dynamicVariables["MaxChangeHp"]=1;enemy.dynamicVariables["thisHP"]=0;enemy.dynamicVariables["AttackedDefaultDamage"]=0;enemy.dynamicVariables["AttackedPercentDamage"]=1;enemy.DamageFilter.Clear();
        enemy.curHp=60;enemy.maxHp=100;enemy.defend=0;FightManager.Instance.statusData[enemy.InstanceId]=new StatusDataTransfer(enemy,originalRecord.Version);
        var live=Capture(grantOnDeath?"vitals-granted-life-before":"vitals-lethal-before");var simulation=VitalEffects.Start(live.Snapshot);
        if(grantOnDeath)
        {
            simulation.Callback=(name,type,data)=>{if(name=="BeforeDead"+enemy.InstanceId)simulation.Vital.AddDynamic(enemyId,"liveCount",1);};
            observation.Callback=(name,type,data)=>{if(name=="BeforeDead"+enemy.InstanceId)enemy.AddDynamicVariable("liveCount",1);};
        }
        observation.Reset(false);simulation.Vital.Hit(enemyId,200,"Normal","aura-fixture",player.InstanceId);enemy.Hit(200,"Normal","aura-fixture",player.InstanceId);
        var simulatedRecord=NativeStatusRecords.Apply(new NativeStatusRecord(enemy.InstanceId,100,60,0,0,originalRecord.Version),"CurHp",-100).Last();
        var resolved=LegacyStatusResolutionOracle.Resolve(simulation.State,enemyId,simulatedRecord,simulation.Death);
        yield return Until(()=>enemy.isResurrecting,"authoritative death starts resurrection");
        if(enemy.curHp!=resolved.Current||enemy.maxHp!=resolved.Maximum||enemy.state!=(IStatusManager.State)resolved.Status||enemy.dynamicVariables["liveCount"]!=0)throw new InvalidOperationException("Authoritative native resurrection differs.");
        yield return Until(()=>!enemy.isResurrecting,"resurrection completion");
        simulation.Death.FinishResurrection(enemyId);foreach(var id in simulation.AfterHits)simulation.Vital.FinishHitAtEndOfFrame(id);
        if(observation.Error!=null)throw observation.Error;
        // RPC delivery may interleave with frame-end work, but this path's mechanical commands/events must match exactly.
        if(!simulation.Trace.SequenceEqual(observation.Trace))throw new InvalidOperationException("Real resurrection trace differs\nexpected:"+string.Join("\n",simulation.Trace)+"\nactual:"+string.Join("\n",observation.Trace));
        observation.Recording=false;observation.Callback=null;resurrectionTraces.Add(observation.Trace.ToArray());
        if(enemy.curHp!=100||enemy.state!=IStatusManager.State.Default||enemy.dynamicVariables["ResurrectionSource"]!=0)throw new InvalidOperationException("Resurrection did not settle.");
        yield return Stable();
        }
        details["vitalResurrectionTraces"]=resurrectionTraces;details["vitalResurrectionCases"]=resurrectionTraces.Count;
        Check(resurrectionTraces.Count==2,"real lethal hit server settlement life consumption and delayed resurrection match");
        yield return Stable();Capture("vitals-after");
    }
}
