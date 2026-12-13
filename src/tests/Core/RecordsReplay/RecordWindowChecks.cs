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
        }
        finally{store.Close();world.Close();}
    }
}
