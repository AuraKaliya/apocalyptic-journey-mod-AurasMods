using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Shop;
using Aura.Core.Settings;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Networking.Tests
{
    public static partial class NetworkActionContractChecks
    {
        private static Result<Unit> Ok() => Result<Unit>.Success(Unit.Value);
        private static T Value<T>(Result<T> result) => result.IsSuccess ? result.Value : throw new InvalidOperationException(result.Error.Code + ": " + result.Error.Message);
        private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); Console.WriteLine("pass " + message); }
        private static void Error<T>(Result<T> result,CoreErrorCode error,string label) => Check(!result.IsSuccess && result.Error.Code == error,label);
        private static NetworkActionSpec Spec(string id,int version=1,NetworkInitiator initiator=NetworkInitiator.RoomMember) =>
            new NetworkActionSpec(id,version,ScopeKind.Lobby,initiator,"MemberValidation.v1","Apply.v1");

        private sealed class Peer
        {
            internal readonly ScopeCatalog Scopes;
            internal readonly OperationCoordinator Operations;
            internal readonly NetworkActionService Service;
            internal readonly SessionAccess Module;
            internal readonly INetworkActionApi Api;
            internal ScopeRef Lobby;
            internal Peer(string root,string name,bool host,int generation,Action<OperationId,int>? interrupt=null,Func<long>? projectionClock=null)
            {
                Scopes = new ScopeCatalog("runtime-"+name,generation,Console.WriteLine) {
                    Authority=()=>host,LocalPlayer=new OwnerRef(OwnerKind.Player,name) };
                Operations=new OperationCoordinator(Path.Combine(root,name),Console.WriteLine,interrupt);
                Service=new NetworkActionService(Scopes,Operations,Console.WriteLine,projectionClock);
                Module=new SessionAccess(Scopes,"AtlasA","First",Console.WriteLine);
                Api=Service.Bind(Module); Lobby=OpenLobby();
            }
            internal ScopeRef OpenLobby() => Scopes.Open(ScopeKind.Lobby,Scopes.Root,OwnerRef.System,"room");
            internal NetworkActionRequest<int> Request(string action,string intent,int value=1,string? target=null,IReadOnlyDictionary<string,long>? expected=null) =>
                new NetworkActionRequest<int>(action,1,Lobby,intent,value,target,expected);
        }
        private sealed class Link
        {
            private readonly Peer host,peer;
            internal bool Live=true,HoldCommand,DropReceipt,HoldProjection;
            internal int Refreshes,ThrowAtPart;
            internal readonly List<string> Commands=new List<string>();
            internal readonly List<string> Projections=new List<string>();
            internal readonly List<string> Consistency=new List<string>();
            internal Link(Peer host,Peer peer) { this.host=host;this.peer=peer; }
            internal void Connect()
            {
                peer.Service.SetClient(json=>{
                    var packet=JObject.Parse(json);
                    string? type=(string?)packet["type"];
                    // Caller-supplied actor data is never proof of membership or host authority.
                    if(type=="command"){packet["actor"]="host";packet["isHost"]=true;json=packet.ToString();Commands.Add(json);if(HoldCommand)return;}
                    if(type=="command-part")
                    {
                        Commands.Add(json);
                        if(ThrowAtPart==Commands.Count){ThrowAtPart=0;throw new IOException("Interrupted multipart send");}
                        if(HoldCommand)return;
                    }
                    if(type=="projection-refresh")Refreshes++;
                    if(type=="consistency-up"){packet["origin"]="host";json=packet.ToString();Consistency.Add(json);}
                    Deliver(json);
                });
                peer.Service.Hello();
            }
            internal void Deliver(string json)
            {
                var sender=new NetworkActionService.Sender(peer.Scopes.LocalPlayer.Id,ReferenceEquals(host,peer),()=>Live);
                host.Service.ReceiveFromClient(sender,json,reply=>{
                    if(DropReceipt&&(string?)JObject.Parse(reply)["type"]=="receipt")return;
                    if(HoldProjection&&(string?)JObject.Parse(reply)["type"]=="projection"){Projections.Add(reply);return;}
                    peer.Service.ReceiveFromHost(reply);
                });
            }
        }
        private sealed class Votes
        {
            internal int Count,Last;
            internal Action? DuringValidation;
            internal string? Handler;
            internal readonly List<string> Actors=new List<string>();
            internal NetworkActionRegistration Register(Peer host,SessionAccess holder,INetworkActionApi api,string id="Vote")
            {
                return Value(api.RegisterNetworkAction<int>(Spec(id), context=>{
                    if(!context.Scope.Equals(host.Lobby)||context.Payload<0)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Unknown vote.");
                    if(holder.CheckControl().IsSuccess)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Validator lacked a read-only guard.");
                    var nested=DuringValidation;DuringValidation=null;nested?.Invoke();
                    return Ok();
                },(write,context)=>{
                    var changed=host.Operations.StageMemory(holder,write,"votes.count",
                        ()=>context.Target=="last"&&Last!=0?Result<Unit>.Failure(CoreErrorCode.Conflict,"The last token was taken."):Ok(),
                        ()=>{Count++;if(context.Target=="last")Last++;Actors.Add(context.Player.Id);Handler=holder.Module.Value;},
                        currentRevision:()=>Count);
                    return changed.IsSuccess?Result<string>.Success(new JObject{["actualPlayer"]=context.Player.Id,["nextCount"]=Count+1}.ToString()):
                        Result<string>.Failure(changed.Error);
                }));
            }
        }
        private static NetworkActionRegistration Declare(INetworkActionApi api,NetworkActionSpec spec) =>
            Value(api.RegisterNetworkAction<int>(spec,_=>Ok(),(_,c)=>Result<string>.Success(new JObject{["host"]=c.IsHostPlayer}.ToString())));

        public static void Run(string root)
        {
            var host=new Peer(root,"host",true,8);
            var red=new Peer(root,"red",false,73);
            var blue=new Peer(root,"blue",false,304);
            var votes=new Votes();
            host.Service.SetServer(true);
            host.Service.SetMembers("host",new[]{"blue","red","host"});
            var hostLink=new Link(host,host);var redLink=new Link(host,red);var blueLink=new Link(host,blue);
            hostLink.Connect();redLink.Connect();blueLink.Connect();
            var journeyOrders=new List<string>();var journeyFrames=new List<string>();
            void Up(NetworkPeerMessage m)=>journeyOrders.Add(m.PlayerId+"/"+m.Payload);
            void Down(NetworkPeerMessage m)=>journeyFrames.Add(m.PlayerId+"/"+m.Payload);
            host.Service.JourneyReceived+=Up;
            blue.Service.JourneyReceived+=Down;
            Value(red.Service.SendJourney("host","ready"));
            Value(red.Service.SendJourney("blue","spoof"));
            Value(host.Service.SendJourney("blue","state"));
            Check(journeyOrders.SequenceEqual(new[]{"red/ready"})&&journeyFrames.SequenceEqual(new[]{"host/state"}),
                "world orders preserve authenticated origin and only host can send world frames");
            host.Service.JourneyReceived-=Up;blue.Service.JourneyReceived-=Down;
            CheckRecordProjection(host,red,blue);
            Check(!host.Lobby.Equals(red.Lobby)&&red.Service.CurrentMembership.RoomId==host.Service.CurrentMembership.RoomId,"different local scope IDs bind the same authenticated room");
            var first=votes.Register(host,host.Module,host.Api);
            var standby=new SessionAccess(host.Scopes,"AtlasA","Standby",Console.WriteLine);
            var standbyApi=host.Service.Bind(standby);
            Check(ReferenceEquals(first,votes.Register(host,standby,standbyApi)),"equivalent provider declarations share the registration");
            var conflict=standbyApi.RegisterNetworkAction<int>(Spec("Vote",2),_=>Ok(),(_,__)=>Result<string>.Success("true"));
            Error(conflict,CoreErrorCode.Conflict,"incompatible duplicate retains original");
            Declare(red.Api,Spec("Vote"));Declare(blue.Api,Spec("Vote"));
            var otherHost=new SessionAccess(host.Scopes,"AtlasB","First",Console.WriteLine);
            var otherHostApi=host.Service.Bind(otherHost);
            Check(Declare(otherHostApi,Spec("Vote")).Action=="AtlasB/Vote","second provider's local Vote coexists");
            Error(otherHostApi.UnregisterNetworkAction(first),CoreErrorCode.NotAuthorized,"foreign provider cannot unregister a saved handle");

            Value(host.Api.RegisterNetworkAction<string>(Spec("OwnerStep"), _=>Ok(),
                (_,c)=>NetworkCommandWire.TextReceipt(c.Payload)));
            Value(red.Api.RegisterNetworkAction<string>(Spec("OwnerStep"), _=>Ok(),
                (_,c)=>NetworkCommandWire.TextReceipt(c.Payload)));
            foreach (var id in new[] { "627b5a4e45ed1d4d80e29627f127e6131f5bba52eac915fd78b47e876e786441", "00123", "true" })
            {
                var command=new NetworkActionRequest<string>("AtlasA/OwnerStep",1,red.Lobby,"confirm/"+id,id);
                var ticket=Value(red.Api.SubmitNetworkAction(command));
                var receipt=Value(red.Api.GetNetworkResult(ticket));
                Check(receipt.Status==OperationStatus.Committed && receipt.ResultJson==Newtonsoft.Json.JsonConvert.ToString(id) &&
                      ReferenceEquals(ticket,Value(red.Api.SubmitNetworkAction(command))),
                      "host returns the original text ID as a JSON string and reuses the ticket on retry");
            }
            redLink.Commands.Clear();
            redLink.HoldCommand=true;blueLink.HoldCommand=true;
            var finalRed=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","red-last",target:"last")));
            var finalBlue=Value(blue.Api.SubmitNetworkAction(blue.Request("AtlasA/Vote","blue-last",target:"last")));
            Check(Value(red.Api.GetNetworkResult(finalRed)).Status==OperationStatus.Accepted,"ticket shows accepted before the host handles it");
            redLink.HoldCommand=false;blueLink.HoldCommand=false;
            votes.DuringValidation=()=>blueLink.Deliver(blueLink.Commands.Single());
            redLink.Deliver(redLink.Commands.Single());
            var won=Value(red.Api.GetNetworkResult(finalRed));var lost=Value(blue.Api.GetNetworkResult(finalBlue));
            Check(won.Status==OperationStatus.Committed&&won.Player?.Id=="red"&&won.Operation.HasValue&&
                (string?)JObject.Parse(won.ResultJson!)["actualPlayer"]=="red","host uses actual connection identity, returns authoritative business result");
            Check(lost.Status==OperationStatus.Rejected&&lost.Error?.Code==CoreErrorCode.Conflict&&lost.AdmissionSequence>won.AdmissionSequence&&votes.Last==1,
                "two queued claimants see the committed last item in admission order");
            Check(votes.Count==1&&votes.Actors.SequenceEqual(new[]{"red"}),"exactly one actual write ran");
            var same=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","red-last",target:"last")));
            Check(ReferenceEquals(same,finalRed)&&Value(red.Api.GetNetworkResult(same)).Operation.Equals(won.Operation)&&votes.Count==1,"equivalent local retry returns original receipt");
            Error(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","red-last",2,"last")),CoreErrorCode.Conflict,"same intent with new payload is rejected locally");
            var viewer=new SessionAccess(red.Scopes,"Observer","Window",Console.WriteLine);
            var viewerApi=red.Service.Bind(viewer);
            Error(viewerApi.GetNetworkResult(finalRed),CoreErrorCode.NotAuthorized,"another module cannot read a foreign ticket");
            var other=Value(viewerApi.SubmitNetworkAction(red.Request("AtlasA/Vote","red-last",2)));
            Check(Value(viewerApi.GetNetworkResult(other)).Error?.Code==CoreErrorCode.Conflict&&votes.Count==1,"host also rejects a different request under the original actor and intent");
            var stale=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","stale",expected:new Dictionary<string,long>{{"votes.count",0}})));
            var staleReceipt=Value(red.Api.GetNetworkResult(stale));
            Check(staleReceipt.Error?.Code==CoreErrorCode.StaleRevision&&staleReceipt.Error.CurrentRevision==1&&votes.Count==1,"authoritative revision is rechecked and returned with no partial write");
            var bad=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","negative",-1)));
            Check(Value(red.Api.GetNetworkResult(bad)).Error?.Code==CoreErrorCode.InvalidInput&&votes.Count==1,"provider validation refuses bad data");

            Declare(host.Api,Spec("HostOnly",1,NetworkInitiator.HostOnly));Declare(red.Api,Spec("HostOnly",1,NetworkInitiator.HostOnly));
            var guestDenied=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/HostOnly","admin")));
            Check(Value(red.Api.GetNetworkResult(guestDenied)).Error?.Code==CoreErrorCode.NotAuthorized,"guest claims cannot grant host-only authority");
            var hostAllowed=Value(host.Api.SubmitNetworkAction(host.Request("AtlasA/HostOnly","admin")));
            Check(Value(host.Api.GetNetworkResult(hostAllowed)).ResultJson=="{\"host\":true}","the actual host loopback is allowed");
            Error(red.Api.SubmitNetworkAction(red.Request("Missing/Vote","no-local-schema")),CoreErrorCode.CapabilityUnavailable,"undeclared local actions fail");
            Declare(red.Api,Spec("NotOnHost"));
            var missing=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/NotOnHost","missing-host")));
            Check(Value(red.Api.GetNetworkResult(missing)).Error?.Code==CoreErrorCode.CapabilityUnavailable,"host explicitly rejects an unknown action");
            Declare(host.Api,Spec("Version",2));Declare(red.Api,Spec("Version"));
            var wrong=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Version","wrong-version")));
            Check(Value(red.Api.GetNetworkResult(wrong)).Error?.Code==CoreErrorCode.UnsupportedVersion,"host checks registered payload version");

            redLink.DropReceipt=true;
            var pending=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","lost-reply")));
            Check(votes.Count==2&&Value(red.Api.GetNetworkResult(pending)).Status==OperationStatus.Accepted,"network loss does not undo the committed host write");
            redLink.DropReceipt=false;
            var retried=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","lost-reply")));
            Check(Value(red.Api.GetNetworkResult(retried)).Status==OperationStatus.Committed&&votes.Count==2,"lost reply is reissued without a second side effect");

            CheckChannels(host,red,blue,redLink);
            CheckSharedPresets(root,host,red,blue);
            CheckLostRejectionAfterDeparture(host,red,redLink);
            redLink.DropReceipt=true;
            var oldFact=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","old-fact")));
            redLink.DropReceipt=false;redLink.HoldCommand=true;
            var notAdmitted=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","never-admitted")));
            string oldWire=redLink.Commands.Last();redLink.HoldCommand=false;
            host.Scopes.Close(host.Lobby);host.Lobby=host.OpenLobby();red.Service.Hello();
            Error(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","stale-local")),CoreErrorCode.ScopeClosed,"host-first transition cannot bind the new host marker to the old local scene");
            redLink.Deliver(oldWire);
            Check(Value(red.Api.GetNetworkResult(notAdmitted)).Error?.Code==CoreErrorCode.ScopeClosed&&votes.Count==3,"unadmitted old scope command remains rejected after rollover");
            red.Scopes.Close(red.Lobby);red.Lobby=red.OpenLobby();red.Service.Hello();
            Check(Value(red.Api.RefreshNetworkResult(oldFact)).Status==OperationStatus.Committed&&votes.Count==3,"authenticated read-only query recovers an existing result after old scopes ended");
            host.Module.Close();
            var continued=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","remaining-holder")));
            Check(Value(red.Api.GetNetworkResult(continued)).Status==OperationStatus.Committed&&votes.Handler=="Standby","a live equivalent declaration survives module withdrawal");
            red.Scopes.Close(red.Lobby);red.Lobby=red.OpenLobby();red.Service.Hello();
            Error(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","stale-host")),CoreErrorCode.ScopeClosed,"client-first transition cannot reuse an old host marker");
            host.Scopes.Close(host.Lobby);host.Lobby=host.OpenLobby();red.Service.Hello();
            var reopened=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","new-scene")));
            Check(Value(red.Api.GetNetworkResult(reopened)).Status==OperationStatus.Committed,"fresh matching local and host scopes accept new work");
            var delayed=redLink.Commands.Last();
            host.Service.SetServer(false);host.Service.SetServer(true);host.Service.SetMembers("host",new[]{"host","red"});red.Service.Hello();
            int count=votes.Count;redLink.Deliver(delayed);
            Check(votes.Count==count,"an old room frame cannot write after host restart");
            red.Module.Close();Error(red.Api.GetNetworkResult(reopened),CoreErrorCode.ScopeClosed,"stale caller session cannot inspect another lifetime");
            viewer.Close();standby.Close();otherHost.Close();blue.Module.Close();
            red.Service.Close();blue.Service.Close();host.Service.Close();
            CheckNetworkRecovery(Path.Combine(root,"durable"));
            CheckMarketReplies(Path.Combine(root,"market"));
            CheckSnapshots(Path.Combine(root,"snapshots"));
        }

        private static void CheckMarketReplies(string root)
        {
            long clock=0;
            var host=new Peer(root,"host",true,8,projectionClock:()=>clock);
            var red=new Peer(root,"red",false,73,projectionClock:()=>clock);
            var guest=new Link(host,red);
            try
            {
                host.Scopes.Open(ScopeKind.Adventure,host.Lobby,OwnerRef.System,"run");
                var scope=red.Scopes.Open(ScopeKind.Adventure,red.Lobby,OwnerRef.System,"run");
                host.Service.SetServer(true);host.Service.SetMembers("host",new[]{"host","red","blue"});
                new Link(host,host).Connect();guest.Connect();red.Service.Hello();
                var spec=new NetworkActionSpec("Trade",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,"Check.v1","Deliver.v1");
                Declare(red.Api,spec);
                int deliveries=0;
                Value(host.Api.RegisterNetworkAction<int>(spec,c=>c.Payload<0?
                    Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for native save."):Ok(),(tx,c)=>{
                        var staged=host.Operations.StageMemory(host.Module,tx,"delivery",Ok,()=>{deliveries++;});
                        return staged.IsSuccess?Result<string>.Success("true"):Result<string>.Failure(staged.Error);
                    }));
                var room=red.Service.CurrentMembership;
                PersonalMarketService.MarketReceipt Submit(string intent,int value)
                {
                    var ticket=Value(red.Api.SubmitNetworkAction(new NetworkActionRequest<int>("AtlasA/Trade",1,scope,intent,value)));
                    Check(Value(red.Api.GetNetworkResult(ticket)).Status==OperationStatus.Accepted,"A lost market reply must stay pending.");
                    return new PersonalMarketService.MarketReceipt(ticket,room,scope,"run","profile",intent,TimeSpan.FromSeconds(-1),intent=="credited",intent,0);
                }
                guest.DropReceipt=true;
                var paid=Submit("paid",-1);var credited=Submit("credited",1);
                guest.DropReceipt=false;
                int sent=guest.Commands.Count;
                host.Service.SetMembers("host",new[]{"host","red"});
                var now=red.Service.CurrentMembership;
                Check(paid.Matches(now,scope,"run","profile","paid")&&credited.Matches(now,scope,"run","profile","credited")&&
                    Value(paid.Read(red.Api,now)).Status==OperationStatus.Rejected&&
                    Value(credited.Read(red.Api,now)).Status==OperationStatus.Committed&&
                    Value(credited.Read(red.Api,now)).Status==OperationStatus.Committed&&deliveries==1&&guest.Commands.Count==sent,
                    "Lost market receipts must recover both rejection and delivery without replaying a sale or grant.");
                red.Service.Hello();
                foreach(bool sale in new[]{false,true})
                {
                    string channel=sale?PersonalMarketService.SaleChannel:PersonalMarketService.PaymentChannel;
                    string key=sale?"sale":"active",intent=sale?"offer":"quote",state=sale?"Authorized":"AwaitingTruth";
                    var fields=new Dictionary<string,string>();string? replica=null;
                    using var source=PersonalMarketService.RegisterMarketProjection(host.Service,sale,
                        (s,actor)=>s.Kind==ScopeKind.Adventure&&actor=="red"?fields:new Dictionary<string,string>(),(_,_)=>{});
                    using var sink=PersonalMarketService.RegisterMarketProjection(red.Service,sale,
                        (_,_)=>new Dictionary<string,string>(),(s,rows)=>{if(s.Equals(scope))replica=rows[key];});
                    int held=guest.Projections.Count;
                    guest.HoldProjection=true;fields[key]=state;
                    var ticket=Value(red.Api.SubmitNetworkAction(new NetworkActionRequest<int>("AtlasA/Trade",1,scope,intent,1)));
                    host.Service.ProjectionChanged(channel);guest.HoldProjection=false;host.Service.ProjectionChanged(channel);
                    var recovery=new PersonalMarketService.MarketReceipt(ticket,now,scope,"run","profile",intent,TimeSpan.Zero,sale,intent,0);
                    Check(guest.Projections.Count==held+1&&replica==null&&Value(recovery.Read(red.Api,now)).Status==OperationStatus.Committed,
                        "Market fixture did not drop exactly one committed order projection.");
                    int refreshes=guest.Refreshes,before=guest.Commands.Count;
                    clock+=2*System.Diagnostics.Stopwatch.Frequency;
                    paid.Recover(red.Service,red.Api,TimeSpan.FromSeconds(4));
                    recovery.Recover(red.Service,red.Api,TimeSpan.Zero);
                    recovery.Recover(red.Service,red.Api,TimeSpan.FromSeconds(1));
                    recovery.Recover(red.Service,red.Api,TimeSpan.FromSeconds(2));
                    Check(replica==state&&guest.Refreshes==refreshes+1&&guest.Commands.Count==before,
                        "Missing market step was not restored from one member snapshot, or was resubmitted.");
                    recovery.Observe("profile",intent,state,0);
                    clock+=2*System.Diagnostics.Stopwatch.Frequency;
                    recovery.Recover(red.Service,red.Api,TimeSpan.FromSeconds(12));
                    Check(guest.Refreshes==refreshes+1,"Market recovery continued after the matching stage arrived.");
                    guest.HoldProjection=true;fields.Clear();host.Service.ProjectionChanged(channel);guest.HoldProjection=false;
                    Value(red.Service.RequestProjection(channel,scope));
                    Check(replica==null,"Empty market replacement retained a stale order.");
                }
            }
            finally{red.Module.Close();host.Module.Close();red.Service.Close();host.Service.Close();}
        }

        private static void CheckRecordProjection(Peer host,Peer red,Peer blue)
        {
            const string channel="Records.Adventure";
            int unrelated=0,received=0,other=0;
            using var idle=host.Service.RegisterMemberProjection("Unrelated",(scope,member)=>
                {unrelated++;return new Dictionary<string,string>();},(_,_)=>{});
            using var sender=host.Service.RegisterMemberProjection(channel,(scope,member)=>
                scope.Kind==ScopeKind.Runtime?new Dictionary<string,string>{{"archive","page-"+member}}:new Dictionary<string,string>(),(_,_)=>{});
            using var first=red.Service.RegisterMemberProjection(channel,(_,_)=>new Dictionary<string,string>(),(_,rows)=>
                {if(rows.TryGetValue("archive",out var row)&&row=="page-red")received++;});
            using var second=blue.Service.RegisterMemberProjection(channel,(_,_)=>new Dictionary<string,string>(),(_,rows)=>
                {if(rows.TryGetValue("archive",out var row)&&row=="page-blue")other++;});
            red.Service.Hello();blue.Service.Hello();
            unrelated=0;
            host.Service.ProjectionChanged(channel);
            Check(received==1&&other==1&&unrelated==0,"unchanged records do not replay or enumerate unrelated sources");
            host.Service.RetryMemberProjection(channel,"red");
            Check(received==2&&other==1&&unrelated==0,"lost record window retries only for its authenticated recipient");
            Check(!red.Service.RequestProjection(channel,red.Scopes.Root).IsSuccess,"An incremental-only source accepted replacement.");
            int applied=0,leaked=0;
            using var stock=host.Service.RegisterMemberProjection("Stock",(s,m)=>s.Kind==ScopeKind.Runtime?
                new Dictionary<string,string>{{"owner",m},{"item","delivered"}}:new Dictionary<string,string>(),(_,_)=>{},replace:(_,_)=>{});
            using var mine=red.Service.RegisterMemberProjection("Stock",(_,_)=>new Dictionary<string,string>(),(_,_)=>{},
                replace:(s,rows)=>{if(s.Equals(red.Scopes.Root)&&rows.Count==2&&rows["owner"]=="red"&&rows["item"]=="delivered")applied++;});
            using var theirs=blue.Service.RegisterMemberProjection("Stock",(_,_)=>new Dictionary<string,string>(),(_,_)=>{},replace:(_,_)=>leaked++);
            host.Service.ProjectionChanged("Stock");
            Check(red.Service.RequestProjection("Stock",red.Scopes.Root).IsSuccess&&applied==1&&leaked==0&&unrelated==0,
                "Committed stock could not recover a complete snapshot for only its original member.");
        }
        private static void CheckLostRejectionAfterDeparture(Peer host,Peer red,Link redLink)
        {
            var original=red.Service.CurrentMembership;
            redLink.DropReceipt=true;
            var ticket=Value(red.Api.SubmitNetworkAction(red.Request("AtlasA/Vote","lost-rejection",-1)));
            redLink.DropReceipt=false;
            int commands=redLink.Commands.Count;
            var poll=new NetworkReceiptPoll(ticket,original,TimeSpan.FromSeconds(-1));
            host.Service.SetMembers("host",new[]{"host","red"});
            var after=red.Service.CurrentMembership;
            Check(original.Members.Contains("blue")&&!after.Members.Contains("blue")&&after.Generation>original.Generation&&
                Value(poll.Read(red.Api,after)).Status==OperationStatus.Accepted,
                "A battle-bound read cannot follow a third member's departure.");
            NetworkMembership Other(string room,string owner,string hostId)=>
                new NetworkMembership(room,after.Generation,hostId,owner,new[]{owner,hostId},false);
            foreach(var foreign in new[]{Other("other","red","host"),Other(after.RoomId,"blue","host"),Other(after.RoomId,"red","blue")})
                Check(Value(poll.Read(red.Api,foreign,allowRosterChange:true)).Status==OperationStatus.Accepted,
                    "A durable receipt cannot be queried in another room or by a different party.");
            var decision=Value(poll.Read(red.Api,after,allowRosterChange:true));
            Check(poll.Matches(after)&&decision.Status==OperationStatus.Rejected&&decision.Error?.Code==CoreErrorCode.InvalidInput&&
                ReferenceEquals(ticket,decision.Ticket)&&redLink.Commands.Count==commands,
                "After another member leaves, a lost rejection is recovered on the original ticket without another command.");
        }

        private static void CheckChannels(Peer host,Peer red,Peer blue,Link redLink)
        {
            var hostSeen=new List<NetworkPeerMessage>();var redSeen=new List<NetworkPeerMessage>();var blueSeen=new List<NetworkPeerMessage>();
            host.Service.ConsistencyReceived+=hostSeen.Add;red.Service.ConsistencyReceived+=redSeen.Add;blue.Service.ConsistencyReceived+=blueSeen.Add;
            var room=red.Service.CurrentMembership;
            Check(room.Connected&&room.HostMember=="host"&&room.LocalMember=="red"&&room.Members.SequenceEqual(new[]{"blue","host","red"})&&
                room.Generation==blue.Service.CurrentMembership.Generation,"all endpoints share the authenticated roster and membership generation");
            Value(red.Service.SendConsistency("host","from-red"));Value(host.Service.SendConsistency("red","from-host"));
            Value(red.Service.SendConsistency("blue","direct-via-host"));
            Check(hostSeen.Single().PlayerId=="red"&&redSeen.Single().IsFromHost&&blueSeen.Single().PlayerId=="red"&&!blueSeen.Single().IsFromHost,
                "point-to-point and relayed packets preserve actual sender without exposing another recipient's body");
            string old=redLink.Consistency.Last();
            host.Service.SetMembers("host",new[]{"host","red","blue"});
            redLink.Deliver(old);
            Check(blueSeen.Count==1&&red.Service.CurrentMembership.Generation>room.Generation,"stale membership packets cannot cross the generation boundary");
            Error(red.Service.SendConsistency("stranger","private"),CoreErrorCode.SourceUnavailable,"unknown recipient is refused");
        }

        private static void CheckSharedPresets(string root,Peer host,Peer red,Peer blue)
        {
            (SettingsService Store,ISettingsApi Settings) Install(Peer peer)
            {
                var files=new SystemFileStore(Path.Combine(root,peer.Scopes.LocalPlayer.Id),peer.Operations);
                var service=new SettingsService(peer.Scopes,peer.Operations,files,Console.WriteLine);
                service.AttachNetwork(peer.Service);
                var settings=service.Bind(peer.Module);
                foreach(var spec in new[] {
                    new SettingSpec("Tint","Tint",SettingValueKind.Integer,"1"),
                    new SettingSpec("Budget","Budget",SettingValueKind.Integer,"1",SettingWriter.Host,minimum:0,maximum:10,requiredScope:ScopeKind.Lobby),
                    new SettingSpec("Limit","Limit",SettingValueKind.Integer,"1",SettingWriter.Host,requiredScope:ScopeKind.Lobby),
                    new SettingSpec("Hidden","Hidden",SettingValueKind.Integer,"1",SettingWriter.Host,visibleToOtherProviders:false),
                    new SettingSpec("Locked","Locked",SettingValueKind.Integer,"1",SettingWriter.Host,manageable:false)
                })Value(settings.RegisterSetting(spec));
                return(service,settings);
            }
            void Write(Peer peer,ISettingsApi api,string key,string json)
            {
                var op=peer.Operations.Bind(peer.Module);
                var snapshot=Value(api.GetEffectiveSetting(key,peer.Lobby));
                var tx=Value(op.BeginOperation(new OperationRequest(peer.Lobby,Guid.NewGuid().ToString("N"),peer.Scopes.LocalPlayer,"Write"))).Transaction!;
                Value(api.SetPlayerOverride(tx,key,snapshot.Revision,json));Value(op.Commit(tx));
            }
            var a=Install(host);var b=Install(red);var c=Install(blue);
            host.Service.Hello();red.Service.Hello();blue.Service.Hello();
            Write(host,a.Settings,"AtlasA/Budget","2");Write(host,a.Settings,"AtlasA/Hidden","9");
            Check(Value(b.Settings.GetEffectiveSetting("AtlasA/Budget",red.Lobby)).EffectiveJson=="2"&&
                Value(b.Settings.GetEffectiveSetting("AtlasA/Hidden",red.Lobby)).EffectiveJson=="1","authenticated projection delivers the public host value and excludes provider-private state");
            using var mixed=Value(b.Settings.PlanPresetImport(new PresetData(new[]{new PresetChange("AtlasA/Tint","5"),new PresetChange("AtlasA/Budget","7"),
                new PresetChange("AtlasA/Hidden","8"),new PresetChange("AtlasA/Locked","8")}),red.Lobby));
            var personal=new PresetGroupSelection(SettingWriter.Personal,new[]{"AtlasA/Tint"});
            var shared=new PresetGroupSelection(SettingWriter.Host,new[]{"AtlasA/Budget"});
            Check(mixed.Rows.Single(r=>r.Key=="AtlasA/Tint").Blocked==null&&mixed.Rows.Single(r=>r.Key=="AtlasA/Budget").RequiresHostRequest&&
                mixed.Rows.Single(r=>r.Key=="AtlasA/Locked").Blocked?.Code==CoreErrorCode.NotAuthorized&&
                mixed.Rows.Single(r=>r.Key=="AtlasA/Hidden").Blocked?.Code==CoreErrorCode.NotAuthorized,"preview separates local commits, host requests and blocked fields");
            var redOps=red.Operations.Bind(red.Module);
            var direct=Value(redOps.BeginOperation(new OperationRequest(red.Lobby,"direct-host",red.Scopes.LocalPlayer,"Local"))).Transaction!;
            Error(b.Settings.ApplyPreset(direct,mixed.Ref,shared),CoreErrorCode.NotAuthorized,"no local transaction can edit a guest's shared replica");
            Value(redOps.Cancel(direct,CancelReason.Requested));
            var local=Value(redOps.BeginOperation(new OperationRequest(red.Lobby,"personal-preset",red.Scopes.LocalPlayer,"Local"))).Transaction!;
            Value(b.Settings.ApplyPreset(local,mixed.Ref,personal));Value(redOps.Commit(local));
            var guestFiles=Directory.GetFiles(Path.Combine(root,"red"),"*.json",SearchOption.AllDirectories)
                .ToDictionary(p=>p,p=>Convert.ToBase64String(File.ReadAllBytes(p)));
            var ticket=Value(b.Settings.RequestSharedPreset(mixed.Ref,shared,"mixed-preset"));
            var receipt=Value(red.Api.GetNetworkResult(ticket));
            Check(receipt.Status==OperationStatus.Committed&&receipt.Player?.Id=="red"&&(long?)JObject.Parse(receipt.ResultJson!)["rows"]?[0]?["revision"]==2&&
                Value(a.Settings.GetEffectiveSetting("AtlasA/Budget",host.Lobby)).EffectiveJson=="7"&&
                Value(b.Settings.GetEffectiveSetting("AtlasA/Budget",red.Lobby)).EffectiveJson=="7"&&
                Value(c.Settings.GetEffectiveSetting("AtlasA/Budget",blue.Lobby)).EffectiveJson=="7","one authority transaction returns actual committed shared state and projects it to both clients");
            Check(Value(b.Settings.GetEffectiveSetting("AtlasA/Tint",red.Lobby)).EffectiveJson=="5"&&
                Value(a.Settings.GetEffectiveSetting("AtlasA/Tint",host.Lobby)).EffectiveJson=="1"&&
                Directory.GetFiles(Path.Combine(root,"red"),"*.json",SearchOption.AllDirectories).Length==guestFiles.Count&&
                guestFiles.All(pair=>Convert.ToBase64String(File.ReadAllBytes(pair.Key))==pair.Value),"shared request leaves personal settings and all persisted guest JSON bytes unchanged");
            var replay=Value(b.Settings.RequestSharedPreset(mixed.Ref,shared,"mixed-preset"));
            Check(Value(red.Api.GetNetworkResult(replay)).Operation.Equals(receipt.Operation)&&
                Value(a.Settings.GetEffectiveSetting("AtlasA/Budget",host.Lobby)).Revision.Value==2,"retrying a shared group returns its original result");
            using var race=Value(b.Settings.PlanPresetImport(new PresetData(new[]{new PresetChange("AtlasA/Budget","8"),new PresetChange("AtlasA/Limit","3")}),red.Lobby));
            Write(host,a.Settings,"AtlasA/Budget","4");
            var stale=Value(b.Settings.RequestSharedPreset(race.Ref,new PresetGroupSelection(SettingWriter.Host,new[]{"AtlasA/Budget","AtlasA/Limit"}),"race-preset"));
            Check(Value(red.Api.GetNetworkResult(stale)).Error?.CurrentRevision==3&&
                Value(a.Settings.GetEffectiveSetting("AtlasA/Limit",host.Lobby)).EffectiveJson=="1"&&
                Value(b.Settings.GetEffectiveSetting("AtlasA/Tint",red.Lobby)).EffectiveJson=="5","stale shared group applies no fields while the successful personal group stays committed");
            var forged=new SettingsService.SharedPatch{Fields=new[]{new SettingsService.SharedField{Key="AtlasA/Hidden",Revision=0,Json="3"}}};
            var attempted=Value(red.Api.SubmitNetworkAction(new NetworkActionRequest<SettingsService.SharedPatch>("Core/Settings/ApplyPreset.Lobby",1,red.Lobby,"private-field",forged)));
            Check(Value(red.Api.GetNetworkResult(attempted)).Error?.Code==CoreErrorCode.NotAuthorized&&
                Value(a.Settings.GetEffectiveSetting("AtlasA/Hidden",host.Lobby)).EffectiveJson=="9","host itself rejects private fields even if a guest bypasses its preview");
            var seen=new List<string>();
            using var observe=Value(c.Settings.ObserveSettings(blue.Lobby,rows=>seen.Add(
                rows.Single(r=>r.Key=="AtlasA/Budget").EffectiveJson+"/"+rows.Single(r=>r.Key=="AtlasA/Limit").EffectiveJson)));
            using var paired=Value(b.Settings.PlanPresetImport(new PresetData(new[]{new PresetChange("AtlasA/Budget","5"),new PresetChange("AtlasA/Limit","8")}),red.Lobby));
            var pairedTicket=Value(b.Settings.RequestSharedPreset(paired.Ref,new PresetGroupSelection(SettingWriter.Host,new[]{"AtlasA/Budget","AtlasA/Limit"}),"paired"));
            Check(Value(red.Api.GetNetworkResult(pairedTicket)).Status==OperationStatus.Committed&&seen.Contains("5/8")&&
                seen.All(s=>s=="4/1"||s=="5/8"),"spectator observers see only whole old or new multi-field shared groups");
            a.Store.Close();b.Store.Close();c.Store.Close();
        }

        private static void CheckNetworkRecovery(string root)
        {
            var host=new Peer(root,"host",true,2,(_,index)=>{if(index==0)throw new IOException("Interrupted after the first real destination write.");});
            var client=new Peer(root,"client",false,7);
            string data=Path.Combine(root,"host");
            host.Service.SetServer(true);host.Service.SetMembers("host",new[]{"host","client"});new Link(host,client).Connect();
            var fileApi=new SystemFileStore(data,host.Operations).Bind(host.Module);
            Value(fileApi.RegisterSystemFile(new SystemFileSchema("NetworkLedger",1,new[]{new SystemFileField("count",FileValueKind.Integer)})));
            var team=new OwnerRef(OwnerKind.Team,"party");
            var first=Value(fileApi.CreateSystemFile(new SystemFileId("NetworkLedger","first",team),"{\"count\":1}"));
            var second=Value(fileApi.CreateSystemFile(new SystemFileId("NetworkLedger","second",team),"{\"count\":1}"));
            Value(host.Api.RegisterNetworkAction<int>(Spec("Persist"),_=>Ok(),(write,c)=>{
                foreach(var file in new[]{first,second})
                {
                    var revision=Value(fileApi.ReadSystemFile(file)).Revision;
                    var save=fileApi.SaveSystemFile(write,file,revision,"{\"count\":2}");
                    if(!save.IsSuccess)return Result<string>.Failure(save.Error);
                }
                return Result<string>.Success("true");
            }));
            Declare(client.Api,Spec("Persist"));
            var pending=Value(client.Api.GetNetworkResult(Value(client.Api.SubmitNetworkAction(client.Request("AtlasA/Persist","durable-intent")))));
            Check(pending.Status==OperationStatus.NeedsReconciliation&&pending.Operation.HasValue,"an interrupted two-file shared action reports its original operation ID");
            var journal=new OperationJournal(data,Console.WriteLine,null);
            string op=pending.Operation!.Value.Value;
            var record=journal.Read(op)!;
            string one=Path.Combine(data,record.Steps[0].Target),two=Path.Combine(data,record.Steps[1].Target);
            string before=AtomicFileStore.Fingerprint(two);var originalWrite=File.GetLastWriteTimeUtc(one);
            Check(AtomicFileStore.Fingerprint(one)==record.Steps[0].After&&before==record.Steps[1].Before,"real participant files show exactly one executed write at interruption");
            client.Module.Close();host.Module.Close();client.Service.Close();host.Service.Close();
            var scopes=new ScopeCatalog("new-runtime",44,Console.WriteLine){LocalPlayer=new OwnerRef(OwnerKind.Player,"host")};
            bool authority=false,recovery=false;
            scopes.Authority=()=>authority;scopes.RecoveryAuthority=()=>recovery;
            var next=new NetworkActionService(scopes,new OperationCoordinator(data,Console.WriteLine),Console.WriteLine);
            next.RecoverAuthorized();next.SetServer(true);next.SetMembers("host",new[]{"host"});next.RecoverAuthorized();
            authority=true;next.RecoverAuthorized();recovery=true;scopes.ProfileReady=false;next.RecoverAuthorized();
            Check(AtomicFileStore.Fingerprint(two)==before&&journal.Read(op)!.Pending,"guest, unidentified profile and unconfirmed host authority cannot repair the shared ledger");
            scopes.ProfileReady=true;scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"another-host");
            next.SetMembers("another-host",new[]{"another-host"});next.RecoverAuthorized();
            Check(AtomicFileStore.Fingerprint(two)==before&&journal.Read(op)!.Pending,"another fully authorized host profile cannot repair the original host's durable ledger");
            scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"host");next.SetMembers("host",new[]{"host"});next.RecoverAuthorized();
            var finished=journal.Read(op)!;
            Check(finished.Status==OperationStatus.Committed&&AtomicFileStore.Fingerprint(two)==record.Steps[1].After&&File.GetLastWriteTimeUtc(one)==originalWrite,
                "confirmed authority reconciles the same network operation and writes only its missing participant");
            next.Close();
        }
    }
}
