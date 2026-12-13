using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.SharedInventory;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Newtonsoft.Json.Linq;

namespace Aura.Adventure.Tests
{
    public static class SharedInventoryContractChecks
    {
        private static T Take<T>(Result<T> x)=>x.IsSuccess?x.Value:throw new InvalidOperationException(x.Error.Code+" "+x.Error.Message);
        private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);Console.WriteLine("pass "+message);}
        private static string ClaimId(NetworkActionReceipt receipt)=>((string?)JObject.Parse(receipt.ResultJson!)["claimId"])!;
        private sealed class Native:ISharedFoodHost
        {
            public string Player {get;}
            public string HostSave {get;set;}="save-01";
            public int RestWindow {get;set;}=10;
            internal readonly List<StockItem> Items=new List<StockItem>();
            internal readonly Dictionary<string,string> Marks=new Dictionary<string,string>();
            internal int Health=10,Maximum=50,Removals,Meals;
            internal bool BreakAfterBenefit;
            internal Native(string id)=>Player=id;
            public IReadOnlyList<StockItem> ReadStock()=>Items.ToArray();
            public Result<Unit> Remove(StockItem item,string recipient)
            {if(Items.RemoveAll(i=>i.Id==item.Id)!=1)throw new Exception("missing native stock");Removals++;return Result<Unit>.Success(Unit.Value);}
            public MealVitals ReadVitals()=>new MealVitals(Health,Maximum,false);
            public string? ReadMark(string key)=>Marks.TryGetValue(key,out var text)?text:null;
            public void Mark(string key,string receipt){if(BreakAfterBenefit)throw new IOException("simulated missing proof");Marks[key]=receipt;}
            public void Apply(StockItem item,string receiver){Check(receiver==Player,"the target received its own effect");Meals++;Health+=5;Maximum+=item.Max;}
            internal StockItem Add(string id){var item=new StockItem{Id=id,Definition="food_1",Name="real food",Hp=0,Max=1};Items.Add(item);return item;}
        }
        private sealed class Peer
        {
            internal readonly ScopeCatalog Scopes;internal readonly NetworkActionService Net;internal readonly SharedInventoryService Shared;
            internal readonly SessionAccess Module;internal readonly ISharedInventoryApi Api;internal readonly ScopeRef Adventure;internal readonly Native Host;
            internal Peer(string root,Native native,bool authority,int generation)
            {
                Host=native;string name=native.Player;var directory=Path.Combine(root,name);
                Scopes=new ScopeCatalog("runtime-"+name,generation,Console.WriteLine){Authority=()=>authority,LocalPlayer=new OwnerRef(OwnerKind.Player,name)};
                var ops=new OperationCoordinator(directory,Console.WriteLine);Net=new NetworkActionService(Scopes,ops,Console.WriteLine);
                Shared=new SharedInventoryService(Scopes,ops,Net,directory,Console.WriteLine,native);Module=new SessionAccess(Scopes,authority?"AtlasA":"AtlasB","Shared",Console.WriteLine);
                Api=Shared.Bind(Module);Adventure=Scopes.Open(ScopeKind.Adventure,Scopes.Root,OwnerRef.System,"adventure");
            }
            internal void Stop(){Shared.Close();Net.Close();Module.Close();Scopes.Close(Adventure);}
            internal void Tick()=>Net.FrameTick();
        }
        private sealed class Pair
        {
            internal readonly Peer Host,Guest;
            internal Pair(string root,Native host,Native guest,int generation)
            {
                Host=new Peer(root,host,true,generation);Guest=new Peer(root,guest,false,generation+1);
                Host.Net.SetServer(true);Host.Net.SetMembers(host.Player,new[]{host.Player,guest.Player});
                Join(Host);Join(Guest);Pump();
            }
            private void Join(Peer peer)
            {
                peer.Net.SetClient(packet=>Host.Net.ReceiveFromClient(new NetworkActionService.Sender(peer.Host.Player,ReferenceEquals(peer,Host),()=>true),packet,peer.Net.ReceiveFromHost));peer.Net.Hello();
            }
            internal void Pump(){for(int i=0;i<3;i++){Host.Net.Hello();Guest.Net.Hello();Host.Tick();Guest.Tick();}}
            internal void Stop(){Guest.Stop();Host.Stop();}
            internal NetworkActionReceipt Request(Peer peer,SharedInventorySnapshot view,string[] ids,string intent,OwnerRef? beneficiary=null)
            {var ticket=Take(peer.Api.Claim(view,ids,beneficiary??peer.Module.LocalPlayer,intent));return Take(peer.Api.GetResult(ticket));}
        }
        public static void Run(string root)
        {
            var host=new Native("host");var guest=new Native("guest");host.Add("last-food");
            var pair=new Pair(root,host,guest,10);var h=pair.Host;var g=pair.Guest;
            var hostView=Take(h.Api.GetInventory(h.Adventure,ISharedInventoryApi.NativeFood));var guestView=Take(g.Api.GetInventory(g.Adventure,ISharedInventoryApi.NativeFood));
            Check(hostView.Items.Single().InstanceId==guestView.Items.Single().InstanceId&&hostView.Generation==guestView.Generation,"both processes project the same host instances and generation");
            var impersonated=pair.Request(g,guestView,new[]{"last-food"},"foreign",h.Module.LocalPlayer);
            Check(impersonated.Error?.Code==CoreErrorCode.NotAuthorized&&host.Removals==0,"a guest cannot assign another player's meal");
            var first=pair.Request(g,guestView,new[]{"last-food"},"race");var second=pair.Request(h,hostView,new[]{"last-food"},"also-race");
            Check(first.Status==OperationStatus.Committed&&second.Error?.Code==CoreErrorCode.SourceUnavailable&&host.Removals==1,"only the first authenticated request consumes the last item");
            var original=ClaimId(first);pair.Pump();var delivery=Take(g.Api.GetClaim(g.Adventure,original));
            Check(delivery.Beneficiary.Id=="guest"&&delivery.Items.Single().StockRemoved&&delivery.Items.Single().State==SharedClaimState.Delivered&&
                delivery.Items.Single().Before?.Health==10&&delivery.Items.Single().After?.Health==15&&guest.Meals==1&&host.Meals==0,"separate native beneficiary and stock evidence");
            var replay=pair.Request(g,guestView,new[]{"last-food"},"race");Check(replay.Operation.Equals(first.Operation)&&replay.AdmissionSequence==first.AdmissionSequence&&guest.Meals==1,"retransmission returns the original admission and outcome");
            var items=new[]{new SharedItem("unique","reward_x","Mode entitlement")};var catalog=Take(h.Api.RegisterStock(h.Adventure,"Rewards",items));
            var sibling=new SessionAccess(h.Scopes,"AtlasA","Other",Console.WriteLine);var secondMod=h.Shared.Bind(sibling);Take(secondMod.RegisterStock(h.Adventure,"Rewards",items));
            Check(!secondMod.RegisterStock(h.Adventure,"Rewards",new[]{new SharedItem("changed","reward_x","x")}).IsSuccess,"different stock declaration stays in conflict");
            Check(!h.Api.UpdateStock(catalog,"Rewards",new[]{new SharedItem("changed","reward_x","x")}).IsSuccess,"an independent module still holding a definition blocks a unilateral update");
            Take(secondMod.WithdrawStock(h.Adventure,"Rewards"));
            var awarded=pair.Request(h,catalog,new[]{"unique"},"assign",g.Module.LocalPlayer);pair.Pump();
            Check(Take(g.Api.GetClaim(g.Adventure,ClaimId(awarded))).Items.Single().State==SharedClaimState.Delivered&&Take(g.Api.GetInventory(g.Adventure,catalog.Stock)).Items.Count==0,"shared entitlement is owned once by the chosen beneficiary");
            var latest=Take(h.Api.GetInventory(h.Adventure,catalog.Stock));var revised=Take(h.Api.UpdateStock(latest,"Rewards",items.Concat(new[]{new SharedItem("two","reward_y","extra")}).ToArray()));
            Check(revised.Items.Select(i=>i.InstanceId).SequenceEqual(new[]{"two"})&&revised.Generation!=latest.Generation,"editing an owned stock preserves each earlier transfer");
            var stale=pair.Request(h,latest,new[]{"two"},"old-generation");Check(stale.Error?.Code==CoreErrorCode.ScopeClosed,"a prior generation cannot select revised stock");
            var partial=pair.Request(h,revised,new[]{"missing","two"},"batch");var partialRows=Take(h.Api.GetClaim(h.Adventure,ClaimId(partial))).Items;
            Check(partialRows.Select(p=>p.State).SequenceEqual(new[]{SharedClaimState.Rejected,SharedClaimState.Delivered})&&partialRows.Count(p=>p.StockRemoved)==1,"each batch item has its own observed delivery and rejection");
            host.Add("after-disconnect");pair.Pump();var oldView=Take(g.Api.GetInventory(g.Adventure,ISharedInventoryApi.NativeFood));
            var accepted=pair.Request(g,oldView,new[]{"after-disconnect"},"disconnect");Check(guest.Meals==1,"a disconnected beneficiary has no invented local result");
            var pending=ClaimId(accepted);pair.Stop();sibling.Close();
            pair=new Pair(root,host,guest,20);h=pair.Host;g=pair.Guest;
            Check(guest.Meals==2&&Take(g.Api.GetClaim(g.Adventure,pending)).Items.Single().State==SharedClaimState.Delivered&&host.Removals==2,"re-open only completes the unpaid beneficiary component");
            Check(!g.Api.Claim(oldView,new[]{"after-disconnect"},g.Module.LocalPlayer,"old-room").IsSuccess,"an old adventure receipt cannot authorize a new action");
            var again=Take(h.Api.RegisterStock(h.Adventure,"Rewards",items.Concat(new[]{new SharedItem("two","reward_y","extra")}).ToArray()));Check(again.Items.Count==0,"re-registration cannot recreate a granted shared entitlement");
            host.Add("uncertain");pair.Pump();guest.BreakAfterBenefit=true;
            var uncertain=pair.Request(g,Take(g.Api.GetInventory(g.Adventure,ISharedInventoryApi.NativeFood)),new[]{"uncertain"},"uncertain");pair.Pump();
            Check(Take(h.Api.GetClaim(h.Adventure,ClaimId(uncertain))).Items.Single().State==SharedClaimState.NeedsReconciliation&&guest.Meals==3,"native benefit without a matching save marker stays uncertain");
            pair.Stop();string priorKey="Aura.Core.SharedInventory."+SharedLedger.Key(SharedLedger.Key("host","save-01"),"guest",original,"last-food");
            var originalMark=guest.Marks[priorKey];Check(guest.Marks.Remove(priorKey),"the fixture removed the original save marker to reproduce native save rollback");guest.Health=41;
            pair=new Pair(root,host,guest,30);Check(guest.Meals==3&&host.Removals==3&&guest.Health==41,"unrelated later health changes cannot mint another shared meal");
            var pendingAfterRollback=Take(pair.Host.Api.GetClaim(pair.Host.Adventure,original)).Items.Single();
            Check(pendingAfterRollback.State==SharedClaimState.NeedsReconciliation&&pendingAfterRollback.Before?.Health==10&&pendingAfterRollback.After?.Health==15,
                "a rolled-back native beneficiary save is distinguished from its original confirmed receipt");
            guest.Marks[priorKey]=originalMark;pair.Pump();var restored=Take(pair.Host.Api.GetClaim(pair.Host.Adventure,original)).Items.Single();
            Check(restored.State==SharedClaimState.Delivered&&restored.Before?.Health==10&&restored.After?.Health==15&&guest.Meals==3&&guest.Health==41,
                "restoring the original native beneficiary marker proves the original receipt again without applying any benefit");pair.Stop();
            var ledger=new SharedLedger(Path.Combine(root,"writer-test"));var one=ledger.Open("same","host");var staleBook=ledger.Open("same","host");one.Declarations.Add("A","1");ledger.Write(one);
            bool blocked=false;try{staleBook.Declarations.Add("B","2");ledger.Write(staleBook);}catch(IOException){blocked=true;}
            Check(blocked&&ledger.Open("same","host").Declarations.Keys.SequenceEqual(new[]{"A"}),"an old host writer cannot overwrite an admitted claim book");
        }
    }
}
