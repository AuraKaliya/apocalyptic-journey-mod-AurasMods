using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Companions
{
    internal sealed partial class FamiliarSelectionService
    {
        private sealed class Witness
        {
            public string Room="",Player="",Partner="",Bless="",Token="";
            public long Generation;
        }
        private readonly Dictionary<(string Room,long Generation,string Player),Witness> witnesses=new Dictionary<(string,long,string),Witness>();
        private readonly HashSet<string> warnings=new HashSet<string>(StringComparer.Ordinal);
        private NetworkTicket? ticket;
        private string lastRoom="",lastToken="";
        private long lastGeneration;
        private double next;
        internal Func<string,string?>? ConfirmedModeChoice;
        private void ConfigureAdmissions(OperationCoordinator operations)
        {
            Result<Unit> Check(NetworkActionContext<Witness> c)
            {
                var w=c.Payload;var room=network.CurrentMembership;
                if(!scopes.IsLive(c.Scope)||!Mirror.NetworkServer.active||!room.Connected||!room.IsHost||w==null||
                    c.Scope.Kind!=ScopeKind.Adventure||w.Room!=room.RoomId||w.Generation!=room.Generation||w.Player!=c.Player.Id||
                    !room.Members.Contains(c.Player.Id)||!Guid.TryParseExact(w.Token,"N",out _)||c.IntentId!="familiar/"+w.Token||
                    !FromTable(w.Partner,out var bless)||bless!=w.Bless)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The original preparation and member must agree.");
                var save=GameSaveManager.GetNowSave();
                var settled=save?.roleTable!=null&&save.roleTable.TryGetValue(w.Player,out var role)&&role?.Id==w.Player?Stored(save,w.Player):null;
                if(settled!=null)return settled.Partner==w.Partner&&settled.Bless==w.Bless?Result<Unit>.Success(Unit.Value):
                    Result<Unit>.Failure(CoreErrorCode.Conflict,"The adventure already has another original familiar.");
                return Result<Unit>.Success(Unit.Value);
            }
            var registered=commands.RegisterNetworkAction<Witness>(new NetworkActionSpec("IdentifyFamiliar",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
                "Familiar.AuthenticatedPreparation.v1","Familiar.RetainProof.v1","Familiar.ConfirmedOrWaiting.v1"),Check,(stage,c)=>
            {
                var original=c.Payload;
                var stored=operations.StageMemory(host,stage,"familiar/witness/"+original.Token,()=>Check(c),()=>
                {
                    witnesses[(original.Room,original.Generation,original.Player)]=original;
                },()=>ReconcileRole(original.Player));
                return stored.IsSuccess?NetworkCommandWire.TextReceipt(original.Token):Result<string>.Failure(stored.Error);
            });
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        }
        private void ReconcileRole(string player)
        {
            var save=GameSaveManager.GetNowSave();
            if(save?.roleTable==null||!save.roleTable.TryGetValue(player,out var role)||role?.Id!=player)return;
            try{Freeze(save,role,false);}
            catch(Exception e){Report(player,e.GetBaseException().Message);}
        }
        private void Report(string player,string reason)
        {
            if(warnings.Add(player+"/"+reason))Diag.For(log, "familiar.choice-unavailable")?.Write(("player", player), ("reason", reason));
        }
        private void Reconcile()
        {
            var room=network.CurrentMembership;
            if(room.RoomId!=lastRoom||room.Generation!=lastGeneration)
            {
                foreach(var key in witnesses.Keys.Where(k=>k.Room!=room.RoomId||k.Generation!=room.Generation).ToArray())witnesses.Remove(key);
                ticket=null;lastToken="";lastRoom=room.RoomId;lastGeneration=room.Generation;next=0;
            }
            if(UnityEngine.Time.realtimeSinceStartup<next)return;
            next=UnityEngine.Time.realtimeSinceStartup+.5;
            var adventures=scopes.OfKind(ScopeKind.Adventure);if(adventures.Count!=1)return;
            if(Mirror.NetworkServer.active)
            {
                foreach(var member in (GameSaveManager.GetNowSave()?.roleTable?.Keys.ToArray()??Array.Empty<string>()))ReconcileRole(member);
                return;
            }
            var role=RoleTable.Instance;
            if(!room.Connected||room.IsHost||role?.SpecialVarMap==null||room.LocalMember!=role.Id)return;
            if(received.TryGetValue(adventures[0],out var seen)&&seen.Room==room.RoomId&&seen.Generation==room.Generation&&seen.Choice.Player==role.Id)
            {ReconcileLocal(adventures[0],seen);return;}
            if(!role.SpecialVarMap.TryGetValue(Pending,out var raw))return;
            try
            {
                var s=JsonConvert.DeserializeObject<Selection>(raw);
                if(s==null||s.Player!=role.Id||!Guid.TryParseExact(s.Token,"N",out _)||!FromTable(s.Partner,out var b)||b!=s.Bless||!HasNativeBless(role,b))return;
                if(s.Token!=lastToken){ticket=null;lastToken=s.Token;}
                if(ticket!=null)
                {
                    var result=commands.GetNetworkResult(ticket);
                    if(result.IsSuccess&&result.Value.Status==OperationStatus.Accepted)return;
                    if(result.IsSuccess&&result.Value.Status==OperationStatus.Committed)return;
                    if(result.IsSuccess){Report(s.Player,result.Value.Error?.Message??result.Value.Status.ToString());return;}
                }
                var w=new Witness{Room=room.RoomId,Generation=room.Generation,Player=role.Id,Partner=s.Partner,Bless=s.Bless,Token=s.Token};
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<Witness>(host.Provider.Value+"/IdentifyFamiliar",1,adventures[0],"familiar/"+s.Token,w));
                if(sent.IsSuccess)ticket=sent.Value;
            }
            catch(Exception e){Report(role.Id,e.GetBaseException().Message);}
        }
    }
}
