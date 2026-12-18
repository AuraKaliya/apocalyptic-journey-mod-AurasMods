using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class FinalePhase
    {
        public string Operation="",Run="",Mode="",Ending="",Stage="",Member="",Source="";
        public int Depth=32,Floor,Node;
        public List<string> Members=new List<string>(),Ready=new List<string>();
        public bool Acknowledged,Participating;
        internal bool Dialogue=>Stage=="StandardDialogue"||Stage=="HiddenPrelude"||Stage=="HiddenDialogue";
        internal bool Expected(string player)=>Members.Contains(player,StringComparer.Ordinal);
    }
    internal sealed partial class AdventureModeService
    {
        internal CombatCardService? EncounterCards;
        internal void AttachEncounterCards(CombatCardService cards)
        {
            EncounterCards=cards;cards.CommittedPhysicalTags+=ObserveExpeditionPlay;
            cards.ProjectModeTags=(id,tags,item)=>native?.CrackTags(id,tags,item)??tags;
        }
        private void ObserveExpeditionPlay(ScopeRef scope,OwnerRef player,string play,string physical,IReadOnlyCollection<string> tags)=>
            native?.CountExpeditionPlay(scope,player,play,physical,tags);
        private void DetachExpeditionCards()
        {
            if(EncounterCards==null)return;
            EncounterCards.CommittedPhysicalTags-=ObserveExpeditionPlay;EncounterCards.ProjectModeTags=null;
        }
        internal string LocalMember=>host.LocalPlayer.Id;
        internal string[] NativeFinaleMembers()
        {
            var players=GameServer.Instance?.LobbyInfo?.AddedPlayers;
            if(players==null||players.Count==0)return Array.Empty<string>();
            var ids=players.Select(p=>p?.Id).Where(id=>!string.IsNullOrWhiteSpace(id)).Select(id=>id!).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            return ids.Length==players.Count&&ids.Distinct(StringComparer.Ordinal).Count()==ids.Length?ids:Array.Empty<string>();
        }
        internal string[] VerifiedFinaleMembers()
        {
            var ids=NativeFinaleMembers();if(ids.Length==0||!host.IsAuthority||!ids.Contains(LocalMember))return Array.Empty<string>();
            var room=transport?.CurrentMembership;
            if(room?.Connected==true&&room.IsHost&&ids.SequenceEqual(room.Members.OrderBy(id=>id,StringComparer.Ordinal)))return ids;
            return ids.Length==1&&ids[0]==LocalMember&&Mirror.NetworkServer.connections.Count<=1?ids:Array.Empty<string>();
        }
        internal void PublishFinale()=>transport?.ProjectionsChanged();
        private sealed class EndingAck {public string Run="",Mode="",Operation="",Stage="";}
        private INetworkActionApi? finaleChannel;
        private readonly Dictionary<string,string> endingProviders=new Dictionary<string,string>(StringComparer.Ordinal);
        internal void AddEndingProvider(Aura.Core.Hosting.Modules.PackageManifest package)
        {
            var release=Aura.Core.Networking.Consistency.ReleaseEvidence.FromPackage(package,package.Id,"","",true);
            endingProviders[package.Id]=release.Version+"/"+release.ReleaseDigest;
        }
        internal string EndingProvider(string id)=>endingProviders.TryGetValue(id,out var stamp)?stamp:
            throw new InvalidOperationException("The original mode provider's published package is unavailable.");
        private void AttachFinaleNetwork(NetworkActionService network,INetworkActionApi channel)
        {
            finaleChannel=channel;network.Ticked+=TickFinale;
            var spec=new NetworkActionSpec("FinishModeDialogue",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,"VerifyEnding.v1","AcceptEnding.v1");
            var register=channel.RegisterNetworkAction<EndingAck>(spec,c=>ValidateFinale(c.Scope,c.Player.Id,c.Payload),(tx,c)=>
            {
                var original=c.Payload;string member=c.Player.Id;
                var staged=operations.StageNativeStep(netOwner!,tx,"ModeEnding."+original.Operation+"."+member,
                    ()=>ValidateFinale(c.Scope,member,original),()=>native!.AcceptFinale(member,original.Stage));
                return staged.IsSuccess?NetworkCommandWire.TextReceipt(original.Operation):Result<string>.Failure(staged.Error);
            });
            if(!register.IsSuccess)throw new InvalidOperationException(register.Error.Message);
        }
        private Result<Unit> ValidateFinale(ScopeRef scope,string member,EndingAck ack)
        {
            var phase=native?.AuthorityFinale();
            if(!scopes.IsLive(scope)||!scope.Equals(ActiveScope)||phase==null||phase.Operation!=ack.Operation||phase.Run!=ack.Run||
                phase.Mode!=ack.Mode||phase.Stage!=ack.Stage||!phase.Expected(member)||!VerifiedFinaleMembers().Contains(member))
                return No(CoreErrorCode.ScopeClosed,"The original player, chapter or ending is no longer awaiting this response.");
            return phase.Dialogue||phase.Stage=="Settlement"?Result<Unit>.Success(Unit.Value):No(CoreErrorCode.InvalidInput,"The route is not awaiting a response.");
        }
        internal bool ConfirmFinale(FinalePhase phase)
        {
            if(!IsRemote){if(!VerifiedFinaleMembers().Contains(LocalMember))return false;native?.AcceptFinale(LocalMember,phase.Stage);return true;}
            if(finaleChannel==null||!transport!.CurrentMembership.Connected)return false;
            var payload=new EndingAck{Run=phase.Run,Mode=phase.Mode,Operation=phase.Operation,Stage=phase.Stage};
            var ticket=finaleChannel.SubmitNetworkAction(new NetworkActionRequest<EndingAck>("Core/FinishModeDialogue",1,ActiveScope,
                "ending."+phase.Operation+"."+phase.Stage,payload));
            if(!ticket.IsSuccess)Diag.For(Log, "mode.ending-response-rejected")?.Write(("reason", ticket.Error.Message));
            return ticket.IsSuccess;
        }
        private void TickFinale()=>native?.TickFinale();
    }
}
