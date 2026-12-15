using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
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
        var world=new RoundServices("record-window-tests",1,folder,Console.WriteLine);
        var network=world.NetworkActions;
        var store=new RecordStore(folder,Console.WriteLine);
        store.BeginRecording();
        try
        {
            network.SetServer(true);
            network.SetMembers(Player,new[]{Player,Ally,"departing"});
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
            var rebound=At(1,32);
            Require((string?)rebound["Window"]!=(string?)first["Window"],"surviving member gets new generation while old receipt is refused");
            Invoke("ReceiveWindowAck",Ack(rebound));
            Invoke("ReceiveWindowAck",Ack(At(33,64)));
            Invoke("ReceiveWindowAck",Ack(At(65,70)));
            Require(!Page().ContainsKey("archive"),"terminal delivery retired only after last authenticated receipt");

            // A host can open a transient contribution panel before any other reader asks for combat facts.
            network.SetMembers(Player,new[]{Player,Ally,"joining"});
            Page();
            void Set(string field,object value)=>typeof(AdventureRecordService).GetField(field,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(world.Records,value);
            Set("active",book);Set("nativeOrigin",true);Set("captureEnabled",false);book.BeginRelay();
            Set("temporaryBook",book);Set("temporaryCapture",true);Set("temporaryShared",true);
            var reader=Guid.NewGuid().ToString("N");
            long initialHead=book.Head;
            string priorId=RecordJson.Key("earlier-adventure");
            Invoke("AcceptRecordRequest",Ally,"Detailed",1000L,"",priorId);
            Require(book.Head==initialHead+1&&(long)Invoke("RequestedHead",id)! ==0L,"old adventure moved current relay cursor");
            Invoke("AcceptRecordRequest",Ally,"Basic",0L,reader,id);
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
            Invoke("AcceptRecordRequest",Ally,"Detailed",0L,"",id);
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
}
