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
        private const string OpeningChannel="Adventure.Opening.v1";
        private long nextOpeningQuery;
        internal bool CanQueryOpening=>OpeningNow>=nextOpeningQuery;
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
            openingProjection=network.RegisterMemberProjection(OpeningChannel,ProjectOpening,
                (scope,fields)=>ReceiveOpening(scope,fields,false),replace:(scope,fields)=>ReceiveOpening(scope,fields,true));
            network.Ticked+=PollOpening;
        }
        private IReadOnlyDictionary<string,string> ProjectOpening(ScopeRef scope,string player)
        {
            var data=new Dictionary<string,string>(StringComparer.Ordinal);var plan=StoryPlan(scope);
            if(string.IsNullOrEmpty(Save))return data;
            if(plan==null)
            {
                if(scope.Equals(ActiveScope)&&scopes.IsLive(scope)&&!Leaving&&host.IsAuthority&&Members().Contains(player))
                    ProjectCompletedCue(player,data);
                return data;
            }
            try
            {
                bool ready=PreparationReady(true,out _);
                if(plan.Spec.Preparation==null){ProjectOpeningStory(plan,scope,player,data);return data;}
                var memberRole=HostRole(player);
                var order=OriginalOrder(plan.ModeId,player);
                data["group"]=new JArray(Save,plan.ModeId,player,transport!.CurrentMembership.Generation,ready,memberRole!=null&&NeedsOpening(plan,memberRole),order?.Signature??"").ToString();
                if(order!=null)
                {
                    string payload=Convert.ToBase64String(Encoding.UTF8.GetBytes(OpeningOrder.Encode(order)));
                    int count=(payload.Length+3999)/4000;
                    data["header"]=new JArray(Save,plan.ModeId,player,count,AtomicFileStore.Key(payload)).ToString();
                    for(int i=0;i<count;i++)data["part/"+i]=payload.Substring(i*4000,Math.Min(4000,payload.Length-i*4000));
                }
                if(ready)ProjectOpeningStory(plan,scope,player,data);
            }
            catch(Exception e){ReportOpening(e.GetBaseException().Message);}
            return data;
        }
        private void ReceiveOpening(ScopeRef scope,IReadOnlyDictionary<string,string?> fields,bool replace)
        {
            if(!IsRemote||scope.Kind!=ScopeKind.Adventure||!scope.Equals(ActiveScope)||!scopes.IsLive(scope)||!host.HasLocalPlayer)return;
            if(!openingPartScope.Equals(scope)){openingParts.Clear();openingReplica=null;openingPartScope=scope;}
            if(replace)openingParts.Clear();
            foreach(var field in fields){if(field.Value==null)openingParts.Remove(field.Key);else openingParts[field.Key]=field.Value;}
            // A partial retransmission cannot revoke a previously verified order.
            groupReady=false;replicaEntitled=false;groupGeneration=-1;groupOrder=null;
            ReceiveOpeningStory(scope);
            if(openingParts.TryGetValue("group",out var group))
            {
                var g=JArray.Parse(group);
                if(g.Count==7&&(string?)g[0]==Save&&(string?)g[1]==OpeningMode(scope)?.ModeId&&(string?)g[2]==host.LocalPlayer.Id&&g[6]?.Type==JTokenType.String)
                {groupReady=(bool)g[4]!;replicaEntitled=(bool)g[5]!;groupGeneration=(long)g[3]!;groupOrder=(string?)g[6];}
            }
            if(groupGeneration!=transport?.CurrentMembership.Generation||OpeningIdentity(scope) is not string mode)return;
            var original=ReadProjectedOrder(openingParts,Save,mode,host.LocalPlayer.Id,groupOrder);
            if(original==null)return;
            openingReplica=original;
            draftTicket=null;lastOpeningError="";
        }
        internal static OpeningOrder? ReadProjectedOrder(IReadOnlyDictionary<string,string> parts,
            string save,string mode,string player,string? signature)
        {
            if(string.IsNullOrEmpty(signature)||!parts.TryGetValue("header",out var header))return null;
            var h=JArray.Parse(header);
            if(h.Count!=5||(string?)h[0]!=save||(string?)h[1]!=mode||
                (string?)h[2]!=player||h[3]?.Type!=JTokenType.Integer)return null;
            int count=(int)h[3]!;if(count<1||count>256)return null;
            var text=new StringBuilder();
            for(int i=0;i<count;i++){if(!parts.TryGetValue("part/"+i,out var part))return null;text.Append(part);}
            string payload=text.ToString();
            if(AtomicFileStore.Key(payload)!=(string?)h[4])return null;
            var original=OpeningOrder.Decode(AtomicFileStore.ReadUtf8(Convert.FromBase64String(payload)),save,mode,player);
            return signature==original.Signature?original:null;
        }
        // Committed acknowledges admission. Only the authenticated original can unlock native application.
        internal static CoreError? OpeningRejection(NetworkTicket ticket,bool query,
            Func<NetworkTicket,Result<NetworkActionReceipt>> read,Func<NetworkTicket,Result<NetworkActionReceipt>> refresh)
        {
            var result=query?refresh(ticket):read(ticket);
            return result.IsSuccess&&result.Value.Ticket.Value==ticket.Value&&result.Value.Status==OperationStatus.Rejected?
                result.Value.Error??new CoreError(CoreErrorCode.Conflict,"房主拒绝了这次整备。"):null;
        }
        private void ReadOpeningReceipt(ScopeRef scope,bool query)
        {
            if(!OpeningWaiting||draftTicket==null||openingActions==null)return;
            var rejection=OpeningRejection(draftTicket,query,openingActions.GetNetworkResult,openingActions.RefreshNetworkResult);
            if(rejection==null)return;
            draftTicket=null;
            ReportOpening(rejection.Message);
            if(rejection.Code==CoreErrorCode.StaleRevision&&OpeningIdentity(scope) is string mode)
                NotifyReady(scope,mode,"","");
        }
        internal void QueryOpening(ScopeRef scope)
        {
            if(!CanQueryOpening||!scope.Equals(ActiveScope)||!ShowPreparation(scope))return;
            nextOpeningQuery=OpeningAfter(3);
            if(!IsRemote){foreach(var pending in openingAdmissions.Values)pending.Recheck();requestedCollect=true;return;}
            ReadOpeningReceipt(scope,true);
            if(transport?.RequestProjection(OpeningChannel,scope).IsSuccess!=true)
                ReportOpening("暂时无法向房主查询，原整备已保留。");
        }
        private void ReportOpening(string message)
        {
            lastOpeningError=OpeningNotice(message);
            if(lastOpeningMessage==message)return;
            lastOpeningMessage=message;Diag.For(Log, "mode.opening-pending")?.Write(("scope", ActiveScope.InstanceId), ("reason", message));
        }
        internal static string OpeningNotice(string reason)
        {
            // Native exceptions, file paths and internal definition keys belong in diagnostics.
            if(reason.Contains("blessing_"))return "正在核对本源触发的超凡祝福，请等待角色同步。";
            return reason.Length>0&&reason.Length<=80&&!reason.Any(c=>char.IsControl(c)||c=='_'||c=='\\'||c<128&&char.IsLetter(c))?
                reason:"暂时无法核对本局整备，请稍后重新读取状态。";
        }
        private void PollOpening()
        {
            if(OpeningNow<nextOpeningPoll)return;
            nextOpeningPoll=OpeningNow+System.Diagnostics.Stopwatch.Frequency/2;
            try
            {
                var scope=ActiveScope;
                pendingMap=null;
                native?.RetryBattleRoster();
                native?.CheckChapterExit();
                if(eventCue is {} cue){PollCue(scope,cue);return;}
                var plan=OpeningMode(scope);
                if(plan==null||!host.HasLocalPlayer||string.IsNullOrEmpty(Save)||!FirstMap)return;
                RecoverAdmissions(plan);
                var role=RoleTable.Instance;if(role==null||role.Id!=host.LocalPlayer.Id||!role.IsStarted)return;
                ReadOpeningReceipt(scope,false);
                var local=OriginalOrder(plan.ModeId,role.Id);
                if(LocalPreparationPending(scope))pendingMap=scope;
                if(local==null&&NeedsOpening(plan,role))openingPanel?.Offer(scope,Save,role.Id);
                openingPanel?.Notice(Save+"/"+role.Id+"/"+local?.Signature+"/"+local?.Committed+"/"+OpeningWaiting+"/"+CanQueryOpening+
                    "/"+GameConfigManager.ShouldEnableOnlineCardPack()+"/"+GameConfigManager.Instance?.DataConfigCache?.Count+"/"+lastOpeningError);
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
                    order.Committed=true;order.Actual=proof;CommitOpening(order,observed);provenOpenings.Remove(order.Signature);
                    Diag.For(Log, "mode.opening-committed")?.Write(("mode", plan.ModeId), ("player", member), ("intent", order.Intent));
                    lastOpeningError="";lastOpeningMessage="";transport?.ProjectionsChanged();
                }
                bool ready=PreparationReady(true,out _);
                string roomState=Save+"/"+transport?.CurrentMembership.Generation+"/"+ready+"/"+(ready&&StoryGroupReady(plan));
                if(roomState!=lastRoomState){lastRoomState=roomState;transport?.ProjectionsChanged();}
                var server=GameServer.Instance;
                if(requestedCollect&&server!=null&&server.IsRoleTableSynced&&OpeningNow>=nextNativeCollect)
                {
                    requestedCollect=false;nextNativeCollect=OpeningAfter(2);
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
            if(openingActions==null||OpeningNow<nextNativeCollect)return;
            nextNativeCollect=OpeningAfter(3);
            if(confirmationTicket!=null)
            {
                var result=openingActions.RefreshNetworkResult(confirmationTicket);
                if(!result.IsSuccess||result.Value.Status==OperationStatus.Accepted)return;
                confirmationTicket=null;
            }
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
                if(host.IsAuthority&&openingAdmissions.Values.Any(p=>p.Conflict&&p.Order.Save==Save&&p.Order.Mode==plan.ModeId))
                {reason="整备原单冲突，请房主核对原档后重新读取状态。";return false;}
                if(OpeningWaiting){reason="已提交整备，正在等待房主回传原单。";return false;}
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
                    if(host.IsAuthority&&PendingAdmission(member)){reason="房主正在核对已提交的整备原单。";return false;}
                    var role=host.IsAuthority?HostRole(member):RoleTable.Instance;
                    if(OpeningComplete(plan,member,role))continue;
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
            openingAdmissions.Clear();nextOpeningPoll=0;
            nextOpeningQuery=0;
            pendingMap=null;openingPanel?.Close();openingReplica=null;openingPartScope=null;openingParts.Clear();draftTicket=null;confirmationTicket=null;
            pendingOpeningRoles.Clear();lastRoomState="";groupReady=false;replicaEntitled=false;groupGeneration=-1;groupOrder=null;provenOpenings.Clear();draftScope="";requestedCollect=false;lastOpeningError="";lastOpeningMessage="";nextNativeCollect=0;
        }
        private void CloseOpening()
        {
            if(transport!=null)transport.Ticked-=PollOpening;
            openingProjection?.Dispose();openingProjection=null;openingActions=null;ClearOpening();
        }
    }
}
