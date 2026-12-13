using System;
using System.Collections.Generic;
using System.Linq;
using Mirror;
using UnityEngine;

namespace Aura.Core.Networking.Commands
{
    // The game does not weave MOD assemblies. Both ends install the serializer explicitly.
    internal struct NetworkCommandPacket : NetworkMessage
    {
        internal string Json;
    }

    internal sealed class MirrorCommandDriver : MonoBehaviour
    {
        private NetworkActionService? service;
        private NetworkConnectionToServer? client;
        private bool serving, clientHandler, closed;
        private float nextHello;
        private float nextRoster;
        private Dictionary<string,NetworkConnectionToClient> members = new Dictionary<string,NetworkConnectionToClient>(StringComparer.Ordinal);
        private string rosterHost = "";

        internal static MirrorCommandDriver Attach(NetworkActionService service)
        {
            var id = NetworkMessages.GetId<NetworkCommandPacket>();
            if (NetworkMessages.Lookup.TryGetValue(id, out var other) && other != typeof(NetworkCommandPacket))
                throw new InvalidOperationException("Mirror message identity already belongs to " + other.FullName);
            Writer<NetworkCommandPacket>.write = (writer, packet) => writer.WriteString(packet.Json);
            Reader<NetworkCommandPacket>.read = reader => new NetworkCommandPacket { Json = reader.ReadString() };
            var node = new GameObject("Aura.Core.NetworkCommands");
            DontDestroyOnLoad(node);
            var driver = node.AddComponent<MirrorCommandDriver>();
            driver.service = service;
            driver.Refresh();
            return driver;
        }

        private void Update()
        {
            Refresh();
            if(!closed)service?.FrameTick();
            if(!closed)
            {
                try { Aura.Core.Hosting.Modules.NativeScopeHooks.TickTimings(); }
                finally { Aura.Core.Hosting.FrameWork.Pump(); }
            }
        }

        private void Refresh()
        {
            if (closed || service == null) return;
            if (NetworkServer.active != serving)
            {
                serving = NetworkServer.active;
                members.Clear(); rosterHost = ""; nextRoster = 0;
                service.SetServer(serving);
                if (serving) NetworkServer.RegisterHandler<NetworkCommandPacket>(ReceiveClient);
                else NetworkServer.UnregisterHandler<NetworkCommandPacket>();
            }
            if (serving && Time.unscaledTime >= nextRoster) { nextRoster = Time.unscaledTime + .25f; RefreshRoster(); }
            // Install before authentication so the reliable response handler is ready on join.
            if (NetworkClient.active != clientHandler)
            {
                clientHandler = NetworkClient.active;
                if (clientHandler) NetworkClient.RegisterHandler<NetworkCommandPacket>(ReceiveHost);
                else NetworkClient.UnregisterHandler<NetworkCommandPacket>();
            }
            var connected = NetworkClient.isConnected && NetworkClient.connection?.isAuthenticated == true
                ? NetworkClient.connection : null;
            if (!ReferenceEquals(client, connected))
            {
                client = connected;
                service.SetClient(connected == null ? null : (Action<string>)(json =>
                    connected.Send(new NetworkCommandPacket { Json = json }, Channels.Reliable)));
                nextHello = 0;
            }
            if (client != null && Time.unscaledTime >= nextHello)
            {
                nextHello = Time.unscaledTime + 1f;
                service.Hello();
            }
        }

        internal static string? PlayerOf(NetworkConnectionToClient connection)
        {
            if (!NetworkServer.active || !connection.isAuthenticated || connection.identity == null ||
                !NetworkServer.connections.TryGetValue(connection.connectionId, out var live) || !ReferenceEquals(live, connection))
                return null;
            var manager = connection.identity.GetComponent<PlayerManager>();
            if (manager == null || !ReferenceEquals(manager.connectionToClient, connection)) return null;
            string id = (manager.PlayerId ?? "").Trim();
            var members = GameServer.Instance?.LobbyInfo?.AddedPlayers;
            if (!NetworkCommandWire.Part(id) || members == null ||
                !members.Exists(p => p != null && p.Id == id && ReferenceEquals(p.Connection, connection))) return null;
            return id;
        }

        private void RefreshRoster()
        {
            if (!serving || service == null) return;
            var next = new Dictionary<string,NetworkConnectionToClient>(StringComparer.Ordinal);
            var conflicts = new HashSet<string>(StringComparer.Ordinal);
            string host = "";
            foreach (var connection in NetworkServer.connections.Values)
            {
                string? player = PlayerOf(connection);
                if (player == null) continue;
                if (!next.TryAdd(player,connection)) conflicts.Add(player);
                if (ReferenceEquals(connection,NetworkServer.localConnection)) host = player;
            }
            foreach (string duplicate in conflicts) next.Remove(duplicate);
            if (!next.ContainsKey(host)) host = "";
            if (host == rosterHost && next.Count == members.Count &&
                next.All(p => members.TryGetValue(p.Key, out var previous) && ReferenceEquals(p.Value, previous))) return;
            members = next; rosterHost = host;
            service.SetMembers(host, next.Keys);
        }

        private void ReceiveClient(NetworkConnectionToClient connection, NetworkCommandPacket packet)
        {
            if (closed || service == null || PlayerOf(connection) is not string player) return;
            RefreshRoster();
            if (!members.TryGetValue(player,out var registered) || !ReferenceEquals(registered,connection)) return;
            bool isHost = ReferenceEquals(connection, NetworkServer.localConnection);
            var sender = new NetworkActionService.Sender(player, isHost, () =>
                members.TryGetValue(player,out var member) && ReferenceEquals(member,connection) &&
                PlayerOf(connection) == player && ReferenceEquals(connection, NetworkServer.localConnection) == isHost);
            service.ReceiveFromClient(sender, packet.Json, json =>
                connection.Send(new NetworkCommandPacket { Json = json }, Channels.Reliable));
        }

        private void ReceiveHost(NetworkCommandPacket packet)
        {
            if (!closed && client != null && ReferenceEquals(client, NetworkClient.connection) && client.isAuthenticated)
                service?.ReceiveFromHost(packet.Json);
        }

        internal void Detach()
        {
            Release();
            if (gameObject != null) Destroy(gameObject);
        }

        private void OnDestroy() => Release();

        private void Release()
        {
            if (closed) return;
            closed = true;
            if (serving) NetworkServer.UnregisterHandler<NetworkCommandPacket>();
            if (clientHandler) NetworkClient.UnregisterHandler<NetworkCommandPacket>();
            service?.SetClient(null);
            service?.SetServer(false);
            service = null;
            client = null;
        }
    }
}
