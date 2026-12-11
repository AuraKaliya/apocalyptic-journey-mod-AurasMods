using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Networking.Commands;
using Data.Save;
using HarmonyLib;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private const string HealthPrefix="Aura.Core.Record.Health.";
    private const string HealthPatches="Aura.Core.Record.NativeOriginal";
    [ThreadStatic] private static string? receivingRecordPlayer;
    private Harmony? recordNativeHooks;
    private readonly Dictionary<string,HealthProof> observedHealth=new(StringComparer.Ordinal);
    private readonly HashSet<string> durableHealthRead=new(StringComparer.Ordinal),trackedHealthKeys=new(StringComparer.Ordinal);
    private RoleTable? trackedHealthRole;
    private sealed class HealthProof
    {
        public string Adventure="",Actor="",Operation="",Original="",Evidence="",Field="";
        public int OriginalHp,OriginalMaximum,Hp,Maximum;
        public long Sequence;
        internal string Fingerprint()=>RecordHash(new object[]{Adventure,Actor,Operation,Original,Field,OriginalHp,OriginalMaximum,Sequence,Hp,Maximum});
        internal bool Valid(string adventure,string actor)=>Adventure==adventure&&Actor==actor&&WalletNative.Digest(Operation)&&WalletNative.Digest(Original)&&
            ValidId(Field)&&Sequence>=0&&OriginalMaximum>=1&&Maximum>=1&&Hp<=Maximum&&Evidence==Fingerprint()&&
            (Sequence!=0||Hp==OriginalHp&&Maximum==OriginalMaximum);
    }
    private static string HealthKey(string op)=>HealthPrefix+op;
    private static bool HasHealth(RecordChange c)=>((CareerStatusFields)c.Fields&CareerStatusFields.Health)!=0;
    private void TrackHealthRole(RoleTable role)
    {
        if(ReferenceEquals(trackedHealthRole,role))return;
        trackedHealthRole=role;trackedHealthKeys.Clear();
        foreach(var k in role.SpecialVarMap.Keys.Where(k=>k.StartsWith(HealthPrefix,StringComparison.Ordinal)))trackedHealthKeys.Add(k);
    }
    private void StartHealth(RoleTable role,RecordChange c)
    {
        if(!HasHealth(c))return;
        var witness=new HealthProof{Adventure=c.Adventure,Actor=c.Actor,Operation=c.Operation,Field=c.Field,
            Original=c.Evidence(),OriginalHp=c.Hp,OriginalMaximum=c.Maximum,Hp=role.san,Maximum=role.maxSan};
        witness.Evidence=witness.Fingerprint();TrackHealthRole(role);trackedHealthKeys.Add(HealthKey(c.Operation));
        role.SpecialVarMap[HealthKey(c.Operation)]=JsonConvert.SerializeObject(witness);
    }
    private void RetireHealth(RoleTable role,RecordJournal j,RecordChange current)
    {
        if(!HasHealth(current))return;
        TrackHealthRole(role);
        var keep=j.Pending.Select(p=>p.Operation).Append(current.Operation).ToHashSet(StringComparer.Ordinal);
        foreach(string key in trackedHealthKeys.ToArray())
        {
            if(Held(role,key) is not string raw){trackedHealthKeys.Remove(key);continue;}
            var w=JsonConvert.DeserializeObject<HealthProof>(raw);
            if(w==null||w.Field!=j.Field||keep.Contains(w.Operation))continue;
            trackedHealthKeys.Remove(key);Put(role,key,null);observedHealth.Remove(w.Operation);durableHealthRead.Remove(w.Operation);
        }
    }
    private void InstallRecordNativeHooks()
    {
        var h=new Harmony(HealthPatches);
        try
        {
            var sender=AccessTools.Method(typeof(PlayerManager),"InvokeUserCode_CmdSyncRoleTable__RoleTable",new[]{typeof(NetworkBehaviour),typeof(NetworkReader),typeof(NetworkConnectionToClient)});
            if(sender==null)throw new MissingMethodException("Native role sender");
            h.Patch(sender,prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(BeginRoleInput)){priority=Priority.First},
                finalizer:new HarmonyMethod(typeof(CareerRuleService),nameof(EndRoleInput)){priority=Priority.Last});
            h.Patch(AccessTools.Method(typeof(GameServer),"ReceiveRoleTable",new[]{typeof(RoleTable)}),
                prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(RequireDurableHealth)){priority=Priority.First});
            foreach(string field in new[]{"San","MaxSan"})
            {
                var setter=AccessTools.PropertySetter(typeof(RoleTable),field)??throw new MissingMethodException(field);
                h.Patch(setter,postfix:new HarmonyMethod(typeof(CareerRuleService),nameof(ObservePersonalHealth)){priority=Priority.Last});
            }
            recordNativeHooks=h;
        }
        catch{h.UnpatchAll(HealthPatches);throw;}
    }
    private static void BeginRoleInput(NetworkConnectionToClient __2,out string? __state)
    {__state=receivingRecordPlayer;receivingRecordPlayer=__2==null?null:MirrorCommandDriver.PlayerOf(__2);}
    private static Exception? EndRoleInput(string? __state,Exception? __exception)
    {receivingRecordPlayer=__state;return __exception;}
    private static bool RequireDurableHealth(RoleTable __0)
    {
        var service=CareerScriptBridge.Current;if(service==null||!service.IsFieldAuthority||__0==null||GameSaveManager.GetNowSave() is not SaveInfo save||save.GameVars==null)return true;
        try
        {
            foreach(var p in save.GameVars.Where(x=>x.Key.StartsWith(AnchorPrefix,StringComparison.Ordinal)))
            {
                var a=JsonConvert.DeserializeObject<RecordAnchor>(p.Value);
                if(a?.Health!=null&&a.Actor==__0.Id&&p.Key==HostAnchor(a.Actor,a.Field))service.SeedDurableHealth(save,a);
            }
            return true;
        }
        catch(Exception e){Diag.For(service.log, "career.record-role-waits-for-original-save")?.Write(("actor", __0.Id), ("reason", e.GetBaseException()));return false;}
    }
    private void SeedDurableHealth(SaveInfo save,RecordAnchor a)
    {
        var head=a.Health;if(head==null||durableHealthRead.Contains(head.Operation))return;
        var original=WalletNative.ReadAdventure(save).Data;
        if((string?)original["GameVars"]?[HostAnchor(a.Actor,a.Field)] is not string text)throw new InvalidOperationException("Original health anchor is unavailable.");
        var stored=JsonConvert.DeserializeObject<RecordAnchor>(text);
        var lower=stored?.Actor==a.Actor&&stored.Adventure==a.Adventure&&stored.Health?.Operation==head.Operation?DiskHealth(original["roleTable"]?[a.Actor],stored):null;
        if(lower==null||!Later(lower,head))throw new InvalidOperationException("The saved personal health and its original operation disagree.");
        if(save.roleTable?.TryGetValue(a.Actor,out var live)==true&&HealthOf(live,a.Adventure,head.Operation) is HealthProof loaded&&Later(loaded,lower))lower=loaded;
        if(observedHealth.TryGetValue(head.Operation,out var known)&&Later(known,lower))lower=known;
        observedHealth[head.Operation]=lower;durableHealthRead.Add(head.Operation);
    }
    private static void ObservePersonalHealth(RoleTable __instance)
    {
        if(!ReferenceEquals(RoleTable.Instance,__instance)||CareerScriptBridge.Current is not CareerRuleService service||__instance.SpecialVarMap==null)return;
        try
        {
            service.TrackHealthRole(__instance);
            foreach(string key in service.trackedHealthKeys.ToArray())
            {
                if(!__instance.SpecialVarMap.ContainsKey(key)){service.trackedHealthKeys.Remove(key);continue;}
                var w=JsonConvert.DeserializeObject<HealthProof>(__instance.SpecialVarMap[key]);
                if(w==null||w.Actor!=__instance.Id||key!=HealthKey(w.Operation)||w.Fingerprint()!=w.Evidence||
                    w.Hp==__instance.san&&w.Maximum==__instance.maxSan||__instance.maxSan<1||__instance.san>__instance.maxSan)continue;
                w.Sequence=checked(w.Sequence+1);w.Hp=__instance.san;w.Maximum=__instance.maxSan;w.Evidence=w.Fingerprint();
                __instance.SpecialVarMap[key]=JsonConvert.SerializeObject(w);
            }
        }
        catch(Exception error){Diag.For(service.log, "career.record-health-pending")?.Write(("reason", error.GetBaseException()));}
    }
    private static HealthProof? HealthOf(RoleTable role,string adventure,string op)
    {
        if(Held(role,HealthKey(op)) is not string text)return null;
        var w=JsonConvert.DeserializeObject<HealthProof>(text);
        return w!=null&&w.Operation==op&&w.Valid(adventure,role.Id)&&w.Hp==role.san&&w.Maximum==role.maxSan?w:null;
    }
    private static bool RealHealth(RecordChange delta,HealthProof? w)=>w!=null&&w.Operation==delta.Operation&&w.Original==delta.Evidence()&&
        w.OriginalHp==delta.Hp&&w.OriginalMaximum==delta.Maximum&&w.Field==delta.Field;
    private static bool Later(HealthProof actual,HealthProof earlier)=>actual.Operation==earlier.Operation&&actual.Original==earlier.Original&&
        (actual.Sequence>earlier.Sequence||actual.Sequence==earlier.Sequence&&actual.Evidence==earlier.Evidence);
    private void RetainReceivedHealth(RoleTable native,RecordAnchor head)
    {
        if(head.Health==null)return;
        var candidate=HealthOf(native,head.Adventure,head.Health.Operation);
        var old=head.Health;
        if(observedHealth.TryGetValue(old.Operation,out var latest)&&Later(latest,old))old=latest;
        if(candidate!=null&&Later(candidate,old)){observedHealth[old.Operation]=candidate;return;}
        // This is a stale detached network snapshot. Keep the newest genuine owner write in the host copy without firing a heal or damage notification.
        native.san=old.Hp;native.maxSan=old.Maximum;Put(native,HealthKey(old.Operation),JsonConvert.SerializeObject(old));
    }
    private static HealthProof? DiskHealth(JToken? role,RecordAnchor? head)
    {
        if(head?.Health==null||role is not JObject body||(string?)body["SpecialVarMap"]?[HealthKey(head.Health.Operation)] is not string raw)return null;
        var next=JsonConvert.DeserializeObject<HealthProof>(raw);
        return next!=null&&next.Valid(head.Adventure,head.Actor)&&Later(next,head.Health)&&
            (int?)body["san"]==next.Hp&&(int?)body["maxSan"]==next.Maximum?next:null;
    }
}
