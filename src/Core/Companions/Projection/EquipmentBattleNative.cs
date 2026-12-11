using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class GearOpening
    {
        internal string Token="";
        internal readonly HashSet<string> Entered=new(StringComparer.Ordinal);
    }
    private readonly ConditionalWeakTable<Partner,GearOpening> gearBodies=new();
    private bool GearStatusMatches(StatusManager owner,string id,string expected)
    {
        var held=owner.GetBuff(id)?.buffConfig;
        if(CarrySource(DataType.Buff,id,held?.dataConfig?.data)!=expected)return false;
        if(held==null)return true;
        if(held.BuffId!=id||!ReferenceEquals(held.status,owner)||held.dataConfig==null||
            held.dataConfig.Type!=DataType.Buff||held.dataConfig.isCompiling||
            !GameConfigManager.Instance.DataConfigCache.TryGetValue(id,out var original))return false;
        var actual=held.dataConfig.scriptExecutor?.ScriptDict;
        var cached=original.scriptExecutor?.ScriptDict;
        return actual!=null&&cached!=null&&actual.Count==cached.Count&&cached.All(entry=>
            entry.Value!=null&&actual.TryGetValue(entry.Key,out var callback)&&entry.Value.Equals(callback));
    }
    internal void ApplyEquipmentOpening(Partner partner)
    {
        if(Battle is not Aura.Core.Api.Hosting.ScopeRef scope||partner==null||partner.Status is not StatusManager body||
            !ReferenceEquals(RoleBody(partner.InstanceId),body)||!actors.TryGetValue((scope,partner.InstanceId),out var actor)||
            actor.Data.Retired||actor.LocalRetired||actor.Data.UseCarriedBody||actor.Data.OpeningEffects.Count==0||
            !ReferenceEquals(actor.Model,partner)||actor.Data.Owner!=authority?.LocalPlayer.Id||
            !NativeCompanions.IsRoleWriter(body)||FightManager.Instance==null||FightManager.Instance.IsFake)return;
        var original=gearBodies.GetOrCreateValue(partner);
        if(original.Token.Length>0&&original.Token!=actor.Data.Token)return;original.Token=actor.Data.Token;
        foreach(var effect in actor.Data.OpeningEffects)
        {
            if(original.Entered.Contains(effect.Key))continue;
            // This physical partner may be observed from both native registration and the next authenticated projection.
            original.Entered.Add(effect.Key);
            try
            {
                var current=body.GetBuff(effect.Key);
                if(!actor.Data.OpeningSources.TryGetValue(effect.Key,out var source)||!GearStatusMatches(body,effect.Key,source))
                {Diag.For(log, "equipment.opening-unavailable")?.Write(("unit", actor.Data.Token), ("buff", effect.Key), ("reason", "OriginalSource"));continue;}
                int prior=current?.buffConfig.Level??0;
                body.AddBuff(effect.Key,effect.Value);
                int after=body.GetBuff(effect.Key)?.buffConfig.Level??0;
                Diag.For(log, "equipment.opening-applied")?.Write(
                    ("unit", actor.Data.Token), ("owner", actor.Data.Owner), ("buff", effect.Key),
                    ("before", prior), ("after", after));
            }
            catch(Exception e){Diag.For(log, "equipment.opening-reconcile")?.Write(("unit", actor.Data.Token), ("buff", effect.Key), ("reason", e.GetBaseException()));}
        }
    }
    internal int PartnerInitiative(Partner partner)
    {
        if(partner!=null&&Battle is Aura.Core.Api.Hosting.ScopeRef b&&actors.TryGetValue((b,partner.InstanceId),out var actor)&&!actor.Data.Retired&&
            !actor.LocalRetired&&ReferenceEquals(partner,actor.Model))return actor.Data.Initiative;
        return 100;
    }
}

