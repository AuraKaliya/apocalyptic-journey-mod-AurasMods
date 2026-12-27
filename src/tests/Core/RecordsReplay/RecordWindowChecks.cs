using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Records;
using Newtonsoft.Json.Linq;

namespace Aura.Services.Tests;

internal static partial class RecordsReplayChecks
{
    // Simulate the host after the adventure scope has closed, with no combat or GUI attached.
    private static void CheckRecordWindows(string folder)
    {
        CheckTemporaryReconnect(Path.Combine(folder,"restart"),false);
        CheckTemporaryReconnect(Path.Combine(folder,"resume"),true);
        CheckDurableReader(Path.Combine(folder,"durable"));
        var world=new RoundServices("record-window-tests",1,folder,Console.WriteLine);
        var network=world.NetworkActions;
        var store=new RecordStore(folder,Console.WriteLine);
        store.BeginRecording();
        try
        {
            network.SetServer(true);
            network.SetMembers(Player,new[]{Player,Ally,"departing"});
            var hello=NetworkCommandWire.Packet("hello");hello["client"]=NetworkCommandWire.NewNonce();
            network.ReceiveFromClient(new NetworkActionService.Sender(Ally,false,()=>true),NetworkCommandWire.Encode(hello),_=>{});
            string id=RecordJson.Key("network-adventure");
            var book=store.Open(Header(id),true);
            var late=new RecordObservation{Player=Player,AdventureId=id,BattleId=Battle,OperationId="selection",StepId="selected",
                Kind=RecordObservationKind.CardSelection,ObservedUtc=RecordJson.Stamp()};
            Require(!book.TryAttachInteraction(late),"a new record has no battle anchor");
            for(int i=1;i<=70;i++)
            {
                var fact=Fact(i,RecordEventKind.ActionSettled,"row-"+i);
                fact.AdventureId=id;
                book.Put(new ArchivedFact{Fact=fact,Audience=new[]{Player,Ally}});

            }
            Require(book.TryAttachInteraction(late)&&late.AfterSequence==9,"late private selection must stay in its own battle");
            Require(!book.TryAttachInteraction(new RecordObservation{Player=Ally,AdventureId=id,BattleId=Battle}),"another player cannot attach their private observation");
            object? Invoke(string name,params object[] args)=>typeof(AdventureRecordService)
                .GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(world.Records,args);
            void Request(string level,long head,string token,string run)=>
                Invoke("ReceiveWindowAck",new NetworkPeerMessage(network.CurrentMembership,Ally,
                    RecordJson.Encode(new[]{"records.request.v1",level,head.ToString(),token,run})));
            Request("Detailed",0,"",id);
            Invoke("DeliverClosure",book);
            IReadOnlyDictionary<string,string> Page()=>(IReadOnlyDictionary<string,string>)Invoke("Project",world.Scopes.Root,Ally)!;
            JObject At(int from,int to)
            {
                var page=Page();
                var info=JObject.Parse(page["archive"]);
                Require((long)info["First"]! ==from&&(long)info["Through"]! ==to&&(bool)info["Terminal"]!,
                    "terminal page "+from+"–"+to);
                return info;
            }
            NetworkPeerMessage Ack(JObject info,string? proof=null)=>new(network.CurrentMembership,Ally,RecordJson.Encode(new[]{
                id,(string)info["Window"]!,info["First"]!.ToString(),info["Through"]!.ToString(),proof??(string)info["Receipt"]!}));
            var first=At(1,32);
            Invoke("ReceiveWindowAck",Ack(first,"wrong-page"));
            var original=Ack(At(1,32));
            Invoke("ReceiveWindowAck",original);
            At(33,64);
            network.SetMembers(Player,new[]{Player,Ally});
            Invoke("ReceiveWindowAck",original);
            var rebound=At(33,64);
            Require((string?)rebound["Window"]!=(string?)first["Window"],"surviving member gets new generation while old receipt is refused");
            Invoke("ReceiveWindowAck",Ack(rebound));
            Invoke("ReceiveWindowAck",Ack(At(65,70)));
            Require(!Page().ContainsKey("archive"),"terminal delivery retired only after last authenticated receipt");
            Invoke("ReceiveWindowAck",new NetworkPeerMessage(network.CurrentMembership,Ally,RecordJson.Encode(new[]{"records.stop.v1",""})));
            Invoke("SyncRelay");

            // A host can open a transient contribution panel before any other reader asks for combat facts.
            network.SetMembers(Player,new[]{Player,Ally,"joining"});
            Page();
            void Set(string field,object value)=>typeof(AdventureRecordService).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(world.Records,value);
            Set("active",book);Set("nativeOrigin",true);Set("captureEnabled",false);book.BeginRelay();
            Set("temporaryBook",book);Set("temporaryCapture",true);Set("temporaryShared",true);
            var reader=Guid.NewGuid().ToString("N");
            long initialHead=book.Head;
            string priorId=RecordJson.Key("earlier-adventure");
            Request("Detailed",1000L,"",priorId);
            Require(book.Head==initialHead+1&&(long)Invoke("RequestedHead",id)! ==0L,"old adventure moved current relay cursor");
            Request("Basic",0L,reader,id);
            var transient=JObject.Parse(Page()["archive"]);
            Require(!(bool)transient["Terminal"]!&&(long)transient["First"]! ==1,"temporary local DPT blocked a guest");
            var guest=new RoundServices("window-guest",1,Path.Combine(folder,"guest"),Console.WriteLine);
            try
            {
                guest.Scopes.LocalPlayer=Other;guest.Scopes.Authority=()=>false;
                guest.Settings.RefreshProfile();
                var room=network.CurrentMembership;
                var membership=new NetworkMembership(room.RoomId,room.Generation,Player,Ally,room.Members,false);
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                typeof(NetworkActionService).GetProperty("CurrentMembership",flags)!.SetValue(guest.NetworkActions,membership);
                void GuestState(string key,object value)=>typeof(AdventureRecordService).GetField(key,flags)!.SetValue(guest.Records,value);
                GuestState("temporaryCapture",true);GuestState("temporaryGuest",true);GuestState("previewReader",reader);
                void ReceivePage(int expected)
                {
                    var payload=Page();
                    typeof(AdventureRecordService).GetMethod("Receive",flags)!.Invoke(guest.Records,new object[]{guest.Scopes.Root,payload});
                    var received=(RecordBook?)typeof(AdventureRecordService).GetField("replicaArchive",flags)!.GetValue(guest.Records);
                    var ack=typeof(AdventureRecordService).GetField("pendingAck",flags)!.GetValue(guest.Records);
                    Require(received!=null&&received.Head==book.Head&&received.Facts.Count==expected&&ack!=null,
                        "guest did not recover the complete visible range through "+expected);
                    Invoke("ReceiveWindowAck",Ack(JObject.Parse(payload["archive"])));
                }
                ReceivePage(32);
                Require((long)JObject.Parse(Page()["archive"])["First"]! ==33,"temporary reader can page without a disk write");
                ReceivePage(64);
                ReceivePage(71);
            }
            finally{guest.Close();}
            Request("Detailed",0L,"",id);
            var durable=JObject.Parse(Page()["archive"]);
            Require((long)durable["First"]! ==1&&(string?)durable["Window"]!=(string?)transient["Window"],
                "persistent reader inherited a transient acknowledgement");
            Invoke("ReceiveWindowAck",Ack(transient));
            Require((long)JObject.Parse(Page()["archive"])["First"]! ==1,"late temporary acknowledgement changed persistent reader");
            Invoke("EndTemporaryInternal",new object[]{null!});
            Require(Page().ContainsKey("archive")&&!book.PersistWrites,"closing the host DPT interrupted a guest or enabled host persistence");
        }
        finally{store.Close();world.Close();}
    }

