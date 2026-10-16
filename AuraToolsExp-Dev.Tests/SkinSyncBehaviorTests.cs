using AuraOnline.Shared;
using AuraShared.Core;
using AuraSkin.Shared.Mechanics;
using AuraSkin.Shared.Models;
using AuraToolsExp.Dll.Features.Skin;
using AuraToolsExp.Dll.GameApi;
using AuraToolsExp.Dll.Infrastructure;
using Newtonsoft.Json;

internal static partial class AuraToolsTestSuite
{
    public static void TestSkinSync()
    {
        var sent=new List<AuraSkinSelectionCommand>();bool transport=true;
        AuraToolsRpcTransport.SkinSend=command=>{sent.Add(command);return transport;};
        AuraToolsNetworkSession.PlayerIds=new[]{"host","guest"};AuraToolsNetworkSession.LocalPlayerId="host";
        AuraToolsSkinSync.Initialize(new());AuraToolsSkinSync.Configure(true);
        void Frame(int count=1){for(int i=0;i<count;i++)AuraSharedFrameScheduler.AdvanceFrame();}
        Frame();
        Assert(sent.Count==1&&sent[0].RequestToken.Length>0&&sent[0].Snapshot.SkinId=="selected","enabling sync publishes current appearance and requests peer snapshots without changing role");
        var room=Guid.NewGuid().ToString("N");
        AuraSkinSelectionCommand Peer(long version,string skin,string reply="",string request="")=>new(new()
        {PlayerId="guest",CareerId="career_1",SkinId=skin,QualifiedSkinId=skin})
        {Accepted=true,SyncProtocol=1,RoomSession=room,ServerRevision=version,ReplyToken=reply,RequestToken=request};
        var response=Peer(1,"remote",sent[0].RequestToken);response.RpcExecute();Frame(130);
        Assert(SkinRuntime.Received.Count==1&&sent.Count==1,"received snapshot completes recovery without an echo loop");
        response.RpcExecute();Peer(0,"stale").RpcExecute();
        Assert(SkinRuntime.Received.Count==1,"native command receive rejects duplicate and stale publications");
        SkinRuntime.LocalSkin="";SkinRuntime.NotifyPresentation();Frame();
        Assert(sent.Last().Snapshot.SkinId==""&&sent.Count==2,"candidate disable publishes an explicit default even without a selection event");
        var token=Guid.NewGuid().ToString("N");Peer(2,"remote",request:token).RpcExecute();Frame();
        Assert(sent.Last().ReplyToken==token&&sent.Last().RequestToken=="","snapshot requests force a bounded response even when appearance is unchanged");
        SkinRuntime.LocalSkin="retained";SkinRuntime.NotifyLocal();Frame();
        AuraToolsSkinSync.Configure(false);Frame();
        Assert(sent.Last().Snapshot.SkinId==""&&SkinRuntime.LocalSkin=="retained"&&SkinRuntime.Received.Count==0,"disable withdraws published appearance without deleting the local choice");
        var before=sent.Count;AuraToolsSkinSync.Configure(true);Frame();
        Assert(sent.Count==before+1&&sent.Last().Snapshot.SkinId=="retained"&&sent.Last().RequestToken.Length>0,"re-enable requests fresh peer state and republishes the saved choice");
        transport=false;before=sent.Count;SkinRuntime.LocalSkin="changed";SkinRuntime.NotifyLocal();Frame(600);
        Assert(sent.Count-before==3,"failed delivery performs only three attempts");
        SkinRuntime.NotifyPresentation();Frame(250);
        Assert(sent.Count-before==3,"unchanged presentation refresh cannot restart exhausted retries");
        transport=true;SkinRuntime.LocalSkin="newer";SkinRuntime.NotifyPresentation();Frame();
        Assert(sent.Last().Snapshot.SkinId=="newer","new effective state restarts delivery after a failure");
        AuraToolsSkinSync.Configure(false);AuraToolsSkinSync.Configure(true);Frame();
        Assert(sent.Last().RequestToken.Length>0,"rapid disable/re-enable does not lose the next generation's scheduled send");
        AuraToolsNetworkSession.PlayerIds=new[]{"host","guest","new-player"};AuraLobbySnapshotRuntime.Publish();Frame();
        Assert(sent.Last().RequestToken.Length>0&&SkinRuntime.Received.Count==0,"membership changes clear old snapshots and request the full current audience");
        var staleRoom=room;AuraNetworkIdentityRuntime.ChangeRoom();Frame();room=Guid.NewGuid().ToString("N");
        var earlyStale=Peer(99,"old first packet");earlyStale.RoomSession=staleRoom;earlyStale.RpcExecute();
        Assert(SkinRuntime.Received.Count==0,"an old publication cannot bind a new room before the challenge response");
        Peer(1,"fresh",sent.Last().RequestToken).RpcExecute();
        var stale=Peer(100,"wrong");stale.RoomSession=staleRoom;stale.RpcExecute();
        Assert(SkinRuntime.Received.Count==1&&SkinRuntime.Received[0].SkinId=="fresh","old room data cannot overwrite a newly bound room");
        var incoming=new AuraSkinSelectionCommand(new(){PlayerId="spoof",CareerId="career_1",SkinId="chosen"})
        {SyncProtocol=1,ClientEpoch=Guid.NewGuid().ToString("N"),ClientRevision=1};
        incoming.BindServerSender(AuraToolsRpcSender.FromAura(new AuraRpcSender("guest","Guest",true,false,"test",true,1)));
        incoming.CmdExecute();
        Assert(incoming.Accepted&&incoming.Snapshot.PlayerId=="guest"&&incoming.ServerRevision>0&&incoming.RoomSession.Length>0,"server binds identity and assigns room and revision at the real command entry");
        incoming.CmdExecute();Assert(!incoming.Accepted,"duplicate client revision is rejected by the command entry");
        var unbound=new AuraSkinSelectionCommand(new(){CareerId="career_1"});unbound.CmdExecute();Assert(!unbound.Accepted,"unbound sender cannot publish skin state");
        AuraToolsSkinSync.Configure(false);Frame(500);
        AuraToolsRpcTransport.SkinSend=null;SkinRuntime.LocalSkin="selected";
        AuraToolsNetworkSession.PlayerIds=new[]{"host","guest"};
    }
}
