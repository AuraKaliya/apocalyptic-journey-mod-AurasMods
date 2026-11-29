using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using AuraOnline.Shared;
using AuraShared.Core;
using AuraSkin.Shared.Mechanics;
using AuraSkin.Shared.Models;
using AuraSkin.Shared.Services;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.GameApi;
using Mirror;
using Witch.Mod;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.Skin;

internal static class AuraToolsSkinSync
{
    internal const int ProtocolVersion=1;
    private static readonly SkinSyncOrdering Received=new();
    private static readonly SkinSyncServerOrdering ServerReceived=new();
    private static readonly HashSet<string> Awaiting=new(StringComparer.Ordinal);
    private static readonly Queue<string> Replies=new();
    private static readonly Dictionary<string,string> Applied=new(StringComparer.Ordinal);
    private static ModConfig? config;
    private static IDisposable? lobby;
    private static bool enabled,withdraw,scheduled;
    private static int generation,attempts;
    private static long roomGeneration=-1,serverRoomGeneration=-1,clientRevision,serverRevision;
    private static object? connection;
    private static string epoch=Guid.NewGuid().ToString("N"),serverSession="",members="",request="",lastSent="",lastObserved="",lastCareer="";
    private static string status=TextCatalog.Text("皮肤同步未启用");
    internal static event Action? StatusChanged;
    internal static string Status
    {
        get=>status;
        private set
        {
            if(status==value)return;
            status=value;
            foreach(var callback in StatusChanged?.GetInvocationList()??Array.Empty<Delegate>())
                try{((Action)callback)();}catch(Exception error){AuraToolsLog.Warn("[Skin] status observer failed: "+error.Message);}
        }
    }
    internal static void RequestRefresh(){if(enabled)RequestState();}