    private static void CheckDurableReader(string folder)
    {
        var host=new RoundServices("record-host",1,Path.Combine(folder,"host"),Console.WriteLine);
        var guest=new RoundServices("record-guest",1,Path.Combine(folder,"guest"),Console.WriteLine);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var service=typeof(AdventureRecordService);
        void Set(RoundServices world,string name,object value)=>service.GetField(name,flags)!.SetValue(world.Records,value);
        object? Invoke(RoundServices world,string name,params object[] args)=>service.GetMethod(name,flags)!.Invoke(world.Records,args);
        System.Collections.IDictionary State(string name)=>(System.Collections.IDictionary)service.GetField(name,flags)!.GetValue(host.Records)!;
        IReadOnlyDictionary<string,string> Page()=>(IReadOnlyDictionary<string,string>)Invoke(host,"Project",host.Scopes.Root,Ally)!;
        void Request(){Set(guest,"nextRecordRequest",0L);Invoke(guest,"SendRecordRequests");}
        void Expire()
        {
            var reader=State("requested")[Ally]!;
            reader.GetType().GetField("Seen",flags)!.SetValue(reader,-9000L);
            Invoke(host,"SyncRelay");
        }
        void NoDelivery(string reason)=>Require(Page().Count==0&&!State("sent").Contains(Ally)&&
            !State("closingDelivery").Contains(Ally)&&!State("requested").Contains(Ally),reason);
        try
        {
            guest.Scopes.LocalPlayer=Other;guest.Scopes.Authority=()=>false;guest.Settings.RefreshProfile();
            Set(guest,"captureEnabled",false);Set(host,"captureEnabled",true);
            foreach(var world in new[]{host,guest})
                Set(world,"adventure",world.Scopes.Open(ScopeKind.Adventure,world.Scopes.Root,OwnerRef.System,Adventure));
            var server=host.NetworkActions;var client=guest.NetworkActions;
            server.SetServer(true);server.SetMembers(Player,new[]{Player,Ally});
            var sender=new NetworkActionService.Sender(Ally,false,()=>true);
            client.SetClient(json=>server.ReceiveFromClient(sender,json,frame=>client.ReceiveFromHost(frame)));
            client.Hello();client.Hello();
            var api=Ok(guest.Bind("AuraTools","DurableGuest").GetService<IRecordApi>());
            var prior=new RecordBook(Header(RecordJson.Key("previous")));
            var end=Fact(1,RecordEventKind.AdventureClosed,"closed");end.AdventureId=prior.Header.Adventure;end.BattleId="";
            prior.Put(new ArchivedFact{Fact=end,Audience=new[]{Player,Ally}});
            Set(host,"active",prior);Set(host,"nativeOrigin",true);
            Invoke(host,"DeliverClosure",prior);
            NoDelivery("an opted-out guest must not pin a completed adventure");

            string id=RecordJson.Key("second");
            var book=new RecordBook(Header(id));Set(host,"active",book);
            void Add(int seq,RecordEventKind kind=RecordEventKind.ActionSettled)
            {
                var fact=Fact(seq,kind,"step-"+seq,seq==41?"r1":null);
                fact.AdventureId=id;fact.BattleId=kind==RecordEventKind.AdventureClosed?"":Battle;
                book.Put(new ArchivedFact{Fact=fact,Audience=new[]{Player,Ally}});
            }
            for(int n=1;n<=40;n++)Add(n);
            server.ProjectionChanged("Records.Adventure");NoDelivery("no requested reader in the second adventure");
            Require(Ok(api.ListRecords()).Count==0,"disabled guest received durable history");
            Set(guest,"captureEnabled",true);Invoke(guest,"BeginPersonalReader");Request();
            var start=JObject.Parse(Page()["archive"]);
            Require((string?)start["Adventure"]==id&&(long)start["First"]! ==41&&Ok(api.QueryRecords(id,0)).Count==0,
                "mid-adventure enable imported an earlier session or backfilled disabled facts");
            Add(41,RecordEventKind.RoundOpened);
            for(int n=42;n<=80;n++)Add(n);
            server.ProjectionChanged("Records.Adventure");
            Require(Ok(api.QueryRecords(id,0,100)).Select(f=>f.Sequence).SequenceEqual(Enumerable.Range(41,32).Select(i=>(long)i)),
                "first durable page is not bounded by the enable step");
            Expire();NoDelivery("an expired reader still received retries");
            Request();
            Require((long)JObject.Parse(Page()["archive"])["First"]! ==41,"an advertised head skipped unconfirmed pages after reconnection");
            Invoke(guest,"SendPageAck");server.ProjectionChanged("Records.Adventure");
            Require((long)JObject.Parse(Page()["archive"])["First"]! ==73&&Ok(api.QueryRecords(id,0,100)).Count==40,
                "reconnected durable reader did not recover the tail");
            var part=Ok(((IAdventureEvidenceApi)api).ReadRunSummary(id)).Battles.Single();
            Require(part.Id==Battle&&part.StartedUtc==""&&part.Rounds==1&&
                Ok(api.GetCoverage(id)).Gaps.Any(g=>g.FromSequence==1&&g.ThroughSequence==40),
                "the partial battle disappeared or gained a fabricated start");
            Set(guest,"captureEnabled",false);Invoke(guest,"ApplyCaptureSwitch",false);
            NoDelivery("the guest's stop did not release outstanding pages");
            Add(81);Set(guest,"captureEnabled",true);Invoke(guest,"BeginPersonalReader");Request();
            Add(82,RecordEventKind.AdventureClosed);Invoke(host,"DeliverClosure",book);
            server.ProjectionChanged("Records.Adventure");
            Require(Ok(api.QueryRecords(id,80,10)).Single().Sequence==82&&State("closingDelivery").Contains(Ally),
                "resuming wrote a disabled step or failed to deliver the closure");
            Expire();NoDelivery("an expired terminal queue still holds the adventure");

            // A replacement client can have the same player ID without inheriting its recording choice.
            Request();Invoke(host,"DeliverClosure",book);
            Require(Page().ContainsKey("archive")&&State("closingDelivery").Contains(Ally),"missing old connection's pending terminal page");
            Set(guest,"captureEnabled",false); // the old connection vanished without sending a stop
            long generation=server.CurrentMembership.Generation;
            var replacement=new NetworkActionService.Sender(Ally,false,()=>true);
            int directories=0,recordFrames=0;
            client.SetClient(json=>server.ReceiveFromClient(replacement,json,frame=>
            {
                var packet=JObject.Parse(frame);
                if((string?)packet["type"]=="map")directories++;
                if((string?)packet["channel"]=="Records.Adventure"&&packet["body"]?.Type==JTokenType.String)recordFrames++;
                client.ReceiveFromHost(frame);
            }));
            client.Hello();client.Hello();
            Require(directories>=2&&server.CurrentMembership.Generation>generation&&recordFrames==0,
                "a replacement connection inherited its predecessor's recording subscription");
            NoDelivery("a new handshake retained the old reader's retries or terminal delivery");
            Set(guest,"captureEnabled",true);Request();
            Require(recordFrames>0&&(long)JObject.Parse(Page()["archive"])["First"]! ==82,
                "explicit resubscription failed to resume the reader's unconfirmed page on the new connection");
        }
        finally{guest.Close();host.Close();}
    }

