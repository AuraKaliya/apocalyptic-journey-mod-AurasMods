using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Data.Save;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        private readonly Dictionary<string,string> openingParts=new Dictionary<string,string>(StringComparer.Ordinal);
        private ScopeRef? openingPartScope;
        private bool requestedCollect;
        private bool groupReady,replicaEntitled;
        private string? groupOrder;
        private string lastRoomState="";
        private long groupGeneration=-1;
        private readonly Dictionary<string,string> provenOpenings=new Dictionary<string,string>(StringComparer.Ordinal);
        private void AttachOpening(NetworkActionService network,INetworkActionApi channel)
        {
            openingActions=channel;
            var posted=channel.RegisterNetworkAction<OpeningDraft>(new NetworkActionSpec(OpeningCommand,1,ScopeKind.Adventure,
                NetworkInitiator.RoomMember,"ValidateOpening.1","WriteOpening.1"),c=>ValidateOpening(c.Scope,c.Player.Id,c.Payload,out _),(tx,c)=>
            {
                var staged=operations.StageMemory(netOwner!,tx,"mode/opening/"+c.Player.Id,()=>ValidateOpening(c.Scope,c.Player.Id,c.Payload,out _),()=>{
                    var check=ValidateOpening(c.Scope,c.Player.Id,c.Payload,out var order);
                    if(!check.IsSuccess)throw new InvalidOperationException(check.Error.Message);
                    if(order!=null)AcceptOpening(order);
                });
                return staged.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Intent):Result<string>.Failure(staged.Error);
            });
            if(!posted.IsSuccess)throw new InvalidOperationException(posted.Error.Message);
            Result<Unit> MatchProof(NetworkActionContext<OpeningProof> c)
            {
                var p=OpeningMode(c.Scope);
                if(p==null||c.Payload==null||c.Payload.Mode!=p.ModeId||Save!=c.Payload.Save||
                    !network.CurrentMembership.Members.Contains(c.Player.Id))return No(CoreErrorCode.ScopeClosed,"原玩家或冒险已离开。");
                var row=OriginalOrder(p.ModeId,c.Player.Id);
                if(c.Payload.Signature.Length==0&&row==null)return Ok();
                return row!=null&&row.Signature==c.Payload.Signature&&c.Payload.Actual?.Length==64?Ok():No(CoreErrorCode.Conflict,"该玩家没有对应的整备原单和实际角色摘要。");
            }
            var confirmed=channel.RegisterNetworkAction<OpeningProof>(new NetworkActionSpec(ConfirmCommand,1,ScopeKind.Adventure,
                NetworkInitiator.RoomMember,"MatchOpening.1","ReadNativeRole.1"),MatchProof,(tx,c)=>
            {
                var staged=operations.StageMemory(netOwner!,tx,"mode/opening-observed/"+c.Player.Id,()=>MatchProof(c),()=>{
                    if(c.Payload.Signature.Length>0&&OriginalOrder(c.Payload.Mode,c.Player.Id)?.Committed==false)provenOpenings[c.Payload.Signature]=c.Payload.Actual;
                    requestedCollect=true;
                });
                return staged.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Signature):Result<string>.Failure(staged.Error);
            });
            if(!confirmed.IsSuccess)throw new InvalidOperationException(confirmed.Error.Message);
            AttachOpeningStory(channel);
            openingProjection=network.RegisterMemberProjection("Adventure.Opening.v1",ProjectOpening,ReceiveOpening);
            network.Ticked+=PollOpening;
        }
        private IReadOnlyDictionary<string,string> ProjectOpening(ScopeRef scope,string player)
        {
            var data=new Dictionary<string,string>(StringComparer.Ordinal);var plan=OpeningMode(scope);
            if(plan==null||string.IsNullOrEmpty(Save))return data;
            try
            {
                bool ready=PreparationReady(true,out _);
                ProjectOpeningStory(plan,scope,player,data);
                var memberRole=HostRole(player);
                var order=OriginalOrder(plan.ModeId,player);
                data["group"]=new JArray(Save,plan.ModeId,player,transport!.CurrentMembership.Generation,ready,memberRole!=null&&NeedsOpening(plan,memberRole),order?.Signature??"").ToString();
                if(order==null)return data;
                string payload=Convert.ToBase64String(Encoding.UTF8.GetBytes(OpeningOrder.Encode(order)));
                int count=(payload.Length+3999)/4000;
                data["header"]=new JArray(Save,plan.ModeId,player,count,AtomicFileStore.Key(payload)).ToString();
                for(int i=0;i<count;i++)data["part/"+i]=payload.Substring(i*4000,Math.Min(4000,payload.Length-i*4000));
            }
            catch(Exception e){ReportOpening(e.GetBaseException().Message);}
            return data;
        }
        private void ReceiveOpening(ScopeRef scope,IReadOnlyDictionary<string,string?> fields)
        {
            if(!IsRemote||scope.Kind!=ScopeKind.Adventure||!scope.Equals(ActiveScope)||!scopes.IsLive(scope)||!host.HasLocalPlayer)return;
            if(!openingPartScope.Equals(scope)){openingParts.Clear();openingReplica=null;openingPartScope=scope;}
            foreach(var field in fields){if(field.Value==null)openingParts.Remove(field.Key);else openingParts[field.Key]=field.Value;}
            openingReplica=null;groupReady=false;replicaEntitled=false;groupGeneration=-1;groupOrder=null;
            ReceiveOpeningStory(scope);
            if(openingParts.TryGetValue("group",out var group))
            {
                var g=JArray.Parse(group);
                if(g.Count==7&&(string?)g[0]==Save&&(string?)g[1]==OpeningMode(scope)?.ModeId&&(string?)g[2]==host.LocalPlayer.Id&&g[6]?.Type==JTokenType.String)
                {groupReady=(bool)g[4]!;replicaEntitled=(bool)g[5]!;groupGeneration=(long)g[3]!;groupOrder=(string?)g[6];}
            }
            if(!openingParts.TryGetValue("header",out var header))return;
            var h=JArray.Parse(header);
            if(h.Count!=5||(string?)h[2]!=host.LocalPlayer.Id||h[3]?.Type!=JTokenType.Integer)return;
            int count=(int)h[3]!;if(count<1||count>256)return;
            var text=new StringBuilder();
            for(int i=0;i<count;i++){if(!openingParts.TryGetValue("part/"+i,out var part))return;text.Append(part);}
            string payload=text.ToString();
            if(AtomicFileStore.Key(payload)!=(string?)h[4])return;
            openingReplica=OpeningOrder.Decode(AtomicFileStore.ReadUtf8(Convert.FromBase64String(payload)),(string)h[0]!, (string)h[1]!,host.LocalPlayer.Id);
            draftTicket=null;lastOpeningError="";
        }
        private void ReportOpening(string message)
        {
            lastOpeningError=message;
            if(lastOpeningMessage==message)return;
            lastOpeningMessage=message;Diag.For(Log, "mode.opening-pending")?.Write(("scope", ActiveScope.InstanceId), ("reason", message));
        }
        private void PollOpening()
        {
            if(DateTime.UtcNow<nextOpeningPoll)return;
            nextOpeningPoll=DateTime.UtcNow.AddMilliseconds(500);
            try
            {
                var scope=ActiveScope;var plan=OpeningMode(scope);
                pendingMap=null;
                if(plan==null||!host.HasLocalPlayer||string.IsNullOrEmpty(Save)||!FirstMap)return;
                var role=RoleTable.Instance;if(role==null||role.Id!=host.LocalPlayer.Id||!role.IsStarted)return;
                if(draftTicket!=null&&draftScope==Save&&openingActions!=null)
                {
                    var result=openingActions.GetNetworkResult(draftTicket);
                    if(result.IsSuccess&&result.Value.Status!=OperationStatus.Accepted)
                    {
                        draftTicket=null;
                        if(result.Value.Status!=OperationStatus.Committed)
                        {
                            ReportOpening(result.Value.Error?.Message??"主机拒绝了这次整备。");
                            if(result.Value.Error?.Code==CoreErrorCode.StaleRevision)NotifyReady(scope,plan.ModeId,"","");
                        }
                    }
                }
                var local=OriginalOrder(plan.ModeId,role.Id);
                if(LocalPreparationPending(scope))pendingMap=scope;
                if(local==null&&NeedsOpening(plan,role))openingPanel?.Offer(scope,Save,role.Id);
                openingPanel?.Notice(Save+"/"+role.Id+"/"+local?.Signature+"/"+local?.Committed+"/"+lastOpeningError);
                if(local!=null)
                {
                    bool stamped=role.SpecialVarMap.TryGetValue(OpeningNativeRole.Applied,out string actual)&&actual==local.Signature;
                    if(!stamped&&local.Committed)
                        ReportOpening("本机等待原生读档或重新入局恢复房主已封存的角色。");
                    else if(!stamped)
                    {
                        var applied=local.HasSources(OpeningSource)?OpeningNativeRole.Apply(role,local):
                            No(CoreErrorCode.SourceUnavailable,"原单中的牌、祝福或脚本来源已换版，等待对应原件。");
                        if(!applied.IsSuccess)ReportOpening(applied.Error.Message);
                        else {stamped=true;lastOpeningError="";lastOpeningMessage="";}
                    }
                    if(stamped)OpeningNativeRole.Stamp(role,local);
                    if(stamped&&!local.Committed)
                    {
                        var verified=OpeningNativeRole.Verify(role,local);
                        if(verified.IsSuccess)
                        {
                            string actualHash=OpeningNativeRole.Actual(role,local);
                            if(host.IsAuthority)provenOpenings[local.Signature]=actualHash;
                            else NotifyReady(scope,local.Mode,local.Signature,actualHash);
                        }
                    }
                }
                PollOpeningStory(scope,plan);
                if(!host.IsAuthority)return;
                foreach(var member in Members())
                {
                    var order=OriginalOrder(plan.ModeId,member);
                    var observed=HostRole(member);
                    if(order==null){if(member!=role.Id&&observed?.IsStarted!=true)requestedCollect=true;continue;}
                    if(order.Committed||observed==null||!provenOpenings.TryGetValue(order.Signature,out var proof))continue;
                    if(!observed.SpecialVarMap.TryGetValue(OpeningNativeRole.Applied,out var stamp)||stamp!=order.Signature)continue;
                    var verified=OpeningNativeRole.Verify(observed,order);
                    if(!verified.IsSuccess){ReportOpening(verified.Error.Message);continue;}
                    if(OpeningNativeRole.Actual(observed,order)!=proof){requestedCollect=true;continue;}
                    order.Committed=true;order.Actual=proof;SaveOrder(order,observed);provenOpenings.Remove(order.Signature);
                    Diag.For(Log, "mode.opening-committed")?.Write(("mode", plan.ModeId), ("player", member), ("intent", order.Intent));
                    lastOpeningError="";lastOpeningMessage="";transport?.ProjectionsChanged();
                }
                string roomState=Save+"/"+transport?.CurrentMembership.Generation+"/"+PreparationReady(true,out _)+"/"+StoryGroupReady(plan);
                if(roomState!=lastRoomState){lastRoomState=roomState;transport?.ProjectionsChanged();}
                var server=GameServer.Instance;
                if(requestedCollect&&server!=null&&server.IsRoleTableSynced&&DateTime.UtcNow>=nextNativeCollect)
                {
                    requestedCollect=false;nextNativeCollect=DateTime.UtcNow.AddSeconds(2);
                    server.CollectRoleTables(()=>{});
                }
            }
            catch(Exception e){ReportOpening(e.GetBaseException().Message);}
        }
        private string[] Members()
        {
            if(!host.IsAuthority)return transport?.CurrentMembership.Members.ToArray()??Array.Empty<string>();
            var players=GameServer.Instance?.LobbyInfo?.AddedPlayers;
            if(players==null||players.Count==0)return Array.Empty<string>();
            var ids=players.Select(p=>p.Id).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            if(ids.Any(string.IsNullOrEmpty)||ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)return Array.Empty<string>();
            var room=transport?.CurrentMembership;
            if(room?.Connected==true&&room.IsHost&&ids.SequenceEqual(room.Members.OrderBy(id=>id,StringComparer.Ordinal)))return ids;
            // The native solo room can start before the loopback handshake. Never collapse an actual multiplayer room to its host.
            if(ids.Length==1&&host.HasLocalPlayer&&ids[0]==host.LocalPlayer.Id&&Mirror.NetworkServer.connections.Count<=1)return ids;
            return Array.Empty<string>();
        }
        private void NotifyReady(ScopeRef scope,string mode,string signature,string actual)
        {
            if(openingActions==null||DateTime.UtcNow<nextNativeCollect)return;
            if(confirmationTicket!=null)
            {
                var result=openingActions.GetNetworkResult(confirmationTicket);
                if(result.IsSuccess&&result.Value.Status==OperationStatus.Accepted)return;
                confirmationTicket=null;
            }
            nextNativeCollect=DateTime.UtcNow.AddSeconds(3);
            var reply=openingActions.SubmitNetworkAction(new NetworkActionRequest<OpeningProof>("Core/"+ConfirmCommand,1,scope,
                "opening-observed/"+Guid.NewGuid().ToString("N"),new OpeningProof{Save=Save,Mode=mode,Signature=signature,Actual=actual}));
            if(reply.IsSuccess)confirmationTicket=reply.Value;
        }
        internal bool CanTravelOpening(bool all,out string reason)
        {
            if (!PreparationReady(all,out reason)) return false;
            var plan=OpeningMode(ActiveScope);
            if (!FirstMap || plan?.Spec.Preparation?.Story==null || StoryGroupReady(plan)) return true;
            reason="正在等待在场玩家完成整备后的剧情。";
            return false;
        }
        internal bool PreparationReady(bool all,out string reason)
        {
            reason="";
            try
            {
                var plan=OpeningMode(ActiveScope);if(plan==null||!FirstMap)return true;
                if(all&&IsRemote)
                {
                    if(!groupReady||transport!.CurrentMembership.Generation!=groupGeneration||groupOrder==null)
                    {reason="等待房主核对本房间全体在场玩家的开局整备。";return false;}
                    var local=RoleTable.Instance;
                    if(local!=null&&local.IsStarted&&host.HasLocalPlayer&&local.Id==host.LocalPlayer.Id)
                    {
                        var original=OriginalOrder(plan.ModeId,local.Id);
                        if(groupOrder.Length==0&&original==null&&!NeedsOpening(plan,local)||
                            original?.Committed==true&&groupOrder==original.Signature&&OpeningNativeRole.CurrentReceipt(local,original))return true;
                    }
                    reason="正核对本人的原生角色、整备原单与房主的就绪结果。";return false;
                }
                var members=all&&host.IsAuthority?Members():new[]{host.HasLocalPlayer?host.LocalPlayer.Id:""};
                if(!members.Any()){reason="正在核对原生房间的在场成员与联机连接。";return false;}
                foreach(var member in members)
                {
                    var role=host.IsAuthority?HostRole(member):RoleTable.Instance;
                    var order=OriginalOrder(plan.ModeId,member);
                    if(role!=null&&role.IsStarted&&(order?.Committed==true&&OpeningNativeRole.CurrentReceipt(role,order)||
                        order==null&&!NeedsOpening(plan,role)))continue;
                    reason=member+" 的开局整备尚未完成。"+(lastOpeningError.Length>0?" "+lastOpeningError:"");return false;
                }
                return true;
            }
            catch(Exception e){reason=e.GetBaseException().Message;return false;}
        }
        internal void StampOutgoingOpening(RoleTable role)
        {
            if(role==null||!ReferenceEquals(role,RoleTable.Instance)||!host.HasLocalPlayer||role.Id!=host.LocalPlayer.Id||!FirstMap)return;
            var mode=OpeningMode(ActiveScope);
            if(mode!=null&&OriginalOrder(mode.ModeId,role.Id) is OpeningOrder order)OpeningNativeRole.Stamp(role,order);
        }
        internal OpeningNativeRole.NativeBlessing? BeginOpeningMilestone(ScriptExecutor executor,string script)
        {
            if(script!="OwnScript"||!host.HasLocalPlayer||!FirstMap)return null;
            var mode=OpeningMode(ActiveScope);var role=RoleTable.Instance;
            if(mode==null||role==null||role.Id!=host.LocalPlayer.Id||OriginalOrder(mode.ModeId,role.Id) is not OpeningOrder order||order.Committed)return null;
            return OpeningNativeRole.BeginMilestone(role,order,executor,script);
        }
        internal void CompleteOpeningMilestone(OpeningNativeRole.NativeBlessing receipt)
        {
            var mode=OpeningMode(ActiveScope);
            if(mode!=null&&host.HasLocalPlayer&&receipt.Role.Id==host.LocalPlayer.Id&&receipt.Order.Save==Save&&
                OriginalOrder(mode.ModeId,receipt.Role.Id) is OpeningOrder live&&!live.Committed&&live.Signature==receipt.Order.Signature)
                OpeningNativeRole.EndMilestone(receipt);
        }
        internal RoleTable PreserveOpening(RoleTable incoming)
        {
            var plan=OpeningMode(ActiveScope);
            if(plan==null||!host.IsAuthority||!FirstMap||incoming==null||string.IsNullOrEmpty(incoming.Id))return incoming!;
            var order=OriginalOrder(plan.ModeId,incoming.Id);
            if(order?.Committed!=true)return incoming;
            var savedRoles=GameSaveManager.GetNowSave()?.roleTable;
            if(savedRoles==null||!savedRoles.TryGetValue(incoming.Id,out var saved)||!OpeningNativeRole.HasSeal(saved,order))
                throw new InvalidOperationException("主机缺少已封存的原始整备角色。");
            if(!OpeningNativeRole.CurrentReceipt(incoming,order))return saved;
            long from=OpeningNativeRole.ReadStamp(incoming,order,out var incomingHash);
            long held=OpeningNativeRole.ReadStamp(saved,order,out var savedHash);
            if(from<held||from==held&&incomingHash!=savedHash)return saved;
            return incoming;
        }
        private void ClearOpening()
        {
            ClearOpeningStory();
            pendingMap=null;openingPanel?.Close();openingReplica=null;openingPartScope=null;openingParts.Clear();draftTicket=null;confirmationTicket=null;
            pendingOpeningRoles.Clear();lastRoomState="";groupReady=false;replicaEntitled=false;groupGeneration=-1;groupOrder=null;provenOpenings.Clear();draftScope="";requestedCollect=false;lastOpeningError="";lastOpeningMessage="";nextNativeCollect=DateTime.MinValue;
        }
        private void CloseOpening()
        {
            if(transport!=null)transport.Ticked-=PollOpening;
            openingProjection?.Dispose();openingProjection=null;openingActions=null;ClearOpening();
        }
    }
}
