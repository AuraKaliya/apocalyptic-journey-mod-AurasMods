#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        private NativeModes.SaveIdentityResult replicaIdentity;
        private string replicaSave="";
        private NetworkActionService? transport;
        private SessionAccess? netOwner;
        private IDisposable? projection;
        private const string ModeChannel="Adventure.Mode";
        internal void RefreshCardReceipt()=>transport?.RequestProjection(ModeChannel,ActiveScope);
        private sealed class Choice {public long Expected;public StartSlot Slot;public string Option="",Mode="";public string? Pack;}
        internal void AttachNetwork(NetworkActionService network)
        {
            if(ReferenceEquals(transport,network))return;
            transport=network;netOwner=new SessionAccess(scopes,"Core","ModeStart",Log);var channel=network.Bind(netOwner);
            network.Ticked+=TickConfiguredReady;
            foreach(var scope in new[]{ScopeKind.Lobby,ScopeKind.Adventure})
            {
                var spec=new NetworkActionSpec("ChooseStart."+scope,1,scope,NetworkInitiator.RoomMember,"ValidateStart.v1","StageStart.v1");
                var h=channel.RegisterNetworkAction<Choice>(spec,c=>
                {
                    var p=Plan(netOwner,c.Scope);if(!p.IsSuccess)return Result<Unit>.Failure(p.Error);
                    if(p.Value.ModeId!=c.Payload.Mode||!network.CurrentMembership.Members.Contains(c.Player.Id))return No(CoreErrorCode.NotAuthorized,"Wrong mode or disconnected player.");
                    if(!AllowsTheme(p.Value,c.Payload.Slot,c.Payload.Option,c.Player,c.Payload.Pack))return No(CoreErrorCode.SourceUnavailable,"该主题缺少原玩家已启用的牌包。");
                    return Allowed(p.Value,State(c.Player),new Revision(c.Payload.Expected),c.Payload.Slot,c.Payload.Option,true);
                },(tx,c)=>
                {
                    var staged=StageChoice(netOwner,tx,c.Player,new Revision(c.Payload.Expected),c.Payload.Slot,c.Payload.Option,true,c.Payload.Pack);
                    return staged.IsSuccess?Result<string>.Success(new JObject{["mode"]=c.Payload.Mode,["slot"]=c.Payload.Slot.ToString(),["option"]=c.Payload.Option}.ToString(Formatting.None)):Result<string>.Failure(staged.Error);
                });
                if(!h.IsSuccess)throw new InvalidOperationException(h.Error.Message);
            }
            projection=network.RegisterMemberProjection(ModeChannel,SnapshotNetwork,ApplyNetwork,replace:ReplaceNetwork);
            AttachOrdinary(channel);
            AttachOpening(network,channel);
            AttachRoleAwards(network,channel);
            AttachFinaleNetwork(network,channel);
            AttachExpeditionDelivery(network,channel);
            AttachCardHealth(channel);
            AttachExpeditionChoices(network,channel);
            network.MembershipChanged+=MembershipChanged;
        }
        private string observedRoom="";
        private void MembershipChanged(NetworkMembership next)
        {if(observedRoom!=next.RoomId){if(observedRoom.Length!=0)InvalidateMode();else ClearReplica();observedRoom=next.RoomId;}if(next.IsHost)transport?.ProjectionsChanged();}
        private void CloseNetwork(){CloseRoleAwards();CloseOpening();if(transport!=null){transport.Ticked-=TickConfiguredReady;transport.MembershipChanged-=MembershipChanged;transport.Ticked-=TickFinale;transport.Ticked-=TickExpeditionDelivery;}projection?.Dispose();netOwner?.Close();transport=null;}
        internal IReadOnlyDictionary<string,string> SnapshotNetwork(ScopeRef scope,string recipient)
        {
            var rows=new Dictionary<string,string>(StringComparer.Ordinal);
            if(scope.Kind==ScopeKind.Battle){native?.SnapshotCardLoss(scope,recipient,rows);return rows;}
            if(scope.Kind!=ScopeKind.Lobby&&scope.Kind!=ScopeKind.Adventure)return rows;
            var identity=SelectedIdentity();
            string save=Save;if(string.IsNullOrEmpty(save))return rows;
            rows["mode"]=new JObject{["id"]=identity.Mode,["save"]=save,["certain"]=identity.Certain,["custom"]=identity.Custom}.ToString(Formatting.None);
            var plan=Plan(host,scope);if(!plan.IsSuccess||plan.Value.IsExternal)return rows;
            ProjectOrdinary(scope,recipient,rows);
            if(starts.TryGetValue((save,recipient),out var item))
            {
                var picks=new JObject();
                foreach(var c in item.Choices)if(plan.Value.Spec.StartFields.Any(f=>f.Slot==c.Key&&f.PlayerMayChoose))picks[c.Key.ToString()]=c.Value;
                rows["member."+recipient]=new JObject{["owner"]=recipient,["revision"]=item.Revision,["locked"]=item.Locked,["choices"]=picks}.ToString(Formatting.None);
            }
            if(scope.Kind==ScopeKind.Adventure){native?.SnapshotFinale(plan.Value,recipient,rows);native?.SnapshotExpedition(plan.Value,rows);native?.ProjectExpeditionChoices(recipient,rows);native?.ProjectCardReceipt(recipient,rows);}
            return rows;
        }
        // A replacement contains only current keys. A withdrawal may already have
        // disappeared from the host's published set before a lost batch is repaired.
        internal static IReadOnlyDictionary<string,string?> CompleteModeSnapshot(ScopeRef scope,string player,IReadOnlyDictionary<string,string?> snapshot)
        {
            if(scope.Kind!=ScopeKind.Lobby&&scope.Kind!=ScopeKind.Adventure)return snapshot;
            var rows=snapshot.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
            rows.TryAdd("mode",null);
            rows.TryAdd("member."+player,null);
            if(scope.Kind==ScopeKind.Lobby)rows.TryAdd("ordinary.meta",null);
            else
            {
                rows.TryAdd("ending",null);rows.TryAdd("expedition",null);
                rows.TryAdd(ExpeditionProjection.Header,null);rows.TryAdd(ExpeditionProjection.Cards,null);
            }
            return rows;
        }
        internal void ReplaceNetwork(ScopeRef scope,IReadOnlyDictionary<string,string?> snapshot)
        {
            if(scope.Kind==ScopeKind.Lobby)ordinaryParts.Clear();
            ApplyNetwork(scope,CompleteModeSnapshot(scope,LocalMember,snapshot));
        }
        private void ApplyAdventure(ScopeRef scope,IReadOnlyDictionary<string,string?> rows)
        {
            native?.ReceiveFinale(scope,rows);native?.ReceiveExpedition(scope,rows);
            native?.ReceiveExpeditionChoices(scope,rows);native?.ReceiveCardReceipt(scope,rows);
        }
        private void ApplyNetwork(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            if(scope.Kind==ScopeKind.Battle){native?.ReceiveCardLoss(scope,delta);return;}
            if(delta.TryGetValue("mode",out string? mapping))
            {
                if(mapping==null)
                {
                    if(scope.Kind==ScopeKind.Adventure)ApplyAdventure(scope,CompleteModeSnapshot(scope,LocalMember,new Dictionary<string,string?>()));
                    if(scope.Equals(ActiveScope))starts.Remove((Save,LocalMember));
                    if(replicaLobby.Equals(scope))replicaLobby=null;
                    if(replicaAdventure.Equals(scope))replicaAdventure=null;
                    if(!HasRemoteMode)ClearReplica();
                    return;
                }
                var mode=JObject.Parse(mapping);string id=(string)mode["id"]!;
                var prior=NativeModes.SaveIdentityResult.FromMode(id);
                var identity=new NativeModes.SaveIdentityResult(id,(bool?)mode["certain"]??true,(bool?)mode["custom"]??prior.Custom);
                if(!BindRemote(scope,identity,(string)mode["save"]!))return;
                native?.ScopeOpened();
            }
            if(!HasRemoteMode)return;
            if(scope.Equals(ActiveScope)&&delta.TryGetValue("member."+LocalMember,out var mine)&&mine==null&&starts.Remove((Save,LocalMember)))EndPanelWait();
            ReceiveOrdinary(scope,delta);
            if(scope.Kind==ScopeKind.Adventure)ApplyAdventure(scope,delta);
            foreach(var item in delta.Where(x=>x.Key.StartsWith("member.",StringComparison.Ordinal)&&x.Value!=null))
            {
                var row=JObject.Parse(item.Value!);string id=(string)row["owner"]!;
                if(id!=host.LocalPlayer.Id)continue;
                var state=State(host.LocalPlayer);state.Revision=(long)row["revision"]!;state.Locked=(bool)row["locked"]!;
                if(pendingPanel!=null&&(state.Locked||pendingPanel.Revision.Value!=state.Revision))EndPanelWait();
                state.Choices.Clear();foreach(var field in ((JObject)row["choices"]!).Properties())
                    if(Enum.TryParse<StartSlot>(field.Name,out var slot))state.Choices[slot]=(string)field.Value!;
            }
            native?.RefreshPanel();
        }
        private sealed partial class Bound
        {
            private INetworkActionApi? networkApi;
            public Result<NetworkTicket> RequestStartChoice(ScopeRef scope,Revision expected,StartSlot slot,string option,string intentId)
            {
                var check=access.CheckControl();if(!check.IsSuccess)return Result<NetworkTicket>.Failure(check.Error);
                if(world.transport==null||!world.transport.CurrentMembership.Connected||world.transport.CurrentMembership.IsHost)return Result<NetworkTicket>.Failure(CoreErrorCode.SourceUnavailable,"A connected remote host is required.");
                var state=world.Options(access,scope,access.LocalPlayer);if(!state.IsSuccess)return Result<NetworkTicket>.Failure(state.Error);
                string? pack=Theme(state.Value.Mode,slot,option)?.RequiredPack;
                if(!LocalPack(pack))return Result<NetworkTicket>.Failure(CoreErrorCode.SourceUnavailable,"当前玩家尚未启用这个主题的牌包。");
                networkApi??=world.transport.Bind(access);
                return networkApi.SubmitNetworkAction(new NetworkActionRequest<Choice>("Core/ChooseStart."+scope.Kind,1,scope,intentId,
                    new Choice{Slot=slot,Expected=expected.Value,Option=option,Mode=state.Value.Mode.ModeId,Pack=pack}));
            }
        }
    }
}