    // Use real projection deltas. A second subscription in the same battle needs
    // the unchanged battle binding as well as its own fresh runtime window.
    private static void CheckTemporaryReconnect(string folder,bool resumePersonal)
    {
        var host=new RoundServices("relay-host",1,Path.Combine(folder,"host"),Console.WriteLine);
        var guest=new RoundServices("relay-guest",1,Path.Combine(folder,"guest"),Console.WriteLine);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        void Set(RoundServices world,string key,object value)=>
            typeof(AdventureRecordService).GetField(key,flags)!.SetValue(world.Records,value);
        ScopeRef Open(RoundServices world)
        {
            var run=world.Scopes.Open(ScopeKind.Adventure,world.Scopes.Root,OwnerRef.System,Adventure);
            var battle=world.Scopes.Open(ScopeKind.Battle,run,OwnerRef.System,Battle);
            Set(world,"adventure",run);Set(world,"battle",battle);Set(world,"captureEnabled",false);
            return battle;
        }
        try
        {
            guest.Scopes.LocalPlayer=Other;guest.Scopes.Authority=()=>false;guest.Settings.RefreshProfile();
            Open(host);var battle=Open(guest);
            var api=Ok(guest.Bind("AuraTools","TemporaryGuest").GetService<IRecordApi>());
            string id=RecordJson.Key("temporary-guest");
            var book=new RecordBook(Header(id));book.BeginRelay();
            void Add(int n,bool start)
            {
                var f=Fact(n,start?RecordEventKind.RoundOpened:RecordEventKind.ActionSettled,"row-"+n,n.ToString());
                f.AdventureId=id;f.BattleId=Battle;
                book.Put(new ArchivedFact{Fact=f,Audience=new[]{Player,Ally}});
            }
            for(int i=1;i<=42;i++)Add(i,i==1);
            var server=host.NetworkActions;var client=guest.NetworkActions;
            server.SetServer(true);server.SetMembers(Player,new[]{Player,Ally});
            Set(host,"active",book);Set(host,"nativeOrigin",true);Set(host,"battleId",Battle);Set(host,"relayActive",true);
            var sender=new NetworkActionService.Sender(Ally,false,()=>true);
            bool defer=false;var frames=new Queue<string>();
            client.SetClient(json=>server.ReceiveFromClient(sender,json,frame=>{
                if(defer)frames.Enqueue(frame);else client.ReceiveFromHost(frame);
            }));
            client.Hello();client.Hello(); // Receive the scope directory, then advertise the bound scopes.
            var guestRun=guest.Scopes.OfKind(ScopeKind.Adventure).Single();
            var personalHeader=Header(id);personalHeader.Perspective=Ally;
            var personal=((RecordStore)typeof(AdventureRecordService).GetField("store",flags)!.GetValue(guest.Records)!).Open(personalHeader,true);
            Set(guest,"active",personal);Set(guest,"replicaArchive",personal);
            var received=new List<long>();
            void Ack()
            {
                Set(guest,"nextAck",0L);
                typeof(AdventureRecordService).GetMethod("SendPageAck",flags)!.Invoke(guest.Records,null);
            }
            string Begin(int next)
            {
                defer=true;
                var token=Ok(api.BeginTemporaryDpt(battle,Other)).Id;
                Ok(api.SubscribeEvents(token,0,f=>received.Add(f.Sequence)));
                Require(!api.DeleteRecord(id,true).IsSuccess,"paused personal record stays protected while waiting for a temporary page");
                defer=false;
                while(frames.Count>0)client.ReceiveFromHost(frames.Dequeue());
                Ack();server.ProjectionChanged("Records.Adventure");Ack();
                var current=Ok(api.ReadCurrentRecord(battle,Other));
                Require(current.CurrentBattle==Battle&&current.LastSequence==0&&Ok(api.QueryRecords(token,0)).Count==0,
                    "same-battle guest has the current binding and no prior page at "+next);
                Add(next,true);server.ProjectionChanged("Records.Adventure");Ack();
                Require(Ok(api.QueryRecords(token,0)).Single().Sequence==next&&
                    Ok(api.QueryContributions(token,new ContributionRange(Battle))).Team.StartedRounds==1,
                    "guest starts with the first new round after the acknowledged tail");
                return token;
            }
            string prior=Begin(43);Ok(api.EndTemporaryDpt(battle,Other));
            var requests=(System.Collections.IDictionary)typeof(AdventureRecordService).GetField("requested",flags)!.GetValue(host.Records)!;
            Require(!requests.Contains(Ally),"a stopped temporary reader still requests relay data");
            Require(Ok(api.ReadCurrentRecord(guestRun,Other)).Id==id&&Ok(api.QueryRecords(id,0)).Count==0&&
                !api.DeleteRecord(id,true).IsSuccess,"manual stop restores the paused personal record without writing preview facts");
            if(resumePersonal)
            {
                // Keep the host recording during a quiet turn. Expire the previous reader
                // without a wall-clock sleep or an intervening change to the battle binding.
                Set(host,"captureEnabled",true);
                Ok(client.SendRecordWindow(Player,RecordJson.Encode(new[]{"records.request.v1","Basic","0",Guid.NewGuid().ToString("N"),id})));
                var previous=requests[Ally]!;
                previous.GetType().GetField("Seen",flags)!.SetValue(previous,-9000L);
                typeof(AdventureRecordService).GetMethod("SyncRelay",flags)!.Invoke(host.Records,null);
                Require(!requests.Contains(Ally),"the temporary reader expired while the host kept recording");
                Set(guest,"captureEnabled",true);
                Ok(client.SendRecordWindow(Player,RecordJson.Encode(new[]{"records.request.v1","Basic","0","",id})));
                Require(Ok(api.ReadCurrentRecord(battle,Other)).CurrentBattle==Battle&&!api.QueryRecords(prior,0).IsSuccess,
                    "resuming personal recording after expiry restores the unchanged battle binding");
                return;
            }
            Begin(44);
            Require(!api.QueryRecords(prior,0).IsSuccess&&received.SequenceEqual(new long[]{43,44}),
                "old guest handle and subscription expire before a same-battle restart");
            typeof(AdventureRecordService).GetMethod("CloseBattle",flags)!.Invoke(guest.Records,new object[]{battle});
            Require(Ok(api.ReadCurrentRecord(guestRun,Other)).Id==id&&Ok(api.QueryRecords(id,0)).Count==0&&
                !api.DeleteRecord(id,true).IsSuccess,"battle end restores the paused personal record and keeps deletion protection");
        }
        finally{guest.Close();host.Close();}
    }
}