internal sealed partial class NativeCompanions
{
    private sealed class OriginalQueue
    {
        internal object? Epoch;
        internal readonly SortedDictionary<int,string[]> Revisions=new();
    }
    private readonly ConditionalWeakTable<FightManager,OriginalQueue> queueOrders=new();
    private static readonly FieldInfo? AppliedIntent=AccessTools.Field(typeof(FightManager),"lastAppliedActionIntentBatchRevision");
    private static readonly Dictionary<Type,FieldInfo?> capturedQueues=new();
    private void AttachEquipmentBattle()
    {
        Hook(typeof(FightManager),nameof(FightManager.DOAllAction),post:nameof(WrapEquipmentOrder));
        Hook(typeof(FightManager),"UserCode_RpcApplyActionIntentBatch__Int32__String",post:nameof(ReceiveOriginalOrder));
    }
    private static void ReceiveOriginalOrder(FightManager __instance,int __0,string __1)
    {
        if(active==null||__instance==null||__instance.isServer||__instance.IsFake||string.IsNullOrEmpty(__1)||__0<=0)return;
        try
        {
            if(JObject.Parse(__1)["Intents"] is not JArray intents||intents.Count>512)return;
            string[] units=intents.Select(v=>(string?)v["InstanceId"]??"").ToArray();
            if(units.Any(string.IsNullOrEmpty)||units.Distinct(StringComparer.Ordinal).Count()!=units.Length)return;
            var q=active.queueOrders.GetOrCreateValue(__instance);
            if(!ReferenceEquals(q.Epoch,__instance.TempVarsMap)){q.Epoch=__instance.TempVarsMap;q.Revisions.Clear();}
            q.Revisions[__0]=units;while(q.Revisions.Count>8)q.Revisions.Remove(q.Revisions.Keys.First());
        }
        catch(Exception e){active.world.GearIssue("原生行动队列接收",e);}
    }
    private static void WrapEquipmentOrder(FightManager __instance,ref IEnumerator __result)
    {
        if(active!=null&&__instance!=null&&!__instance.IsFake&&__result!=null)__result=EquipmentOrder(active,__instance,__result);
    }
    private static IEnumerator EquipmentOrder(NativeCompanions bridge,FightManager fight,IEnumerator original)
    {
        object epoch=fight.TempVarsMap;bool first=true,aligned=false;
        try
        {
            if(fight.isServer&&ReferenceEquals(active,bridge))
             {
                 var prepare=bridge.world.PrepareSetOwners(fight);
                 try
                 {
                     while(true)
                     {
                         bool ready;
                         try {ready=prepare.MoveNext();}
                         catch(Exception e){bridge.world.GearIssue("精灵装备开轮",e);break;}
                         if(!ready)break;
                         yield return prepare.Current;
                     }
                 }
                 finally {(prepare as IDisposable)?.Dispose();}
                 if(!ReferenceEquals(FightManager.Instance,fight)||!ReferenceEquals(epoch,fight.TempVarsMap)||FightUI.IsReset)yield break;
                 var shields=bridge.world.BeginSchoolPreparation(fight);
                 while(ReferenceEquals(active,bridge)&&ReferenceEquals(epoch,fight.TempVarsMap)&&bridge.world.WaitingSchoolPreparation(fight,shields))yield return null;
                 var survey=bridge.world.SurveySchoolBodies(fight);
                 try
                 {
                     while(ReferenceEquals(active,bridge)&&ReferenceEquals(epoch,fight.TempVarsMap))
                     {
                         bool ready;
                         try{ready=survey.MoveNext();}catch(Exception e){bridge.world.GearIssue("培养被动的开轮采样",e);break;}
                         if(!ready)break;
                         yield return survey.Current;
                     }
                 }
                 finally{(survey as IDisposable)?.Dispose();}
                 if(!ReferenceEquals(FightManager.Instance,fight)||!ReferenceEquals(epoch,fight.TempVarsMap)||FightUI.IsReset)yield break;
             }
             while(true)
             {
                 if(ReferenceEquals(active,bridge)&&ReferenceEquals(FightManager.Instance,fight)&&ReferenceEquals(epoch,fight.TempVarsMap))
                {
                    try
                    {
                        if(first&&fight.isServer)bridge.OrderAuthority(fight);
                        else if(!first&&!aligned&&!fight.isServer){bridge.OrderRecipient(fight,original,epoch);aligned=true;}
                    }
                    catch(Exception e){bridge.world.GearIssue("精灵实际行动次序",e);}
                }
                first=false;if(!original.MoveNext())yield break;yield return original.Current;
            }
        }
        finally{(original as IDisposable)?.Dispose();}
    }
    private static FightObject[] SortedPartners(IReadOnlyList<FightObject> source,Func<Partner,int> order)
    {
        var slots=Enumerable.Range(0,source.Count).Where(i=>source[i] is Partner p&&p!=null&&p.Status!=null&&
            p.Status.state!=IStatusManager.State.Dead).ToArray();
        var sorted=slots.Select(i=>source[i]).OrderBy(v=>order((Partner)v)).ToArray();var result=source.ToArray();
        for(int i=0;i<slots.Length;i++)result[slots[i]]=sorted[i];
        return result;
    }
    private void OrderAuthority(FightManager fight)
    {
        if(fight.ActionQueue==null||!fight.ActionQueue.OfType<Partner>().Any(p=>world.PartnerInitiative(p)!=100))return;
        var result=SortedPartners(fight.ActionQueue,p=>-world.PartnerInitiative(p));
        if(!result.SequenceEqual(fight.ActionQueue))fight.ActionQueue=result.ToList();
    }
    private void OrderRecipient(FightManager fight,IEnumerator original,object epoch)
    {
        if(AppliedIntent?.GetValue(fight) is not int revision||!queueOrders.TryGetValue(fight,out var state)||!ReferenceEquals(state.Epoch,epoch)||
            !state.Revisions.TryGetValue(revision,out var ids))return;
        var type=original.GetType();
        if(!capturedQueues.TryGetValue(type,out var slot))capturedQueues[type]=slot=type.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)
            .SingleOrDefault(f=>f.FieldType==typeof(ImmutableList<FightObject>));
        if(slot?.GetValue(original) is not ImmutableList<FightObject> physical)return;
        var positions=ids.Select((id,index)=>(id,index)).ToDictionary(v=>v.id,v=>v.index,StringComparer.Ordinal);
        if(physical.OfType<Partner>().Any(p=>p.Status==null||!positions.ContainsKey(p.Status.InstanceId)))return;
        var next=SortedPartners(physical,p=>positions[p.Status.InstanceId]);
        if(!next.SequenceEqual(physical))slot.SetValue(original,ImmutableList.CreateRange(next));
    }
}

internal sealed partial class CompanionProjectionService
{
    internal void GearIssue(string operation,Exception error)=>Diag.For(log, "equipment.battle-unavailable")?.Write(("operation", operation), ("reason", error.GetBaseException()));
}
