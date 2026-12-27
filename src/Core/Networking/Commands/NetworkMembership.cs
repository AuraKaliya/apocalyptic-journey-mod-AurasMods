using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Commands
{
    internal sealed class NetworkMembership
    {
        internal static readonly NetworkMembership Offline = new NetworkMembership("", 0, "", "", Array.Empty<string>(), false);
        internal string RoomId { get; }
        internal long Generation { get; }
        internal string HostMember { get; }
        internal string LocalMember { get; }
        internal IReadOnlyList<string> Members { get; }
        internal bool IsHost { get; }
        internal bool Connected => RoomId.Length > 0 && Generation > 0 && Members.Contains(HostMember) && Members.Contains(LocalMember);

        internal NetworkMembership(string room, long generation, string host, string local, IEnumerable<string> members, bool isHost)
        {
            RoomId = room; Generation = generation; HostMember = host; LocalMember = local; IsHost = isHost;
            Members = Array.AsReadOnly(members.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray());
        }
    }

    internal sealed class NetworkPeerMessage
    {
        internal string PlayerId { get; }
        internal string Payload { get; }
        internal string RoomId { get; }
        internal long Generation { get; }
        internal bool IsFromHost { get; }
        internal NetworkPeerMessage(NetworkMembership room, string sender, string payload)
        { RoomId = room.RoomId; Generation = room.Generation; PlayerId = sender; IsFromHost = sender == room.HostMember; Payload = payload; }
    }

    internal sealed partial class NetworkActionService
    {
        private sealed partial class PeerRoute
        {
            internal readonly object Connection = new object();
            internal readonly Sender Sender;
            internal readonly string Nonce;
            internal readonly Action<string> Reply;
            internal readonly HashSet<string> Ready = new HashSet<string>(StringComparer.Ordinal);
            internal readonly Dictionary<(string Channel,string Token,string Key),string> Published = new Dictionary<(string,string,string),string>();
            internal long NextProjectionRefresh,ProjectionOrder;
            internal PeerRoute(Sender sender, string nonce, Action<string> reply) { Sender = sender; Nonce = nonce; Reply = reply; }
        }
        private readonly Dictionary<string,PeerRoute> routes = new Dictionary<string,PeerRoute>(StringComparer.Ordinal);
        // A new handshake or a replaced native connection creates a new route, even for the same player.
        internal object? MemberConnection(string member) =>
            routes.TryGetValue(member,out var route) && route.Sender.StillMember() ? route.Connection : null;
        private string[] hostMembers = Array.Empty<string>();
        private string hostMember = "";
        private long memberGeneration;
        internal NetworkMembership CurrentMembership { get; private set; } = NetworkMembership.Offline;
        internal event Action<NetworkMembership>? MembershipChanged;
        internal event Action<NetworkPeerMessage>? ConsistencyReceived;
        internal event Action<NetworkPeerMessage>? PresentationReceived;
        internal event Action<NetworkPeerMessage>? RecordWindowReceived;
        internal event Action<NetworkPeerMessage>? WorkshopReceived;
        internal event Action<NetworkPeerMessage>? JourneyReceived;

        private void Deliver<T>(Action<T>? listeners, T value)
        {
            if (listeners == null) return;
            foreach (Action<T> listener in listeners.GetInvocationList())
                try { listener(value); }
                catch (Exception ex) { Diag.For(log, "network.observer-failed")?.Write(("reason", ex.GetBaseException())); }
        }
        private void Publish(NetworkMembership next)
        {
            var prior = CurrentMembership;
            if (next.RoomId == prior.RoomId && next.Generation == prior.Generation && next.LocalMember == prior.LocalMember &&
                next.HostMember == prior.HostMember && next.IsHost == prior.IsHost && next.Members.SequenceEqual(prior.Members)) return;
            CurrentMembership = next;
            MaintainUploads(true);
            Deliver(MembershipChanged, next);
        }
        // Called after comparing native connection objects, so a new authenticated connection with
        // the same textual PlayerId also receives a new membership generation.
        internal void SetMembers(string host, IEnumerable<string> members)
        {
            if (serverRoom == null) return;
            hostMember = host;
            hostMembers = members.Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            foreach (var key in routes.Where(x => !hostMembers.Contains(x.Key) || !x.Value.Sender.StillMember()).Select(x => x.Key).ToArray())
                routes.Remove(key);
            AdvanceMembership();
        }
        private void AdvanceMembership()
        {
            if (serverRoom == null) return;
            memberGeneration++;
            var next = new NetworkMembership(serverRoom, memberGeneration, hostMember, hostMember, hostMembers, true);
            CurrentMembership = next;
            MaintainUploads(true);
            RecoverAuthorized();
            foreach (var route in routes.Values.ToArray())
            {
                route.Uploads.Clear();
                if (route.Sender.StillMember()) SendMap(route);
            }
            Deliver(MembershipChanged, next);
        }
        private void Advertise(Sender sender, string nonce, JArray? ready, Action<string> reply)
        {
            void BindReady(PeerRoute route)
            {
                route.Ready.Clear();
                if(ready!=null&&ready.Count<=NetworkCommandWire.Scopes.Length)
                    foreach(var value in ready)if(value.Type==JTokenType.String&&((string)value!).Length==64)route.Ready.Add((string)value!);
            }
            if (!routes.TryGetValue(sender.Player, out var previous) || previous.Nonce != nonce || !previous.Sender.StillMember())
            {
                routes[sender.Player] = new PeerRoute(sender, nonce, reply);
                BindReady(routes[sender.Player]);
                AdvanceMembership();
                return;
            }
            BindReady(previous);
            SendMap(previous);
        }
        private void SendMap(PeerRoute route)
        {
            if (serverRoom == null) return;
            route.DiscardUploads(null,projectionClock());
            var map = NetworkCommandWire.Packet("map");
            map["client"] = route.Nonce; map["room"] = serverRoom; map["serial"] = ++directorySequence;
            map["host"] = hostMember; map["you"] = route.Sender.Player; map["members"] = new JArray(hostMembers); map["generation"] = memberGeneration;
            var directory = new JObject();
            foreach (var kind in NetworkCommandWire.Scopes)
                if (One(kind) is ScopeRef scope) directory[kind.ToString()] = ScopeToken(serverRoom, scope);
            map["scopes"] = directory;
            route.Reply(NetworkCommandWire.Encode(map));
            SendProjections(route);
        }
        private void ReadMembership(JObject frame, string room)
        {
            if (serverRoom != null || frame["generation"]?.Type != JTokenType.Integer || frame["members"] is not JArray members ||
                members.Count > 64 || members.Any(p => p.Type != JTokenType.String || !NetworkCommandWire.Part((string?)p))) return;
            string host = (string?)frame["host"] ?? "", local = (string?)frame["you"] ?? "";
            var next = new NetworkMembership(room, (long)frame["generation"]!, host, local, members.Values<string>()!, false);
            if (next.Connected && (CurrentMembership.RoomId != room || next.Generation >= CurrentMembership.Generation)) Publish(next);
        }
        internal Result<Unit> SendConsistency(string targetMember, string payload) => SendPeer("consistency", targetMember, payload);
        internal Result<Unit> SendPresentation(string targetMember, string payload) => SendPeer("presentation", targetMember, payload);
        internal Result<Unit> SendRecordWindow(string target,string payload)=>SendPeer("records",target,payload);
        internal Result<Unit> SendWorkshop(string target,string payload)=>SendPeer("workshop",target,payload);
        internal Result<Unit> SendJourney(string target,string payload)=>SendPeer("journey",target,payload);
        internal string WorkshopBattleToken(ScopeRef scope)=>CurrentBattleToken(scope);
        internal string CurrentBattleToken(ScopeRef scope)
        {
            var membership=CurrentMembership;
            if(!membership.Connected||!scopes.IsLive(scope)||scope.Kind!=Aura.Core.Api.Hosting.ScopeKind.Battle)return "";
            if(membership.IsHost)return ScopeToken(membership.RoomId,scope);
            return bindings.TryGetValue(scope.Kind,out var pair)&&pair.Local.Equals(scope)?pair.Token:"";
        }
        private void DeliverPeer(string channel, string sender, string payload) =>
            Deliver(channel switch{"consistency"=>ConsistencyReceived,"presentation"=>PresentationReceived,"records"=>RecordWindowReceived,"workshop"=>WorkshopReceived,"journey"=>JourneyReceived,_=>null},
                new NetworkPeerMessage(CurrentMembership,sender,payload));
        private Result<Unit> SendPeer(string channel, string targetMember, string payload)
        {
            if (closed || Thread.CurrentThread.ManagedThreadId != scopes.ThreadId)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Network transport requires an active host-thread service.");
            var room = CurrentMembership;
            if (!room.Connected || !room.Members.Contains(targetMember))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "The target is not in the current authenticated room.");
            if (!ValidBody(payload)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid peer packet size.");
            try
            {
                if (targetMember == room.LocalMember) { DeliverPeer(channel, room.LocalMember, payload); return Result<Unit>.Success(Unit.Value); }
                if (serverRoom != null) return RouteTo(channel,targetMember,room.LocalMember,payload);
                if (outbound == null || clientNonce == null) return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "Host transport unavailable.");
                var packet = NetworkCommandWire.Packet(channel + "-up");
                packet["room"] = room.RoomId; packet["generation"] = room.Generation; packet["client"] = clientNonce;
                packet["target"] = targetMember; packet["body"] = payload;
                outbound(NetworkCommandWire.Encode(packet));
                return Result<Unit>.Success(Unit.Value);
            }
            catch (Exception ex) { return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, ex.GetBaseException().Message); }
        }
        private static bool ValidBody(string? body) => body != null && Encoding.UTF8.GetByteCount(body) <= 16384;
        private Result<Unit> RouteTo(string channel, string target, string origin, string payload)
        {
            if (!routes.TryGetValue(target,out var peer) || !peer.Sender.StillMember())
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The target has not completed the room handshake.");
            var packet = NetworkCommandWire.Packet(channel + "-down");
            packet["client"] = peer.Nonce; packet["room"] = serverRoom; packet["generation"] = memberGeneration;
            packet["origin"] = origin; packet["target"] = target; packet["body"] = payload;
            peer.Reply(NetworkCommandWire.Encode(packet));
            return Result<Unit>.Success(Unit.Value);
        }
        private bool CurrentFrame(JObject frame, out string target, out string body)
        {
            target = (string?)frame["target"] ?? ""; body = (string?)frame["body"] ?? "";
            var room = CurrentMembership;
            return room.Connected && (string?)frame["room"] == room.RoomId && frame["generation"]?.Type == JTokenType.Integer &&
                (long)frame["generation"]! == room.Generation && room.Members.Contains(target) && frame["body"]?.Type == JTokenType.String && ValidBody(body);
        }
        private void ReceivePeerUp(string channel, Sender sender, string client, JObject message)
        {
            if (!CurrentFrame(message,out var target,out var body) || !CurrentMembership.Members.Contains(sender.Player) ||
                !routes.TryGetValue(sender.Player,out var route) || route.Nonce != client || !sender.StillMember()) return;
            if (target == hostMember) DeliverPeer(channel,sender.Player,body);
            else if(channel!="journey")RouteTo(channel,target,sender.Player,body);
        }
        private void ReceivePeerDown(string channel, JObject message)
        {
            if (!CurrentFrame(message,out var target,out var body) || target != CurrentMembership.LocalMember ||
                message["origin"]?.Type != JTokenType.String) return;
            string origin = (string)message["origin"]!;
            if (CurrentMembership.Members.Contains(origin)) DeliverPeer(channel,origin,body);
        }
    }
}
