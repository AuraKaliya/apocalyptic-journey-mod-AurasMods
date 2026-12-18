using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        private void AttachOrdinary(INetworkActionApi channel)
        {
            Result<Unit> Check(NetworkActionContext<OrdinaryPacket> c)
            {
                if(c.Payload==null||c.IntentId!=c.Payload.Intent||transport?.CurrentMembership.Members.Contains(c.Player.Id)!=true)
                    return No(CoreErrorCode.NotAuthorized,"提交者与原房间连接不一致。");
                if(c.Payload.Source is {} source&&!c.SubmittedBy(source.Provider,source.Module))
                    return No(CoreErrorCode.NotAuthorized,"开局来源与提交会话不一致。");
                return VerifyOrdinary(c.Scope,c.Player.Id,c.Payload);
            }
            var registered=channel.RegisterNetworkAction<OrdinaryPacket>(new NetworkActionSpec(OrdinaryCommand,1,ScopeKind.Lobby,
                NetworkInitiator.RoomMember,"OwnOrdinaryRole.v1","FreezeOrdinaryOpening.v1"),Check,(tx,c)=>
            {
                var step=operations.StageNativeStep(netOwner!,tx,"ordinary-start/"+c.Player.Id,()=>Check(c),()=>AcceptOrdinary(c.Scope,c.Player.Id,c.Payload));
                return step.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Intent):Result<string>.Failure(step.Error);
            });
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        }
        private void ProjectOrdinary(ScopeRef scope,string player,Dictionary<string,string> rows)
        {
            if(!OrdinaryLobby(scope))return;
            var order=OrdinaryFor(player);
            string encoded=order==null?"":Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(order)));
            int count=(encoded.Length+1799)/1800;
            rows["ordinary.meta"]=new JArray(Save,player,transport!.CurrentMembership.Generation,EditableOrdinary(player),count,order?.Digest??"",native?.OrdinaryRestored(player)==true,NativeModes.ConfirmedWorld).ToString(Formatting.None);
            for(int i=0;i<count;i++)rows["ordinary.part."+i]=encoded.Substring(i*1800,Math.Min(1800,encoded.Length-i*1800));
        }
        private void ReceiveOrdinary(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            if(!IsRemote||scope.Kind!=ScopeKind.Lobby||transport==null)return;
            var room=transport.CurrentMembership;string subject=room.RoomId+"/"+room.Generation+"/"+Save;
            if(subject!=ordinaryRoom){ordinaryParts.Clear();ordinaryReplica=null;ordinaryReplicaEditable=false;replicaWorld=null;ordinaryRoleRestored=false;ordinaryRoom=subject;}
            if(!delta.Keys.Any(k=>k.StartsWith("ordinary.",StringComparison.Ordinal)))return;
            foreach(var pair in delta.Where(p=>p.Key.StartsWith("ordinary.",StringComparison.Ordinal)))
                if(pair.Value==null)ordinaryParts.Remove(pair.Key);else ordinaryParts[pair.Key]=pair.Value;
            ordinaryReplica=null;ordinaryReplicaEditable=false;replicaWorld=null;ordinaryRoleRestored=false;
            if(!ordinaryParts.TryGetValue("ordinary.meta",out var raw))return;
            var meta=JArray.Parse(raw);if(meta.Count<6||meta.Count>8||(string?)meta[0]!=Save||(string?)meta[1]!=host.LocalPlayer.Id||(long?)meta[2]!=room.Generation)return;
            int count=(int)meta[4]!;if(count<0||count>110)return;
            if(count!=0)
            {
                var chunks=new StringBuilder();
                for(int i=0;i<count;i++){if(!ordinaryParts.TryGetValue("ordinary.part."+i,out var part))return;chunks.Append(part);}
                var order=JsonConvert.DeserializeObject<OrdinaryOrder>(Encoding.UTF8.GetString(Convert.FromBase64String(chunks.ToString())));
                if(order?.Valid(Save,host.LocalPlayer.Id)!=true||order!.Digest!=(string?)meta[5])return;
                ordinaryReplica=order;
            }
            ordinaryReplicaEditable=(bool)meta[3]!;ordinaryRoleRestored=meta.Count>=7&&(bool?)meta[6]==true;replicaWorld=meta.Count==8?(bool?)meta[7]:null;NotifyOrdinary();
        }
        internal bool OrdinaryReady(out string reason)
        {
            reason="";if(!ordinaryPending.HasValue)return true;var pending=ordinaryPending.Value;
            if(!scopes.IsLive(pending.Scope)){ordinaryPending=null;return true;}
            var result=pending.Channel.GetNetworkResult(pending.Ticket);
            if(!result.IsSuccess){reason=result.Error.Message;return false;}
            if(result.Value.Status==OperationStatus.Committed&&ordinaryReplica?.Intent==pending.Intent){ordinaryPending=null;return true;}
            if(result.IsSuccess&&result.Value.Status!=OperationStatus.Accepted&&result.Value.Status!=OperationStatus.Committed)
            {attempts.Finish(pending.Automatic,result.Value.Status);ordinaryPending=null;reason=result.Value.Error?.Message??"房主拒绝了普通开局选择。";return false;}
            reason="正在等待房主确认本人的开局选择。";return false;
        }
        private void ClearOrdinaryRoom()
        {Loadout.Discard();randomOption?.Reset();skipOpening=null;attempts.Clear();ordinaryReceipts.Clear();ordinaryParts.Clear();ordinaryRoom="";ordinaryReplica=null;ordinaryReplicaEditable=false;replicaWorld=null;ordinaryPending=null;ordinaryRoleRestored=false;}
        internal bool OrdinaryMode(ModePlan p)=>p.Provider=="Game"&&!p.IsExternal&&p.ModeId=="Normal";
        internal bool OwnsOrdinary(ModePlan p,string player)=>OrdinaryMode(p)&&OrdinaryFor(player)!=null;
        private ModePlan WithOrdinaryOrder(ModePlan plan,OwnerRef player)
        {
            if(!OwnsOrdinary(plan,player.Id))return plan;
            var order=OrdinaryFor(player.Id)!;var fields=new List<StartField>();
            void Add(StartSlot slot,IEnumerable<string>? definitions)
            {
                if(definitions==null)return;
                fields.Add(new StartField(slot,new[]{new StartOption("accepted",definitions)},playerMayChoose:false,defaultOption:"accepted"));
            }
            Add(StartSlot.Career,order.Career==null?null:new[]{order.Career});
            Add(StartSlot.Familiar,order.Familiar==null?null:new[]{order.Familiar});Add(StartSlot.Deck,order.Deck);Add(StartSlot.Relics,order.Relics);
            return new ModePlan(plan.ModeId,plan.Provider,new ModeSpec(plan.Spec.LocalId,plan.Spec.Title,plan.Spec.BaseMode,plan.Spec.Sections,fields),new Revision(order.Revision));
        }
    }
}
