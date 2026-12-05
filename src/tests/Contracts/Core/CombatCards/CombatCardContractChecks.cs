#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Newtonsoft.Json.Linq;

namespace Aura.Stage06.Tests
{
    public static class CombatCardContractChecks
    {
        private static T Take<T>(Result<T> v)=>v.IsSuccess?v.Value:throw new InvalidOperationException(v.Error.Code+" "+v.Error.Message);
        private static void Assert(bool x,string why){if(!x)throw new InvalidOperationException(why);}
        private sealed class BoardHost:ICombatCardHost
        {
            internal readonly CardBoard Board=new CardBoard{Save="save-A",Turn="1",Capacity=2,Energy=6,Playable=true};
            internal CombatCardService Service=null!;
            internal int Generated,Shuffled,DrawCalls;
            internal CardRecord Add(string id,CardZone zone,int price=1,string definition="sample",params string[] tags)
            {var c=new CardRecord{Id=id,NativeInstance=id,AdventureId=id,Definition=definition,Zone=zone,Baseline=price,Position=Board.Cards.Count,Tags=tags};Board.Cards.Add(c);return c;}
            public CardBoard Read(OwnerRef player)=>Board;
            public bool CanGenerate(string definition)=>definition=="sample";
            public string? TopDraw(bool shuffle)
            {DrawCalls++;if(shuffle && !Board.Cards.Any(c=>c.Zone==CardZone.DrawPile)){Shuffled++;foreach(var c in Board.Cards.Where(c=>c.Zone==CardZone.Discard))c.Zone=CardZone.DrawPile;}
             return Board.Cards.LastOrDefault(c=>c.Zone==CardZone.DrawPile)?.Id;}
            public string Generate(string definition)=>Add("generated-"+(++Generated),CardZone.Generated,1,definition).Id;
            public void Queue(string instance)=>Board.Find(instance)!.Zone=CardZone.QueuedHand;
            public void Move(string instance,CardZone dest,PilePosition pos){var c=Board.Find(instance)!;c.Zone=dest;c.Position=pos==PilePosition.Top?999:0;}
            public void NativeFull(HandEntryRequest req,string? id){if(id!=null)Move(id,CardZone.DrawPile,PilePosition.Top);}
            public void Transform(string instance,string def)=>Board.Find(instance)!.Definition=def;
            public string Clone(string instance){var original=Board.Find(instance)!;return Add("copy-"+(++Generated),CardZone.Generated,original.Baseline,original.Definition).Id;}
            public void RefreshCosts(){}
            public void Play(string id,string? target)
            {
                var p=Service.BeginPlay(id,target)!;var c=Board.Find(id)!;
                if(!p.Cost.CanPay||!p.Battle.Costs.Reserve(p.Cost,p.Play)){Service.Finish(p);return;}int before=Board.Energy;Board.Energy-=p.Cost.Debit;
                Service.Paid(p,before,Board.Energy);if(!c.Tags.Contains("Recycle"))c.Zone=CardZone.Discard;
                if(!p.Delayed)for(int i=0;i<2;i++){var prior=Service.StartEffect(p);Service.Resolved(p);Service.EndEffect(prior);}
                Service.Finish(p);
            }
            internal void Build(string id){Board.Find(id)!.Zone=CardZone.Hand;Service.Entered(id,Board.Find(id)!.Definition);}
        }
        private sealed class Fixture
        {
            internal readonly ScopeCatalog Scopes;
            internal readonly RegistrationRegistry Reg;
            internal readonly CombatCardService World;
            internal readonly SessionAccess A,B;
            internal readonly ICombatCardApi Api,ApiB;
            internal readonly IOperationApi Ops,OpsB;
            internal readonly OperationCoordinator Coordinator;
            internal readonly BoardHost Game=new BoardHost();
            internal readonly ScopeRef Battle;
            internal OwnerRef Player=>Scopes.LocalPlayer;
            internal Fixture(string root,string name="local",bool authority=true)
            {
                Scopes=new ScopeCatalog("card-tests",1,_=>{}){LocalPlayer=new OwnerRef(OwnerKind.Player,name),Authority=()=>authority};A=new SessionAccess(Scopes,"AtlasA","Cards",_=>{});B=new SessionAccess(Scopes,"AtlasB","Cards",_=>{});
                var host=new SessionAccess(Scopes,"Core","Host",_=>{});Reg=new RegistrationRegistry(Scopes.Contains,CombatCardPoints.All);
                var operations=Coordinator=new OperationCoordinator(root,_=>{});World=new CombatCardService(Scopes,Reg,operations,host,root,_=>{});
                World.Source=Game;Game.Service=World;Api=World.Bind(A);ApiB=World.Bind(B);Ops=operations.Bind(A);OpsB=operations.Bind(B);
                Scopes.Released+=World.CloseScope;var adv=Scopes.Open(ScopeKind.Adventure,Scopes.Root,OwnerRef.System,"a");Battle=Scopes.Open(ScopeKind.Battle,adv,OwnerRef.System,"b");
            }
            internal CardZoneSnapshot Zones()=>Take(Api.GetCardZones(Battle,Player));
            internal CardCostQuote Q(string id,string? intent=null)=>Take(Api.GetCardCostQuote(Battle,Player,id,intent));
            internal OperationId Write(Func<IStagingContext,Result<StepId>> run,bool b=false)
            {
                var ops=b?OpsB:Ops;var tx=Take(ops.BeginOperation(new OperationRequest(Battle,Guid.NewGuid().ToString("N"),Player,"CardTest"))).Transaction!;
                Take(run(tx));var receipt=Take(ops.Commit(tx));Assert(receipt.Status==OperationStatus.Committed,receipt.Reason);return tx.Operation;
            }
            internal void Cost(CostModifierSpec d,bool b=false)=>Write(t=>(b?ApiB:Api).ApplyCardCostModifier(t,Player,d),b);
            internal HandEntryReceipt Enter(HandEntryRequest r,OverflowPolicy p)
            {var op=Write(t=>Api.RequestHandEntry(t,Player,Zones().Revision,r,p));return Take(Api.GetHandEntry(Battle,Player,op));}
        }
        public static void Run(string root)
        {
            int n=0;Fixture New()=>new Fixture(Path.Combine(root,(++n).ToString()));
            foreach(bool reverse in new[]{false,true})
            {
                var f=New();var card=f.Game.Add("one",CardZone.Hand,7);card.Extra=1;
                var a=new CostModifierSpec("delta",CostLifetime.Battle,CostTarget.Both,add:2);
                var b=new CostModifierSpec("factor",CostLifetime.Battle,CostTarget.Both,multiplier:0.5m,lower:1);
                if(reverse){f.Cost(b,true);f.Cost(a);}else{f.Cost(a);f.Cost(b,true);}
                var quote=f.Q("one");Assert(quote.NativeThreshold==8 && quote.NativeDebit==5 && quote.Threshold==5 && quote.Debit==3,"add multiply truncate two native columns");
                f.Cost(a);Assert(Take(f.Api.GetCostModifiers(f.Battle,f.Player)).Count==2,"duplicate provider declaration");
                f.Cost(new CostModifierSpec("fixed",CostLifetime.Battle,CostTarget.Threshold,fixedValue:3,priority:8));
                Assert(f.Q("one").Threshold==3,"fixed");f.Cost(new CostModifierSpec("fixed",CostLifetime.Battle,CostTarget.Threshold,fixedValue:2,priority:8),true);
                Assert(f.Q("one").Threshold==3 && f.Q("one").Conflicts.Count==1,"independent column preserves previous result");
            }
            var life=New();life.Game.Add("recycle",CardZone.Hand,1,"sample","Recycle");
            life.Cost(new CostModifierSpec("coupon",CostLifetime.Play,CostTarget.Both,fixedValue:0,priority:10,nextAcceptedPlay:true));
            var free=life.Q("recycle","intent-one");Assert(free.Debit==0,"zero quote");
            var operation=life.Write(t=>life.Api.PlayCard(t,new CardPlayRequest(free)));
            var actual=Take(life.Api.GetPlay(life.Battle,life.Player,operation));Assert(actual.ActualDebit==0&&actual.EffectSteps.Count==2&&actual.EffectSteps.Distinct().Count()==2,"zero debit once two effects");
            life.Cost(new CostModifierSpec("a",CostLifetime.Battle,CostTarget.Both,fixedValue:3,priority:1));
            life.Cost(new CostModifierSpec("b",CostLifetime.Battle,CostTarget.Both,fixedValue:2,priority:1),true);
            Assert(life.Q("recycle","intent-two").Debit==1,"spent play coupon resurrected under a later conflict");
            var runPay=new Fixture(Path.Combine(root,"run-spend"));runPay.Game.Add("kept",CardZone.Hand,2,"sample","Recycle");
            runPay.Cost(new CostModifierSpec("run-next",CostLifetime.Run,CostTarget.Both,CostSelector.Definition,"sample",fixedValue:0,nextAcceptedPlay:true));
            var discounted=runPay.Q("kept");runPay.Write(t=>runPay.Api.PlayCard(t,new CardPlayRequest(discounted)));
            var recoverPay=new Fixture(Path.Combine(root,"run-spend"));recoverPay.Game.Add("kept",CardZone.Hand,2,"sample","Recycle");
            var spent=Take(recoverPay.Api.GetCostConsumption(recoverPay.Battle,recoverPay.Player)).Single();
            Assert(!spent.NeedsReconciliation && spent.BattleCardId=="kept" && spent.LocalId=="run-next" && recoverPay.Q("kept").Debit==2,"durable run one-shot acceptance and evidence");
            var turn=New();turn.Game.Add("c",CardZone.Hand);turn.Cost(new CostModifierSpec("turn",CostLifetime.Turn,CostTarget.Debit,add:6));
            Assert(turn.Q("c").Debit==7,"turn active");turn.Game.Board.Turn="2";Assert(turn.Q("c").Debit==1,"turn expired");
            string persisted=Path.Combine(root,"restart");var run=new Fixture(persisted);run.Game.Add("x",CardZone.Hand);
            run.Cost(new CostModifierSpec("run",CostLifetime.Run,CostTarget.Debit,CostSelector.Definition,"sample",fixedValue:5));
            var reopened=new Fixture(persisted);reopened.Game.Add("new",CardZone.Hand);Assert(reopened.Q("new").Debit==5,"run fixed rule survived restart");
            reopened.Game.Board.Save="save-B";Assert(reopened.Q("new").Debit==1,"other adventure must not inherit cost");
            string archive=Directory.GetFiles(Path.Combine(persisted,"Combat","CardCosts"),"*.json").Single();const string broken="broken original";
            File.WriteAllText(archive,broken);var damaged=new Fixture(persisted);damaged.Game.Add("x",CardZone.Hand);
            bool firstRejected=!damaged.Api.GetCardZones(damaged.Battle,damaged.Player).IsSuccess;
            bool retryRejected=!damaged.Api.GetCardZones(damaged.Battle,damaged.Player).IsSuccess;
            var blocked=Take(damaged.Ops.BeginOperation(new OperationRequest(damaged.Battle,"bad-archive",damaged.Player,"Costs"))).Transaction!;
            Assert(!damaged.Api.ApplyCardCostModifier(blocked,damaged.Player,new CostModifierSpec("new",CostLifetime.Run,CostTarget.Debit)).IsSuccess,"damaged archive allowed another write");
            bool originalPreserved=File.ReadAllText(archive)==broken;
            Assert(firstRejected && retryRejected && originalPreserved,"damaged run archive was replaced on retry");
            Console.WriteLine("Run cost archive firstRejected="+firstRejected+" retryRejected="+retryRejected+" originalPreserved="+originalPreserved);
            foreach(var policy in new[]{OverflowKind.Native,OverflowKind.KeepSource,OverflowKind.Reject,OverflowKind.RouteTo,OverflowKind.ReplaceHandCard,OverflowKind.Defer,OverflowKind.RemoveFromBattle,OverflowKind.Named})
            {
                var f=New();f.Game.Add("held",CardZone.Hand);f.Game.Add("busy",CardZone.QueuedHand);f.Game.Add("source",CardZone.DrawPile);
                var spec=new OverflowPolicy(policy,CardZone.Discard,displacedInstance:policy==OverflowKind.ReplaceHandCard?"held":null,waitTurns:1,
                    fallback:new OverflowPolicy(OverflowKind.KeepSource),namedProvider:"AtlasB",namedId:"park");
                if(policy==OverflowKind.Named)Take(f.ApiB.RegisterOverflowPolicy(f.Battle,"park","1",v=>Result<OverflowPolicy>.Success(new OverflowPolicy(OverflowKind.RouteTo,CardZone.Discard))));
                var req=new HandEntryRequest(HandEntryKind.Take,"source");
                var preview=Take(f.Api.PreviewHandEntry(f.Battle,f.Player,req,spec));
                Assert(preview.SlotsAvailable==0 && f.Game.DrawCalls==0 && preview.Zones.Cards.Single(c=>c.InstanceId=="source").Position==null,"capacity/preview reads hidden order");
                var entry=f.Enter(req,spec);var line=entry.Lines.Single();
                if(policy==OverflowKind.Defer){Assert(line.Outcome==HandOutcome.Waiting,"defer");f.Game.Board.Turn="2";f.World.Pump();
                    Assert(Take(f.Api.GetHandEntry(f.Battle,f.Player,entry.Operation)).Lines[0].Outcome==HandOutcome.Kept,"bounded fallback");}
                if(policy==OverflowKind.RouteTo || policy==OverflowKind.Named)Assert(f.Game.Board.Find("source")!.Zone==CardZone.Discard,"route");
                if(policy==OverflowKind.RemoveFromBattle)Assert(f.Game.Board.Find("source")!.Zone==CardZone.Removed,"remove battle only");
                if(policy==OverflowKind.ReplaceHandCard){Assert(f.Game.Board.Find("held")!.Zone==CardZone.Discard && line.Outcome==HandOutcome.Queued,"replacement outcomes");
                    f.Game.Build("source");Assert(Take(f.Api.GetHandEntry(f.Battle,f.Player,entry.Operation)).Lines[0].Outcome==HandOutcome.Replaced,"actual binding");}
                if(policy==OverflowKind.Reject || policy==OverflowKind.KeepSource)Assert(f.Game.Board.Find("source")!.Zone==CardZone.DrawPile,"original retained");
            }
            var wait=New();wait.Game.Add("held",CardZone.Hand);wait.Game.Add("other",CardZone.Hand);wait.Game.Add("src",CardZone.DrawPile);
            var pending=wait.Enter(new HandEntryRequest(HandEntryKind.Take,"src"),new OverflowPolicy(OverflowKind.ReplaceHandCard,CardZone.Discard));
            wait.Write(t=>wait.Api.ResolveHandReplacement(t,wait.Player,pending.Operation,null));Assert(Take(wait.Api.GetHandEntry(wait.Battle,wait.Player,pending.Operation)).Lines[0].Outcome==HandOutcome.Cancelled,"cancel replacement");
            var mixed=New();mixed.Game.Add("held",CardZone.Hand);var got=mixed.Enter(new HandEntryRequest(HandEntryKind.Generate,nativeId:"sample",count:3),new OverflowPolicy(OverflowKind.KeepSource));
            Assert(got.Lines.Count(x=>x.Outcome==HandOutcome.Queued)==1 && got.Lines.Count(x=>x.Outcome==HandOutcome.NotGenerated)==2 && mixed.Game.Generated==1,"generated partial batch");
            var privateRead=mixed.Api.GetCardZones(mixed.Battle,new OwnerRef(OwnerKind.Player,"other"));Assert(!privateRead.IsSuccess&&privateRead.Error.Code==CoreErrorCode.NotAuthorized,"hidden remote hand");
            var original=mixed.Game.Board.Find("held")!;var copy=mixed.Write(t=>mixed.Api.CopyCard(t,mixed.Player,mixed.Zones().Revision,"held",CardZone.Hand));
            var copied=Take(mixed.Api.GetCardMutation(mixed.Battle,mixed.Player,copy));
            Assert(copied.Kind==CardMutationKind.Copy && copied.SourceInstance=="held" && copied.ResultInstance!="held" &&
                copied.Destination==CardZone.DrawPile && mixed.Game.Board.Find(copied.ResultInstance)!.Zone==CardZone.DrawPile,"full copy must report independent top card");
            var keptCopy=mixed.Write(t=>mixed.Api.CopyCard(t,mixed.Player,mixed.Zones().Revision,"held",CardZone.Hand,new OverflowPolicy(OverflowKind.KeepSource)));
            var noCopy=Take(mixed.Api.GetCardMutation(mixed.Battle,mixed.Player,keptCopy));Assert(noCopy.ResultInstance==null && noCopy.Outcome==HandOutcome.NotGenerated,"keep-source full copy fabricated result");
            original.Definition="prior";var transform=mixed.Write(t=>mixed.Api.TransformCard(t,mixed.Player,mixed.Zones().Revision,"held","sample"));
            var rebound=Take(mixed.Api.GetCardMutation(mixed.Battle,mixed.Player,transform));Assert(rebound.BeforeDefinition=="prior" && rebound.AfterDefinition=="sample" &&
                rebound.ResultInstance==rebound.SourceInstance && rebound.Destination==CardZone.Hand,"in-place transformation identity/definition evidence");
            original.Definition="accepted-original";
            var deferredCopy=mixed.Write(t=>mixed.Api.CopyCard(t,mixed.Player,mixed.Zones().Revision,"held",CardZone.Hand,
                new OverflowPolicy(OverflowKind.Defer,fallback:new OverflowPolicy(OverflowKind.KeepSource))));
            mixed.Write(t=>mixed.Api.TransformCard(t,mixed.Player,mixed.Zones().Revision,"held","sample"));
            mixed.Game.Board.Cards.First(c=>c.Zone==CardZone.QueuedHand).Zone=CardZone.Discard;mixed.World.Pump();
            var afterWait=Take(mixed.Api.GetCardMutation(mixed.Battle,mixed.Player,deferredCopy));mixed.Game.Build(afterWait.ResultInstance!);
            var finishedCopy=Take(mixed.Api.GetCardMutation(mixed.Battle,mixed.Player,deferredCopy));
            Assert(finishedCopy.AfterDefinition=="accepted-original"&&mixed.Game.Board.Find(finishedCopy.ResultInstance)!.Definition=="accepted-original"&&
                finishedCopy.Outcome==HandOutcome.Entered,"deferred copy drifted after source transformed");
            var select=New();select.Game.Add("original",CardZone.Hand,2,"old");select.Game.Add("swap",CardZone.Hand);
            select.Cost(new CostModifierSpec("own-instance",CostLifetime.Battle,CostTarget.Both,CostSelector.BattleInstance,"original",fixedValue:0));
            var copyOp=select.Write(t=>select.Api.CopyCard(t,select.Player,select.Zones().Revision,"original",CardZone.Hand,
                new CardCopyOptions(new OverflowPolicy(OverflowKind.ReplaceHandCard,CardZone.Discard),new[]{"own-instance"})));
            select.Write(t=>select.Api.TransformCard(t,select.Player,select.Zones().Revision,"original","sample"));
            select.Write(t=>select.Api.ResolveHandReplacement(t,select.Player,copyOp,"swap"));
            var selected=Take(select.Api.GetCardMutation(select.Battle,select.Player,copyOp));
            Assert(selected.ResultInstance!=null&&selected.AfterDefinition=="old"&&select.Game.Board.Find(selected.ResultInstance)!.Definition=="old"&&
                select.Q(selected.ResultInstance!).Debit==0,"player-selected replacement drifted or lost declared instance-cost inheritance");
            var plain=select.Write(t=>select.Api.CopyCard(t,select.Player,select.Zones().Revision,"original",CardZone.Discard));
            var independent=Take(select.Api.GetCardMutation(select.Battle,select.Player,plain));Assert(select.Q(independent.ResultInstance!).Debit==2,"default copies must not share the source's discount");
            mixed.Scopes.Close(mixed.Battle);Assert(!mixed.Api.GetCardZones(mixed.Battle,mixed.Player).IsSuccess,"closed scope");
            Network(root);
            Console.WriteLine("Cards passed two-provider price order, single-use conflict, save-bound run, eight full-hand policies, reservations, actual entry, effects and owner isolation.");
        }
        private static void Network(string root)
        {
            var server=new Fixture(Path.Combine(root,"server"),"host");var client=new Fixture(Path.Combine(root,"client"),"peer",false);
            var sn=new NetworkActionService(server.Scopes,server.Coordinator,Console.WriteLine);var cn=new NetworkActionService(client.Scopes,client.Coordinator,Console.WriteLine);
            server.World.AttachNetwork(sn);client.World.AttachNetwork(cn);sn.SetServer(true);sn.SetMembers("host",new[]{"host","peer"});
            string? last=null;void Send(string msg)
            {
                var frame=JObject.Parse(msg);
                if((string?)frame["type"]=="command"){frame["actor"]="host";last=frame.ToString();msg=last;}
                sn.ReceiveFromClient(new NetworkActionService.Sender("peer",false,()=>true),msg,cn.ReceiveFromHost);
            }
            cn.SetClient(Send);cn.Hello();cn.Hello();
            client.Game.Add("private-physical-uid-do-not-share",CardZone.Hand,1,"shown-card","Recycle");
            var op=client.Write(t=>client.Api.PlayCard(t,new CardPlayRequest(client.Q("private-physical-uid-do-not-share"))));
            var paid=Take(client.Api.GetPlay(client.Battle,client.Player,op));cn.FrameTick();
            var first=Take(server.Api.GetPublishedPlays(server.Battle)).Single();Assert(first.Player.Id=="peer"&&first.PlayId==paid.PlayId&&first.Paid==1&&first.ExecutedEffects==2,"host must retain authenticated payment and effect count");
            Assert(last!=null&&!last.Contains("private-physical-uid"),"a private hand instance was sent to the host");
            Send(last!);Assert(Take(server.Api.GetPublishedPlays(server.Battle)).Count==1,"duplicate wire command counted the play twice");
            var projected=Take(client.Api.GetPublishedPlays(client.Battle)).Single();Assert(projected.PlayId==paid.PlayId&&projected.Paid==1&&projected.Player.Id=="peer","client reads host projection");
            Assert(!server.Api.GetCardZones(server.Battle,client.Player).IsSuccess,"host cannot read remote private hand");
            Console.WriteLine("Authenticated payment owner=peer one play, two effects, duplicate ignored, private UID absent from wire.");
        }
    }
}
