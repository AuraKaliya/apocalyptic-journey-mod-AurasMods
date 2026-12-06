using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class OriginClaim
    {
        public string Provider="",Definition="",Item="",Player="",Room="";
        public long Members;
        internal string Key=>AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{Provider,Definition,Player,Item}));
    }
    private sealed class LocalOrigin
    {
        internal OriginClaim Claim=null!;internal RoleTable Role=null!;internal ScopeRef? Adventure;
        internal NetworkTicket? Ticket;internal double Retry;
    }
    private readonly Dictionary<string,LocalOrigin> personalOrigins=new(StringComparer.Ordinal);
    private void TrackOrigin(RoleTable role,DataConfig item,string provider,string definition)
    {
        var room=network.CurrentMembership;
        var claim=new OriginClaim{Provider=provider,Definition=definition,Item=item.InstanceID,Player=role.Id,Room=room.RoomId,Members=room.Generation};
        if(!personalOrigins.TryAdd(claim.Key,new LocalOrigin{Claim=claim,Role=role}))return;
        // A local apply has its native item and caps in the same player role. The host writer will confirm the original .sav.
        if(!IsFieldAuthority)PlayerManager.Instance?.CmdSyncRoleTable(role);
        TickOrigins();
    }
    private Result<Unit> ValidateOrigin(ScopeRef scope,OriginClaim claim,string actor)
    {
        var room=network.CurrentMembership;
        if(claim==null||scope.Kind!=ScopeKind.Adventure||!IsFieldAuthority||!scopes.IsLive(scope)||actor!=claim.Player||
            !ValidId(claim.Item)||!ValidId(claim.Provider)||!ValidId(claim.Definition)||claim.Room!=room.RoomId||claim.Members!=room.Generation)
            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The original equipment owner or adventure ended.");
        var save=GameSaveManager.GetNowSave();if(save?.roleTable==null||!save.roleTable.TryGetValue(actor,out var role)||role.Id!=actor)
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for the original native role.");
        string key="Aura.Career.OriginGrant/"+claim.Key;
        var plan=declarations.Values.Where(d=>d.Provider==claim.Provider).SelectMany(d=>d.Spec.AcquisitionGrants).FirstOrDefault(g=>g.Definition==claim.Definition);
        if(plan==null||!role.blessingConfigs.Any(x=>x.InstanceID==claim.Item&&x.data.TryGetValue("Id",out var id)&&id==claim.Definition)||
            !role.SpecialVarMap.TryGetValue(key,out var stamp)||!stamp.StartsWith("done/",StringComparison.Ordinal))
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The native original blessing or its owner receipt has not arrived.");
        try
        {
            var data=JObject.Parse(stamp.Substring(5));int[] before=data["before"]!.ToObject<int[]>()!,after=data["after"]!.ToObject<int[]>()!;
            var grant=new[]{plan.Primary,plan.Secondary,plan.Other};
            if((string?)data["player"]!=actor||(string?)data["instance"]!=claim.Item||before.Length!=3||after.Length!=3||
                !after.SequenceEqual(data["applied"]!.ToObject<int[]>()!)||
                !before.Select((n,i)=>(int)Math.Min(int.MaxValue,(long)Math.Max(0,n)+grant[i])).SequenceEqual(after))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"Original blessing and native cap changes differ.");
            var current=RankCaps(role);string hostMark=OriginSeal(save,claim,stamp,after);
            if(save.GameVars.TryGetValue(key,out var prior)&&prior!=hostMark)
                return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"The host record belongs to another original native grant.");
            if(!current.SequenceEqual(after)&&(!save.GameVars.ContainsKey(key)||!LaterCaps(save,claim,key,after,current)))
                return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"The original native cap values or verified later changes are missing.");
        }
        catch(Exception){return Result<Unit>.Failure(CoreErrorCode.Conflict,"Invalid original blessing receipt.");}
        return Result<Unit>.Success(Unit.Value);
    }
    private static string OriginSeal(SaveInfo save,OriginClaim p,string stamp,int[] caps)=>JsonConvert.SerializeObject(new{
        schema=1,save=RankHash(save.Name,save.CreatedTime),actor=p.Player,definition=p.Definition,instance=p.Item,identity=AtomicFileStore.Key(stamp),caps});
    // Only a later host-confirmed grant or a saved original progression proves a changed cap triple.
    private static bool LaterCaps(SaveInfo save,OriginClaim p,string originalKey,int[] expected,int[] actual)
    {
        var changes=new List<(int[] From,int[] To)>();
        foreach(var row in save.GameVars)
        {
            if(row.Key==originalKey)continue;
            if(row.Key.StartsWith("Aura.Career.OriginGrant/",StringComparison.Ordinal))
            {
                if(!save.roleTable[p.Player].SpecialVarMap.TryGetValue(row.Key,out string stamp)||!stamp.StartsWith("done/",StringComparison.Ordinal))continue;
                var seal=JObject.Parse(row.Value);if((string?)seal["actor"]!=p.Player||(string?)seal["identity"]!=AtomicFileStore.Key(stamp))continue;
                var proof=JObject.Parse(stamp.Substring(5));var from=proof["before"]!.ToObject<int[]>()!;var to=proof["applied"]!.ToObject<int[]>()!;
                if(to.SequenceEqual(seal["caps"]!.ToObject<int[]>()!))changes.Add((from,to));
            }
            else if(row.Key.StartsWith("Aura.CareerRank/1/",StringComparison.Ordinal))
            {
                var account=JsonConvert.DeserializeObject<RankAccount>(row.Value);
                if(account?.Player==p.Player&&account.Advances!=null)changes.AddRange(account.Advances.Values.Select(x=>(x.CapsBefore,x.CapsAfter)));
            }
        }
        var remaining=new Queue<int[]>();remaining.Enqueue(expected);var seen=new HashSet<string>(StringComparer.Ordinal);
        while(remaining.Count>0)
        {
            var values=remaining.Dequeue();if(values.SequenceEqual(actual))return true;
            if(!seen.Add(string.Join(",",values)))continue;
            foreach(var next in changes)if(next.From!=null&&next.To!=null&&next.From.Length==3&&next.To.Length==3&&next.From.SequenceEqual(values))remaining.Enqueue(next.To);
        }
        return false;
    }
    private string PersistOrigin(ScopeRef scope,OriginClaim claim,string actor)
    {
        var valid=ValidateOrigin(scope,claim,actor);if(!valid.IsSuccess)throw new InvalidOperationException(valid.Error.Message);
        var save=GameSaveManager.GetNowSave();var role=save.roleTable[actor];string key="Aura.Career.OriginGrant/"+claim.Key;
        string stamp=role.SpecialVarMap[key];var values=RankCaps(role);string seal=OriginSeal(save,claim,stamp,JObject.Parse(stamp.Substring(5))["applied"]!.ToObject<int[]>()!);
        save.GameVars[key]=seal;
        NativeAdventureSave.Write(save);var disk=WalletNative.ReadAdventure(save).Data;
        var diskRole=disk["roleTable"]?[actor];
        if((string?)disk["GameVars"]?[key]!=seal||(string?)diskRole?["Id"]!=actor||(string?)diskRole?["SpecialVarMap"]?[key]!=stamp||
            diskRole?["blessingConfigs"] is not JArray blessings||!blessings.Any(b=>(string?)b["Vars"]?["InstanceID"]==claim.Item&&(string?)b["Vars"]?["Id"]==claim.Definition)||
            !new[]{(int?)diskRole["MainVarUpperBound"],(int?)diskRole["SecondaryVarUpperBound"],(int?)diskRole["OtherVarUpperBound"]}.SequenceEqual(values.Select(n=>(int?)n)))
            throw new InvalidOperationException("The original saved adventure does not confirm its blessing.");
        return claim.Key;
    }
    private void ConfigureOriginEvidence()
    {
        var result=commands.RegisterNetworkAction<OriginClaim>(new NetworkActionSpec("ConfirmEquipmentOrigin",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
            "Career.OriginalBlessing.v1","Career.PersistOrigin.v1","Career.OriginDiskReceipt.v1"),c=>ValidateOrigin(c.Scope,c.Payload,c.Player.Id),(stage,c)=>{
            var step=transactions.StageNativeStep(system,stage,"equipment/origin/"+c.Payload.Key,()=>ValidateOrigin(c.Scope,c.Payload,c.Player.Id),
                ()=>PersistOrigin(c.Scope,c.Payload,c.Player.Id));
            return step.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Key):Result<string>.Failure(step.Error);
        });
        if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
    }
    private void TickOrigins()
    {
        foreach(var p in personalOrigins.ToArray())
        {
            var local=p.Value;var claim=local.Claim;var room=network.CurrentMembership;
            if(!ReferenceEquals(local.Role,RoleTable.Instance)||claim.Player!=scopes.LocalPlayer.Id||
                claim.Room!=room.RoomId||claim.Members!=room.Generation){personalOrigins.Remove(p.Key);continue;}
            if(local.Retry>UnityEngine.Time.realtimeSinceStartup)continue;local.Retry=UnityEngine.Time.realtimeSinceStartup+1;
            var scope=scopes.OfKind(ScopeKind.Adventure).LastOrDefault();if(scope.Kind!=ScopeKind.Adventure)continue;
            if(local.Adventure.HasValue&&!local.Adventure.Value.Equals(scope)){personalOrigins.Remove(p.Key);continue;}local.Adventure=scope;
            try
            {
                if(IsFieldAuthority){PersistOrigin(scope,claim,claim.Player);personalOrigins.Remove(p.Key);}
                else if(local.Ticket!=null)
                {
                    var ticket=commands.GetNetworkResult(local.Ticket);
                    if(ticket.IsSuccess&&ticket.Value.Status==OperationStatus.Committed){personalOrigins.Remove(p.Key);continue;}
                    if(ticket.IsSuccess&&ticket.Value.Status!=OperationStatus.Accepted)local.Ticket=null;
                }
                else
                {
                    var intent="equipment-cap/"+claim.Key+"/"+Guid.NewGuid().ToString("N");
                    var job=commands.SubmitNetworkAction(new NetworkActionRequest<OriginClaim>(system.Provider.Value+"/ConfirmEquipmentOrigin",1,scope,intent,claim));
                    if(job.IsSuccess)local.Ticket=job.Value;
                }
            }
            catch(Exception error){RankWarn(scope,"equipment origin "+claim.Key+" "+error.GetBaseException().Message);}
        }
    }
}
