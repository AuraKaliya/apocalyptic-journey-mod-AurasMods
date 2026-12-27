using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Networking.Commands;
using Aura.Core.Api.Adventure.Worlds;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using Steamworks;
using UnityEngine;
using Witch.UI;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Worlds;

// The native lobby stays in its joinable state. No native run, role table or map is created.
internal sealed class WorldConnection:IDisposable
{
    const string Key="Aura.World.3";
    readonly WorldCatalog catalog;
    readonly NetworkActionService wire;
    readonly Action<string> log;
    readonly Dictionary<string,object> joined=new();
    // The game's OnLobbyCreated owns transport and StartHost. Its global callback does not
    // identify an attempt, so only the Steam call result can authorize this world's lobby.
    private sealed class Creation
    {
        internal readonly LobbyManager Manager;
        private CallResult<LobbyCreated_t>? ticket;
        internal bool Cancelled,Failed;
        internal ulong Lobby;
        internal Creation(LobbyManager manager){Manager=manager;}
        internal bool Start()
        {
            if(!LobbyManager.TryBeginSteamLobbyCreate())return false;
            try
            {
                ticket=CallResult<LobbyCreated_t>.Create(Completed);
                var call=SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePrivate,4);
                if(call==SteamAPICall_t.Invalid)return false;
                ticket.Set(call);
                pending=this;
                return true;
            }
            finally
            {
                if(!ReferenceEquals(pending,this)){ticket?.Dispose();LobbyManager.EndSteamLobbyCreate();}
            }
        }
        private void Completed(LobbyCreated_t result,bool failed)
        {
            ticket?.Dispose();ticket=null;
            Failed=failed||result.m_eResult!=EResult.k_EResultOK||result.m_ulSteamIDLobby==0;
            if(Failed)return;
            Lobby=result.m_ulSteamIDLobby;
            if(!Cancelled)return;
            // Steam can deliver a call result on either side of the game's global callback.
            if(Manager!=null&&Manager.lobbyId==Lobby)CloseOwned(Manager,Lobby);
            else if(Manager!=null&&Manager.IsNetworkStopped)abandoned.Add(Lobby);
        }
        internal void Cancel()
        {
            Cancelled=true;
            if(ReferenceEquals(pending,this)&&Manager!=null&&Manager==LobbyManager.Instance)
                LobbyManager.EndSteamLobbyCreate();
            if(Lobby!=0&&Manager!=null)CloseOwned(Manager,Lobby);
        }
    }
    private static readonly HashSet<ulong> abandoned=new();
    private static bool fallback;
    private static void CloseOwned(LobbyManager manager,ulong id)
    {
        if(manager!=null&&manager==LobbyManager.Instance&&!manager.IsSwitchingConnection&&
           NetworkServer.active&&manager.lobbyId==id)
        {
            manager.QuitLobby();
            KeepCreationLock(manager);
        }
    }
    // The native callback releases its process-wide lock even for an older attempt.
    private static void KeepCreationLock(LobbyManager manager)
    {
        if(pending is {Cancelled:false,Failed:false,Lobby:0} request&&request.Manager==manager&&
            !manager.IsSwitchingConnection&&manager.IsNetworkStopped)LobbyManager.TryBeginSteamLobbyCreate();
    }
    private static Creation? pending;
    private Creation? creation;
    private bool requesting,announce;
    private float deadline,nextPoll;
    private ulong lobby;
    private long generation;
    private string roomId="";
    private static readonly JsonSerializerSettings Limits=new(){MaxDepth=10,TypeNameHandling=TypeNameHandling.None};
    internal event Action<TravelFrame>? Received;
    internal event Action? Disconnected;
    internal event Action<string>? Problem;
    internal WorldParty? Party {get;private set;}
    internal string Local {get;private set;}="";
    internal bool Switching=>LobbyManager.Instance!=null&&LobbyManager.Instance.IsSwitchingConnection;
    internal Func<bool>? CurrentProfile;
    private string Marker=>catalog.Owner!.Provider.Value+"/"+catalog.Definition!.Id;
    private bool OwnsLobby=>lobby!=0&&LobbyManager.Instance!=null&&LobbyManager.Instance.lobbyId==lobby;
    internal static string Clean(string? name,string fallback)
    {
        if(string.IsNullOrWhiteSpace(name))return fallback;
        string value=new string(name!.Trim().Where(c=>!char.IsControl(c)&&!char.IsSurrogate(c)&&c!='<'&&c!='>').Take(18).ToArray());
        return WorldStore.PlayerName(value)?value:fallback;
    }
    internal WorldConnection(WorldCatalog catalog,Action<string> log)
    {
        this.catalog=catalog;this.log=log;wire=catalog.Network;
        ModHookRegistry.AddBefore("LobbyManager.TryBeginSteamLobbyCreate",NextCreation);
        ModHookRegistry.AddBefore("LobbyManager.OnLobbyCreated",BeforeLobby);
        ModHookRegistry.AddAfter("LobbyManager.OnLobbyCreated",CreatedLobby);
        wire.JourneyReceived+=OnMessage;
        wire.MembershipChanged+=Membership;
    }
    static void NextCreation(ModHookContext ctx)
    {
        if(pending?.Cancelled==true)pending=null;
    }
    static void BeforeLobby(ModHookContext ctx)
    {
        fallback=pending is {} c&&ReferenceEquals(ctx.Target,c.Manager)&&
            !c.Manager.IsSwitchingConnection&&c.Manager.IsNetworkStopped;
    }
    static void CreatedLobby(ModHookContext ctx)
    {
        if(ctx.Target is not LobbyManager manager||ctx.Arguments.Length==0||ctx.Arguments[0] is not LobbyCreated_t result)return;
        if(result.m_eResult==EResult.k_EResultOK)
        {
            if(abandoned.Remove(result.m_ulSteamIDLobby))CloseOwned(manager,result.m_ulSteamIDLobby);
        }
        // A failed native creation starts a local fallback synchronously. Close only
        // that fallback; a different attempt's failure must never fail our ticket.
        else if(fallback&&NetworkServer.active&&!manager.IsSwitchingConnection)manager.QuitLobby();
        KeepCreationLock(manager);
        fallback=false;
    }
    internal void Host(WorldParty party)
    {
        Party=party;Local=party.Save.Owner;
        Received?.Invoke(party.Frame());
    }
    internal void Invite()
    {
        if(Party==null||requesting||CurrentProfile?.Invoke()!=true)return;
        if(GameConfigManager.Instance?.PlayerId!=Local){Problem?.Invoke("sync");return;}
        var manager=LobbyManager.Instance;
        if(manager==null||!GameApp.STEAMBUILD||!LobbyManager.ShouldUseSteamLobby()||!SteamUtils.IsOverlayEnabled())
        { Problem?.Invoke("offline");return; }
        if(OwnsLobby&&wire.CurrentMembership.IsHost&&NetworkServer.active)
        {
            SteamFriends.ActivateGameOverlayInviteDialog(new CSteamID(lobby));return;
        }
        if(!manager.IsNetworkStopped||manager.IsSwitchingConnection||GameSaveManager.GetNowSave()!=null)
        {Problem?.Invoke("occupied");return;}
        var request=new Creation(manager);
        if(pending is {Cancelled:false} prior&&prior.Manager==manager||!request.Start())
        {Problem?.Invoke("offline");return;}
        creation=request;
        requesting=true;deadline=Time.unscaledTime+25f;
        Problem?.Invoke("starting");
    }
    float retryDue;
    internal void Advance(float seconds,bool paused)
    {
        if(Party==null||!Party.Save.Pulse.Running)return;
        try
        {
            if(Party.Blocked)
            {
                if(Time.unscaledTime<retryDue)return;
                Party.RetrySettlement();Publish();
            }
            else if(Party.Tick(seconds,paused))Publish();
        }
        catch
        {
            retryDue=Time.unscaledTime+3;
            if(Party.Blocked)Publish();
            throw;
        }
    }
    internal void Tick()
    {
        var manager=LobbyManager.Instance;
        var room=wire.CurrentMembership;
        if(manager==null||catalog.Owner?.IsActive!=true)return;
        if(requesting&&creation is {} c)
        {
            if(c.Failed||Time.unscaledTime>deadline||c.Manager!=manager||Switching)
            {
                requesting=false;creation=null;c.Cancel();
                Problem?.Invoke("offline");return;
            }
            if(NetworkServer.active&&manager.lobbyId!=0&&manager.lobbyId==c.Lobby&&room.Connected&&room.IsHost&&room.HostMember==Local)
            {
                var id=new CSteamID(manager.lobbyId);
                if(SteamMatchmaking.GetLobbyOwner(id)!=SteamUser.GetSteamID())return;
                lobby=manager.lobbyId;requesting=false;creation=pending=null;
                if(!SteamMatchmaking.SetLobbyData(id,Key,Marker))
                {StopLobby();Problem?.Invoke("offline");return;}
                roomId=room.RoomId;Membership(room);
                SteamFriends.ActivateGameOverlayInviteDialog(id);
            }
        }
        if(lobby!=0&&(!OwnsLobby||!room.Connected||room.RoomId!=roomId))
        {
            lobby=0;roomId="";generation=0;joined.Clear();
            if(Party==null){Local="";Disconnected?.Invoke();}
            else {Party.Roster(new[]{(Local,Party.Save.Find(Local)!.Name)});Publish();}
            return;
        }
        if(Party!=null||!room.Connected||room.IsHost||Time.unscaledTime<nextPoll||!GameApp.STEAMBUILD||
            manager.lobbyId==0||!NetworkClient.isConnected)return;
        if(!announce&&generation!=0||CurrentProfile?.Invoke()!=true||room.LocalMember!=catalog.Owner!.LocalPlayer.Id)return;
        nextPoll=Time.unscaledTime+1;
        // Only an authenticated member of our marked lobby can enter this screen.
        if(lobby==0&&UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI")==null)return;
        if(SteamMatchmaking.GetLobbyData(new CSteamID(manager.lobbyId),Key)!=Marker)return;
        lobby=manager.lobbyId;Local=room.LocalMember;roomId=room.RoomId;
        wire.SendJourney(room.HostMember,"join");
    }
    void Membership(NetworkMembership room)
    {
        if(!room.Connected||!OwnsLobby||room.RoomId!=roomId)return;
        if(Party!=null&&room.IsHost&&room.HostMember==Local)
        {
            if(room.Members.Count>4)return;
            if(CurrentProfile?.Invoke()!=true)return;
            foreach(var id in joined.Keys.Where(id=>!room.Members.Contains(id)||
                !ReferenceEquals(joined[id],wire.MemberConnection(id))).ToArray())joined.Remove(id);
            var players=GameServer.Instance?.LobbyInfo?.AddedPlayers;
            Party.Roster(room.Members.Where(id=>id==Local||joined.ContainsKey(id))
                .Select((id,i)=>(id,Clean(players?.FirstOrDefault(p=>p.Id==id)?.Name,"P"+(i+1)))));
            Publish();
        }
        else if(Party==null&&room.Generation!=generation){announce=true;nextPoll=0;}
    }
    private void OnMessage(NetworkPeerMessage message)
    {
        var room=wire.CurrentMembership;
        if(!OwnsLobby||room.RoomId!=roomId||!room.Connected||message.RoomId!=roomId||message.Generation!=room.Generation||
            catalog.Owner?.IsActive!=true||CurrentProfile?.Invoke()!=true||Switching)return;
        try
        {
            if(Party!=null&&room.IsHost&&!message.IsFromHost&&room.Members.Contains(message.PlayerId))
            {
                if(message.Payload=="join"&&WorldStore.ValidId(message.PlayerId)&&wire.MemberConnection(message.PlayerId) is {} route)
                {joined[message.PlayerId]=route;Membership(room);return;}
                if(!joined.ContainsKey(message.PlayerId))return;
                if(message.Payload.Length>512)return;
                var order=JsonConvert.DeserializeObject<TravelOrder>(message.Payload,Limits);
                if(order!=null&&Party.Apply(message.PlayerId,order))Publish();
                else
                {
                    if(order!=null&&order.Action!="walk")wire.SendJourney(message.PlayerId,"sync");
                    SendFrame(message.PlayerId,Party.Frame());
                }
            }
            else if(Party==null&&!room.IsHost&&message.IsFromHost)
            {
                if(message.Payload=="error"){Problem?.Invoke("save");return;}
                if(message.Payload=="sync"){Problem?.Invoke("sync");return;}
                var frame=JsonConvert.DeserializeObject<TravelFrame>(message.Payload,Limits);
                if(frame==null||!Accept(frame,room))return;
                if(generation==0)UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI")?.Close();
                generation=room.Generation;announce=false;
                Received?.Invoke(frame);
            }
        }
        catch(Exception ex)
        {
            log("[World] Receive "+ex.GetBaseException());
            if(Party!=null)
            {
                wire.SendJourney(message.PlayerId,"error");
                SendFrame(message.PlayerId,Party.Frame());
            }
            Problem?.Invoke("sync");
        }
    }
    private bool Accept(TravelFrame frame,NetworkMembership room)
    {
        bool Site(string id)=>id==""||catalog.Definition!.Sites.Any(s=>s.Id==id);
        var d=catalog.Definition!;
        if(frame.Elapsed<0||frame.Elapsed>=d.Magic.ExecutionMs||frame.Burn is <0 or >400||
           frame.Running&&(frame.Round==0||frame.Chorus.Length==0)||frame.Held&&!frame.Running||
           frame.Chorus.Length>4||frame.Chorus.Any(k=>d.Magic.Spell(k)==null)||
           frame.Leaf!=""&&d.Magic.Leaf(frame.Leaf)==null||frame.Closed!=""&&d.Magic.Leaf(frame.Closed)==null)return false;
        return frame.Host==room.HostMember&&Guid.TryParseExact(frame.Session,"N",out _)&&
            Site(frame.Site)&&(frame.Target=="@map"||Site(frame.Target))&&
            frame.Hour>=0&&frame.Round>=0&&frame.Visited.All(Site)&&frame.Members.Count is >0 and <=4&&
            frame.Find(room.HostMember)!=null&&frame.Find(room.LocalMember)!=null&&frame.Members.Select(p=>p.Id).Distinct().Count()==frame.Members.Count&&
            frame.Members.All(p=>room.Members.Contains(p.Id)&&WorldStore.PlayerName(p.Name)&&p.X is >=0 and <=1000&&p.Y is >=0 and <=1000&&
                p.Health>=0&&p.Health<=d.Vitality&&WorldGait.Known(p.Facing)&&
                (uint)p.Reaction<=(uint)WorldReaction.Victory&&p.EchoSource is >=-1 and <4&&
                (!frame.Running||p.EchoSource==-1&&p.Reaction==WorldReaction.None)&&
                (!p.Selected||p.Cards.Length==3&&p.Cards.Distinct().Count()==3&&p.Cards.All(k=>d.Magic.Spell(k)!=null))&&
                (!p.Played||p.Slot>=0&&p.Slot<frame.Chorus.Length&&p.Move==frame.Chorus[p.Slot])&&
                (p.Trail.Length==0||p.Trail.Length==WorldPulse.Samples+1&&p.Trail.All(n=>n>=0&&n<=WorldPulse.Pack(1000,1000))&&
                    d.Magic.Spell(p.Prior)!=null));
    }
    internal bool Submit(TravelOrder order)
    {
        if(CurrentProfile?.Invoke()!=true||Switching)return false;
        if(Party==null)
        {
            var room=wire.CurrentMembership;
            return OwnsLobby&&room.Connected&&room.RoomId==roomId&&room.Generation==generation&&
                wire.SendJourney(room.HostMember,JsonConvert.SerializeObject(order)).IsSuccess;
        }
        if(!Party.Apply(Local,order))return false;
        Publish();return true;
    }
    private void SendFrame(string player,TravelFrame frame)
    {
        if(!wire.SendJourney(player,JsonConvert.SerializeObject(frame)).IsSuccess)
            log("[World] Waiting for authenticated member route");
    }
    private void Publish()
    {
        var frame=Party!.Frame();
        if(OwnsLobby)
            foreach(var member in frame.Members)if(member.Id!=Local)SendFrame(member.Id,frame);
        Received?.Invoke(frame);
    }
    private void StopLobby()
    {
        bool owned=OwnsLobby&&!Switching;
        joined.Clear();
        creation?.Cancel();creation=null;
        lobby=0;requesting=false;generation=0;roomId="";announce=false;
        if(owned)LobbyManager.Instance.QuitLobby();
    }
    internal void Leave()
    {
        Party=null;Local="";
        StopLobby();
    }
    public void Dispose()
    {
        wire.JourneyReceived-=OnMessage;wire.MembershipChanged-=Membership;
        Leave();
    }
}
