using System;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Core.Companions;
using Newtonsoft.Json.Linq;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;

namespace Aura.Companions.Tests
{
    internal static class CaptureCollectionChecks
    {
        private static T Take<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
        private static void Check(bool test,string label){if(!test)throw new Exception(label);Console.WriteLine("pass "+label);}
        internal static void Run(string root)
        {
            var scopes=new ScopeCatalog("capture",1,Console.WriteLine){LocalPlayer=new OwnerRef(OwnerKind.Player,"A")};
            var ops=new OperationCoordinator(root,Console.WriteLine);var files=new SystemFileStore(root,ops);var service=new CompanionCollectionService(scopes,files,ops,Console.WriteLine);
            var a=new SessionAccess(scopes,"AtlasA","Collection",Console.WriteLine);var b=new SessionAccess(scopes,"AtlasB","Inspector",Console.WriteLine);var ca=service.Bind(a);var cb=service.Bind(b);
            var rules=new Aura.Core.Content.Catalog.AdventureInventory();
            Check(!rules.Register(a,new[]{"AtlasB_Partner"}).IsSuccess&&rules.Register(a,new[]{"AtlasA_Partner"}).IsSuccess&&
                rules.Register(a,new[]{"AtlasA_Partner"}).IsSuccess&&!rules.Register(a,new[]{"AtlasA_Other"}).IsSuccess,
                "adventure grants require the provider, allow the same declaration and reject a conflict");
            scopes.ProfileReady=false;var registration=Take(ca.RegisterCollection(new CompanionCollectionDefinition("Creature",1,1)));string book=registration.Collection;
            Check(!ca.GetCollection(book).IsSuccess,"declarations can load before an identified player while private data waits for its owner");scopes.ProfileReady=true;var issued=Take(ca.GetCollection(book));
            var reserve=Take(service.Reserve(a.LocalPlayer,book,"op-1","first-room/e0/1","AtlasA/Fox",issued.Revision));Check(reserve.State==CaptureFileState.Reserved&&reserve.FileRevision.Value>0,"capacity preflight creates a verifiable on-disk reservation");
            var full=Take(cb.GetCollection(book));Check(full.ReservedSlots==1&&full.Individuals.Count==0,"reserved slots are not reported as owned individuals");
            var refused=service.Reserve(a.LocalPlayer,book,"op-2","first-room/e1/1","AtlasA/Fox",full.Revision);
            Check(!refused.IsSuccess&&CompanionCaptureService.PermanentCaptureFailure("reserve",refused.Error),
                "full collection refuses a different capture before RNG admission");
            var translated=new CoreError(refused.Error.Code,"No free slot",refused.Error.FieldPath,null,null);
            Check(CompanionCaptureService.PermanentCaptureFailure("reserve",translated)&&
                !CompanionCaptureService.PermanentCaptureFailure("settle",translated)&&
                !CompanionCaptureService.PermanentCaptureFailure("reserve",new CoreError(CoreErrorCode.Conflict,"收藏已满，尚未掷骰。")),
                "capacity classification depends on stage and field, never translated presentation");
            var alias=service.Reserve(a.LocalPlayer,book,"op-1","first-room/e9/4","AtlasA/Fox",full.Revision);Check(!alias.IsSuccess&&alias.Error.Code==CoreErrorCode.Conflict,"a retransmitted intent cannot change the target generation");
            var cancelled=Take(service.ApplyDecision(a.LocalPlayer,book,"op-1","first-room/e0/1","AtlasA/Fox",false));Check(cancelled.State==CaptureFileState.Released,"failed host roll releases the original slot");
            var next=Take(service.Reserve(a.LocalPlayer,book,"op-2","first-room/e1/1","AtlasA/Fox",Take(cb.GetCollection(book)).Revision));
            var order=new CaptureOrder
            {
                Id=next.Capture,Player=next.Owner.Id,Collection=book,Target=next.TargetGeneration,Individual=next.Individual,
                Species="AtlasA/Fox",Save=CaptureLedger.Key("first-room","adventure"),CarryCapacity=registration.CarryCapacity,
                Work="individual",Passed=true
            };
            var premature=service.CompleteSettlement(a.LocalPlayer,order);
            Check(!premature.IsSuccess&&premature.Error.Code==CoreErrorCode.NeedsReconciliation,
                "a reservation alone cannot be settled as a captured individual");
            var pending=Take(service.PrepareIndividual(a.LocalPlayer,order));
            var held=Take(cb.GetIndividual(book,next.Individual));
            Check(pending.State==CaptureFileState.AwaitingWorld&&pending.Individual==next.Individual&&held.OriginalCapture==order.Id&&
                !held.IsSettled&&held.OriginalCarrySlot==null&&pending.FileRevision.Value>next.FileRevision.Value,
                "an individually saved capture awaits world retirement without a deployed slot");
            service.Close();a.Close();b.Close();var nextScopes=new ScopeCatalog("fresh",10,Console.WriteLine){LocalPlayer=new OwnerRef(OwnerKind.Player,"A")};var newOps=new OperationCoordinator(root,Console.WriteLine);
            var reopened=new CompanionCollectionService(nextScopes,new SystemFileStore(root,newOps),newOps,Console.WriteLine);var inspector=new SessionAccess(nextScopes,"AtlasB","Inspector",Console.WriteLine);var view=reopened.Bind(inspector);
            var owner=inspector.LocalPlayer;
            var prior=Take(view.GetCaptureEvidence(book,order.Id));
            var file=Take(reopened.RosterFile(owner));
            var blocked=file.ReadDevelopment(book,doc=>doc.Settled(next.Individual));
            Check(prior.State==CaptureFileState.AwaitingWorld&&prior.FileRevision.Equals(pending.FileRevision)&&
                !Take(view.GetCollection(book)).Individuals.Single().IsSettled&&!blocked.IsSuccess&&blocked.Error.Code==CoreErrorCode.Conflict,
                "reopening without the provider preserves the pending individual and denies development and deployment");
            Check(Take(reopened.PrepareIndividual(owner,order)).FileRevision.Equals(prior.FileRevision),
                "replaying the original individual step after interruption does not write again");
            order.Work="settle";order.Retired=true;
            var other=reopened.CompleteSettlement(new OwnerRef(OwnerKind.Player,"B"),order);
            Check(!other.IsSuccess&&other.Error.Code==CoreErrorCode.NotAuthorized,"another player cannot settle the original capture");
            var received=Take(reopened.CompleteSettlement(owner,order));
            var replay=Take(reopened.CompleteSettlement(owner,order));
            var settled=Take(view.GetCollection(book)).Individuals.Single();
            Check(received.State==CaptureFileState.Owned&&received.FileRevision.Value==prior.FileRevision.Value+1&&
                replay.FileRevision.Equals(received.FileRevision)&&replay.Individual==next.Individual&&
                settled.Id==next.Individual&&settled.OriginalCapture==order.Id&&settled.IsSettled&&settled.OriginalCarrySlot==0&&
                settled.Revision.Value==held.Revision.Value+1&&file.ReadDevelopment(book,doc=>doc.Settled(next.Individual)).IsSuccess&&
                Take(view.GetCaptureEvidence(book,order.Id)).FileRevision.Equals(received.FileRevision),
                "the original world confirmation settles exactly once into the first carry slot and unlocks the same individual");
            ArchiveChanges(nextScopes,newOps,reopened,owner);
            reopened.Close();inspector.Close();
            ReplicaReceipts(root);
        }