    internal static void Initialize(ModConfig value)
    {
        if(config!=null)return;
        config=value;
        // These lifecycle observers also finish a bounded withdrawal after the feature is disabled.
        AuraNetworkIdentityRuntime.Changed+=OnConnectionChanged;
    }
    internal static void Configure(bool value)
    {
        if(config==null)return;
        if(enabled==value){if(enabled)Queue();return;}
        enabled=value;generation++;scheduled=false;attempts=0;
        if(value)
        {
            withdraw=false;
            SkinRuntime.LocalSelectionChanged+=OnLocalChanged;
            SkinSelectionStore.Changed+=OnSavedChanged;
            SkinRuntime.PresentationChanged+=Queue;
            lobby=AuraLobbySnapshotRuntime.Register(config,AuraToolsIds.ModId,"Skin.Selection",_=>OnLobby(),AuraToolsLog.Debug,AuraToolsLog.Warn);
            RefreshConnection();OnLobby();RequestState();
        }
        else
        {
            SkinRuntime.LocalSelectionChanged-=OnLocalChanged;
            SkinSelectionStore.Changed-=OnSavedChanged;
            SkinRuntime.PresentationChanged-=Queue;
            lobby?.Dispose();lobby=null;
            Awaiting.Clear();Replies.Clear();request="";Applied.Clear();SkinRuntime.ClearRemoteSelections();
            withdraw=lastSent.Length>0;lastSent="";
            Status=withdraw?TextCatalog.Text("正在撤销已发布的皮肤"):TextCatalog.Text("皮肤同步未启用");
            if(withdraw)Queue();
        }
    }
    private static void OnLocalChanged(SkinSelectionSnapshot _){attempts=0;Queue();}
    private static void OnSavedChanged(){attempts=0;Queue();}
    private static void OnConnectionChanged()
    {
        if(RefreshConnection()&&enabled){OnLobby();RequestState();}
    }
    private static bool RefreshConnection()
    {
        var current=(object?)NetworkClient.connection;
        var room=AuraNetworkIdentityRuntime.RoomGeneration;
        if(room==roomGeneration&&ReferenceEquals(current,connection))return false;
        roomGeneration=room;connection=current;generation++;scheduled=false;attempts=0;
        Received.Reset();Applied.Clear();Awaiting.Clear();Replies.Clear();SkinRuntime.ClearRemoteSelections();
        epoch=Guid.NewGuid().ToString("N");clientRevision=0;members="";lastSent=lastObserved="";request="";withdraw=false;
        return true;
    }
    private static void OnLobby()
    {
        RefreshConnection();
        var players=AuraToolsNetworkSession.PlayerIds;
        var next=string.Join("|",players.OrderBy(id=>id,StringComparer.Ordinal));
        if(members==next){Queue();return;}
        members=next;Received.KeepPlayers(players);ServerReceived.KeepPlayers(players);
        Applied.Clear();SkinRuntime.ClearRemoteSelections();
        RequestState();
    }
    private static void RequestState()
    {
        if(!enabled)return;
        request=Guid.NewGuid().ToString("N");Awaiting.Clear();attempts=0;lastSent="";
        foreach(var player in AuraToolsNetworkSession.PlayerIds.Where(id=>id!=AuraToolsNetworkSession.LocalPlayerId))Awaiting.Add(player);
        Status=Awaiting.Count>0?TextCatalog.Text("正在获取房间皮肤选择"):TextCatalog.Text("当前无远端玩家");
        Queue();
    }
    internal static void Queue()
    {
        if((!enabled&&!withdraw)||scheduled)return;
        scheduled=true;var owner=generation;
        if(!AuraSharedFrameScheduler.RunOnceNextFrame(new AuraSharedFrameActionRequest
        {
            OwnerId=AuraToolsIds.ModId,Key="skin-sync-"+owner,Source="Skin.Sync",Action=()=>{if(owner!=generation)return;scheduled=false;Drain();}
        }))scheduled=false;
    }
    private static SkinSelectionSnapshot Snapshot()
    {
        var career=RoleTable.Instance?.Career??GameEntryUI.career;
        var snapshot=SkinRuntime.CreateLocalSelectionSnapshot(career,AuraToolsNetworkSession.LocalPlayerId,PlayerManager.Instance?.playerInfo?.Name??"");
        if(snapshot.CareerId.Length>0)lastCareer=snapshot.CareerId;
        else snapshot.CareerId=lastCareer;
        if(!enabled){snapshot.SkinId=snapshot.QualifiedSkinId=snapshot.ContentHash=snapshot.OwnerModId=snapshot.PackageId="";snapshot.PackageVersion=0;}
        return snapshot;
    }
    private static void Drain()
    {
        if(RefreshConnection()){if(enabled){OnLobby();RequestState();}return;}
        if(!enabled&&!withdraw)return;
        if(!AuraToolsNetworkSession.HasRemotePeers){Status=TextCatalog.Text("当前无远端玩家");withdraw=false;return;}
        var snapshot=Snapshot();
        var fingerprint=AuraSharedJson.Serialize(snapshot);
        if(fingerprint!=lastObserved){attempts=0;lastObserved=fingerprint;}
        bool needsSend=attempts<3&&(withdraw||fingerprint!=lastSent||Awaiting.Count>0||Replies.Count>0);
        if(!needsSend)return;
        var reply=Replies.Count>0?Replies.Peek():"";
        var command=new AuraSkinSelectionCommand(snapshot)
        {
            SyncProtocol=ProtocolVersion,ClientEpoch=epoch,ClientRevision=++clientRevision,
            RequestToken=reply.Length==0&&enabled&&Awaiting.Count>0?request:"",ReplyToken=reply
        };
        var sent=snapshot.CareerId.Length>0&&AuraToolsRpcTransport.Send(PlayerManager.Instance,command,"Skin.Selection",excludeOwner:true);
        if(sent)
        {
            lastSent=fingerprint;
            if(reply.Length>0)Replies.Dequeue();
            if(withdraw){withdraw=false;Status=TextCatalog.Text("皮肤同步已关闭");return;}
        }
        if(Replies.Count>0&&sent){Queue();return;}
        if(!sent||Awaiting.Count>0)
        {
            if(++attempts>=3){Status=sent?TextCatalog.Text("部分玩家尚未返回皮肤快照（可能为旧版本）"):TextCatalog.Text("皮肤同步发送失败；下次状态变化时重试");return;}
            var owner=generation;
            AuraSharedFrameScheduler.RunOnceAfterFrames(new AuraSharedFrameActionRequest
            {OwnerId=AuraToolsIds.ModId,Key="skin-sync-retry-"+owner,Source="Skin.Sync.Retry",DelayFrames=120,Action=()=>{if(owner==generation)Queue();}});
        }
    }
    internal static void Receive(AuraSkinSelectionCommand command)
    {
        if(!enabled||command.Snapshot==null)return;
        if(RefreshConnection())RequestState();
        var snapshot=command.Snapshot;
        if(snapshot.PlayerId==AuraToolsNetworkSession.LocalPlayerId||!AuraToolsNetworkSession.PlayerIds.Contains(snapshot.PlayerId))return;
        if(command.SyncProtocol==ProtocolVersion)
        {
            // A room is bound only by a response to this connection's fresh challenge.
            // A delayed publication from the previous room must not win the first-packet race.
            if(!Guid.TryParseExact(command.RoomSession,"N",out _))return;
            if(Received.Session.Length==0 && (request.Length==0 || command.ReplyToken!=request))
            {
                if(command.RequestToken.Length>0&&Replies.Count<32){Replies.Enqueue(command.RequestToken);attempts=0;Queue();}
                return;
            }
            if(!Received.Accept(command.RoomSession,snapshot.PlayerId,command.ServerRevision))return;
            if(command.ReplyToken==request)Awaiting.Remove(snapshot.PlayerId);
            if(Awaiting.Count==0)Status=TextCatalog.Text("已收到房间皮肤选择");
            if(command.RequestToken.Length>0&&Replies.Count<32){Replies.Enqueue(command.RequestToken);attempts=0;Queue();}
        }
        else
        {
            if(command.SyncProtocol!=0||Received.HasVersionedState(snapshot.PlayerId))return;
            Status=TextCatalog.Text("对方使用旧版皮肤同步；当前仅接收换肤通知");
        }
        var fingerprint=AuraSharedJson.Serialize(snapshot);
        if(Applied.TryGetValue(snapshot.PlayerId,out var previous)&&previous==fingerprint)return;
        Applied[snapshot.PlayerId]=fingerprint;
        SkinRuntime.ApplyRemoteSelection(snapshot);
    }
    internal static bool AcceptOnServer(AuraSkinSelectionCommand command,AuraToolsRpcSender sender)
    {
        if(!sender.IsAvailable||!sender.IsLobbyMember||command.Snapshot==null)return false;
        var snapshot=command.Snapshot;
        if(new[]{snapshot.CareerId,snapshot.SkinId,snapshot.QualifiedSkinId,snapshot.ContentHash,snapshot.PackageId,snapshot.OwnerModId}
            .Any(value=>value==null||value.Length>600)||string.IsNullOrWhiteSpace(snapshot.CareerId))return false;
        snapshot.PlayerId=sender.PlayerId;snapshot.PlayerName=sender.PlayerName;
        if(command.SyncProtocol==0)return true;
        if(command.SyncProtocol!=ProtocolVersion || !ValidToken(command.RequestToken) || !ValidToken(command.ReplyToken)
            || !NetworkServer.connections.TryGetValue(sender.ConnectionId,out var native))return false;
        if(serverRoomGeneration!=AuraNetworkIdentityRuntime.RoomGeneration)
        {
            serverRoomGeneration=AuraNetworkIdentityRuntime.RoomGeneration;serverSession=Guid.NewGuid().ToString("N");serverRevision=0;ServerReceived.Clear();
        }
        ServerReceived.KeepPlayers(AuraToolsNetworkSession.PlayerIds);
        if(!ServerReceived.Accept(sender.PlayerId,native,command.ClientEpoch,command.ClientRevision))return false;
        command.RoomSession=serverSession;command.ServerRevision=++serverRevision;
        return true;
    }
    private static bool ValidToken(string value)=>value!=null&&(value.Length==0||Guid.TryParseExact(value,"N",out _));
}