        private static void ArchiveChanges(ScopeCatalog scopes,OperationCoordinator ops,CompanionCollectionService service,OwnerRef player)
        {
            scopes.ProfileReady=true;
            var actor=new SessionAccess(scopes,"AtlasA","Archive",Console.WriteLine);
            var collection=service.Bind(actor);
            string book=Take(collection.RegisterCollection(new CompanionCollectionDefinition("Archive",6,6))).Collection;
            var file=Take(service.RosterFile(player));
            var first=Take(file.ChangeDevelopment(book,"AtlasA","Archive","target","wish-target",new JArray(),d=>
                Result<(string,long,long)>.Success(("target",d.Revision,d.Revision+1))));
            Check(first.FileRevision.Value==1,"first wish selection can initialize an empty personal store at revision zero");
            string save=CaptureLedger.Key("archive","save");
            string Add(string token)
            {
                string target="room/"+token;
                var r=Take(service.Reserve(player,book,token,target,"AtlasA/Fox",Take(collection.GetCollection(book)).Revision));
                var order=new CaptureOrder{Id=token,Player=player.Id,Collection=book,Target=target,Individual=r.Individual,
                    Species="AtlasA/Fox",Save=save,CarryCapacity=6,Work="individual",Passed=true};
                Take(service.PrepareIndividual(player,order));order.Work="settle";order.Retired=true;
                Take(service.CompleteSettlement(player,order));return r.Individual;
            }
            string a=Add("one"),b=Add("two");
            var world=new CompanionProjectionService(scopes,ops,_=>throw new InvalidOperationException());
            typeof(CompanionProjectionService).GetField("collections",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(world,service);
            var dev=world.BindDevelopment(actor);var gear=(IEquipmentChangeApi)dev;
            string deploy=Take(dev.RegisterRule(new CompanionRule("Deploy",book,"Deployment",CompanionRuleKind.Deployment,
                new CompanionAttributes(health:10),species:"*",partnerDefinition:"Fox"))).Id;
            string Equip(string target,string key,int hp)
            {
                var rule=Take(dev.RegisterRule(new CompanionRule(key,book,key,CompanionRuleKind.Equipment,new CompanionAttributes(health:hp),slot:"flower")));
                string id=Take(dev.GrantEquipment(book,rule.Id,"grant"+key)).Item;
                Take(dev.Equip(book,target,Take(collection.GetIndividual(book,target)).Revision,id,"equip"+key));return id;
            }
            string left=Equip(a,"First",2),right=Equip(b,"Second",8);
            var swap=Take(gear.PreviewEquipment(book,deploy,a,right,true));
            var transfer=Take(gear.PreviewEquipment(book,deploy,a,right));
            Check(swap.After.Attributes.Health==18&&swap.SourceAfter!.Attributes.Health==12&&transfer.SourceAfter!.Attributes.Health==10&&
                Take(gear.PreviewUnequipped(book,deploy,a)).Attributes.Health==10&&Take(dev.PreviewLoadout(book,a,deploy)).Attributes.Health==12,
                "swap and transfer quote both wearers using deployment rules without writing");
            var staleRemoval=Take(gear.PreviewRemoval(book,deploy,a,left));
            Check(!gear.PreviewRemoval(book,deploy,b,left).IsSuccess&&staleRemoval.Removal&&
                staleRemoval.After.Attributes.Health==10&&Take(dev.PreviewLoadout(book,a,deploy)).Equipment["flower"]==left,
                "only the actual wearer can preview removing one piece and a cancelled preview does not write");
            var paid=Take(gear.AcceptEquipment(swap,"swap"));
            Check(Take(gear.AcceptEquipment(swap,"swap")).FileRevision.Equals(paid.FileRevision)&&!gear.AcceptEquipment(transfer,"stale").IsSuccess&&
                Take(dev.PreviewLoadout(book,a,deploy)).Equipment["flower"]==right&&Take(dev.PreviewLoadout(book,b,deploy)).Equipment["flower"]==left,
                "swap commits both wearers once and rejects stale transfer");
            string plume=Take(dev.RegisterRule(new CompanionRule("Plume",book,"Plume",CompanionRuleKind.Equipment,
                new CompanionAttributes(health:4),slot:"plume"))).Id;
            string extra=Take(dev.GrantEquipment(book,plume,"grantPlume")).Item;
            Take(dev.Equip(book,a,Take(collection.GetIndividual(book,a)).Revision,extra,"equipPlume"));
            var remove=Take(gear.PreviewRemoval(book,deploy,a,right));
            var removed=Take(gear.AcceptEquipment(remove,"remove"));
            Check(!gear.AcceptEquipment(staleRemoval,"remove-old").IsSuccess&&remove.After.Attributes.Health==14&&
                Take(gear.AcceptEquipment(remove,"remove")).FileRevision.Equals(removed.FileRevision)&&
                Take(dev.PreviewLoadout(book,a,deploy)).Equipment["plume"]==extra&&
                Take(dev.GetEquipment(book)).Single(x=>x.Id==right).EquippedBy==null,
                "removing one piece keeps other slots, returns the exact instance once and rejects stale previews");
            Check(Take(file.ReadDevelopment(book,d=>{
                var defaults=CompanionRosters.Roster(d.Body,6,null);
                if(defaults.Any(x=>x.Type!=JTokenType.Null)||!CompanionRosters.CanDeploy(d,6,save,a)||
                    !CompanionRosters.CanDeploy(d,6,save,b)||CompanionRosters.Selected(d,6,save)!=null)return Result<bool>.Success(false);
                defaults[0]=a;
                string other=CaptureLedger.Key("other","save");
                if(CompanionRosters.Selected(d,6,other)!=null||!CompanionRosters.CanDeploy(d,6,other,a))
                    return Result<bool>.Success(false);
                d.Party[other]=a;
                bool selected=CompanionRosters.Selected(d,6,other)==a&&CompanionRosters.Selected(d,6,save)==null;
                CompanionRosters.Roster(d.Body,6,null)[0]=JValue.CreateNull();
                d.Party[other]=JValue.CreateNull();
                return Result<bool>.Success(selected&&CompanionRosters.Selected(d,6,other)==null&&
                    (string?)CompanionRosters.Roster(d.Body,6,other)[0]==a);
            })),"carry defaults never deploy automatically, explicit choices and clearing stay in their own run");
            actor.Close();
        }

        private static void ReplicaReceipts(string root)
        {
            var ledger=new CaptureLedger(root);
            var fact=new ReplicaRetirement{Host="H",Save="S",Battle="host-battle",Target=CaptureLedger.Key("target"),
                Receipt=CaptureLedger.Key("removal"),Instance="e1",Species="enemy_10008",Variant="base"};
            ReplicaEvidence Evidence(string battle,string state,long generation)=>
                new ReplicaEvidence{Player="A",Original=fact,LocalBattle=battle,State=state,Generation=generation};
            ledger.RecordReplica(Evidence("first","Applied",4));
            var restarted=new CaptureLedger(root);
            restarted.RecordReplica(Evidence("","AwaitingIdentity",0));
            restarted.RecordReplica(Evidence("","ScopeClosed",0));
            var first=restarted.ReadReplica(fact,"A","");
            Check(first?.State=="Applied"&&first.LocalBattle=="first"&&first.Generation==4,
                "a map replay keeps the original local retirement receipt and generation");
            Check(restarted.ReadReplica(fact,"A","second")==null&&restarted.ReadReplica(fact,"B","")==null,
                "a different battle or player has no authority from the old receipt");
            restarted.RecordReplica(Evidence("second","OriginalGone",7));
            Check(restarted.ReadReplica(fact,"A","second")?.Generation==7&&restarted.ReadReplica(fact,"A","first")?.Generation==4,
                "a later local battle keeps a separate witness for the same host retirement");
            fact.Receipt=CaptureLedger.Key("conflicting");
            try{restarted.ReadReplica(fact,"A","first");}
            catch(System.IO.InvalidDataException){return;}
            throw new InvalidOperationException("a conflicting receipt was accepted for the original target");
        }
    }
}
