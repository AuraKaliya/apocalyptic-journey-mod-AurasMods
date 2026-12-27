#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Capabilities;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;
using CareerMoment = Aura.Core.Api.Combat.Careers.CareerMoment;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Newtonsoft.Json.Linq;

namespace Aura.Combat.Tests
{
    public static partial class CombatCardContractChecks
    {
        private static T Take<T>(Result<T> v)=>v.IsSuccess?v.Value:throw new InvalidOperationException(v.Error.Code+" "+v.Error.Message);
        private static void Assert(bool x,string why){if(!x)throw new InvalidOperationException(why);}
        private sealed class BoardHost:ICombatCardHost,IDrawBatchHost,IHandCapacityHost
        {
            internal readonly CardBoard Board=new CardBoard{Save="save-A",Turn="1",Capacity=2,Energy=6,Playable=true};
            internal CombatCardService Service=null!;
            internal int Generated,Shuffled,DrawCalls;
            internal CardRecord Add(string id,CardZone zone,int price=1,string definition="sample",params string[] tags)
            {var c=new CardRecord{Id=id,NativeInstance=id,AdventureId=id,Definition=definition,Zone=zone,Baseline=price,Position=Board.Cards.Count,Tags=tags};Board.Cards.Add(c);return c;}
            internal bool Opening;
            public CardBoard Read(OwnerRef player)=>Opening?throw new NativeCombatCards.HandNotReadyException():Board;
            public bool CanGenerate(string definition)=>definition=="sample";
            public string? TopDraw(bool shuffle)
            {DrawCalls++;if(shuffle && !Board.Cards.Any(c=>c.Zone==CardZone.DrawPile)){Shuffled++;foreach(var c in Board.Cards.Where(c=>c.Zone==CardZone.Discard))c.Zone=CardZone.DrawPile;}
             return Board.Cards.LastOrDefault(c=>c.Zone==CardZone.DrawPile)?.Id;}
            public string Generate(string definition)=>Add("generated-"+(++Generated),CardZone.Generated,1,definition).Id;
            public void SetCapacity(int value)=>Board.Capacity=Math.Min(20,Math.Max(5,value));
            internal bool FailQueue,HoldDelay,NativeAdventure;
            internal int DelayedUses=1;
            internal CombatCardService.PlayAttempt? Pending;
            internal Action<int>? BeforeDraw;
            public void DrawBatch(OwnerRef owner,int count,Action consume){BeforeDraw?.Invoke(count);consume();}
            public void Queue(string instance)
            {
                if(FailQueue)throw new InvalidOperationException("queue interrupted");
                Board.Find(instance)!.Zone=CardZone.QueuedHand;
            }
            public void Move(string instance,CardZone dest,PilePosition pos){var c=Board.Find(instance)!;c.Zone=dest;c.Position=pos==PilePosition.Top?999:0;}
            public void NativeFull(HandEntryRequest req,string? id){if(id!=null)Move(id,CardZone.DrawPile,PilePosition.Top);}
            public void Transform(string instance,string def)=>Board.Find(instance)!.Definition=def;
            public string Clone(string instance){var original=Board.Find(instance)!;return Add("copy-"+(++Generated),CardZone.Generated,original.Baseline,original.Definition).Id;}
            public void RefreshCosts(){}
            public void Play(string id,string? target)
            {
                var p=Service.BeginPlay(id,target)!;var c=Board.Find(id)!;
                if(!p.Cost.CanPay||!p.Battle.Costs.Reserve(p.Cost,p.Play)){Service.Finish(p);return;}int before=Board.Energy;Board.Energy-=p.Cost.Debit;
                p.NativeAdventure=NativeAdventure;
                Service.Paid(p,before,Board.Energy);Service.ConfirmPayment(p);
                if(HoldDelay && p.Delayed){p.PendingEffects=DelayedUses;Pending=p;}
                if(!c.Tags.Contains("Recycle"))c.Zone=CardZone.Discard;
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
        private static void SelectPhysicalCards(string root)
        {
            var f=new Fixture(root);
            var router=new ChoiceRouter(f.Scopes,_=>{}){Cards=f.World};
            var service=router.Bind(f.A);var api=(ICardSelectionApi)service;
            var first=f.Game.Add("copy-A",CardZone.DrawPile,2);first.InBattleDeck=true;
            var second=f.Game.Add("copy-B",CardZone.Hand,1);second.InBattleDeck=true;
            f.Game.Add("temporary",CardZone.Hand);f.Game.Add("burned",CardZone.Removed);
            var snap=f.Zones();
            Assert(snap.BattleDeck.Count==2&&snap.Hand.Count==2&&snap.DrawPile.Single().Position==null&&snap.DiscardPile.Count==0,"Membership must be independent of pile and draw order");
            var spec=new CardSelectionRequest("Guide",1,1,"Random",refreshPool:true,requiresBattleDeck:true);
            CardSelectionResult? result=null;
            Take(api.ChooseCards(f.Battle,spec,c=>c.InBattleDeck,x=>result=x));
            var entry=router.Active!;Assert(router.PrepareCards(entry)&&entry.Cards!.Shown.Length==2,"Eligible physical cards");
            Assert(entry.Cards!.Shown.Single(c=>c.InstanceId==first.Id).CurrentCost==2,"Selection quote");
            var offer=entry.Cards!;
            var copies=new[]{new CombatCardView("a","same",f.Player,CardZone.DrawPile,null),
                new CombatCardView("b","same",f.Player,CardZone.DrawPile,null)};
            var preview=new ChoiceRouter.CardOffer{Shown=copies,Focus=1,Scroll=540};
            preview.Rebind(copies.Reverse().ToArray());
            Assert(preview.Focus==0&&preview.Shown[preview.Focus].InstanceId=="b"&&preview.Scroll==0,"Focus followed the row instead of the physical card");
            preview.Focus=1;preview.Scroll=400;
            preview.Rebind(new[]{copies[1],new CombatCardView("a","changed",f.Player,CardZone.Discard,null)});
            Assert(preview.Focus==0&&preview.Scroll==0,"A replacement inherited the previous focus");
            Assert(offer.Picked.Count==0,"Inspecting an item selected it");
            Assert(offer.Toggle(second.Id),"Single pick did not trigger submission");
            f.Game.Board.RosterComplete=false;
            var interrupted=router.SubmitCards(entry,offer.Picked,false);
            Assert(!interrupted.IsSuccess&&interrupted.Error.Code==CoreErrorCode.SourceUnavailable&&
                result==null&&offer.Picked.Count==0,"An interrupted submit retained an automatic selection");
            f.Game.Board.RosterComplete=true;
            Assert(router.PrepareCards(entry)&&offer.Toggle(first.Id)&&offer.Picked.Single()==first.Id,
                "Retry submitted a previously selected physical card");
            var multi=new ChoiceRouter.CardOffer{Spec=new CardSelectionRequest("Two",2,2,completeAtLimit:true),Shown=offer.Shown};
            Assert(!multi.Toggle(first.Id)&&multi.Toggle(second.Id)&&!multi.Toggle("extra")&&!multi.Toggle(first.Id)&&
                multi.Picked.SequenceEqual(new[]{second.Id}),"Only a newly completed selection can auto-submit");
            first.Zone=CardZone.Hand;
            Take(router.SubmitCards(entry,offer.Picked,false));
            Assert(result!.Selected.Single().InstanceId==first.Id&&result.Selected[0].Zone==CardZone.Hand,"A legal pile move invalidated guidance");
            Assert(!router.SubmitCards(entry,new[]{second.Id},false).IsSuccess,"Late double submission");
            result=null;
            Take(api.ChooseCards(f.Battle,spec,c=>c.InBattleDeck,x=>result=x));
            entry=router.Active!;first.InBattleDeck=false;first.Zone=CardZone.Removed;
            Assert(!router.SubmitCards(entry,new[]{first.Id},false).IsSuccess&&result==null&&router.Active==entry,"Stale click must reselect");
            var third=f.Game.Add("later",CardZone.Discard);third.InBattleDeck=true;
            Take(service.Cancel(entry.State.Request));
            Assert(result!.Cancelled&&result.RemainingOriginal.Single().InstanceId==second.Id,"Cancellation included a later card");
            result=null;
            Take(api.ChooseCards(f.Battle,new CardSelectionRequest("Burn",3,3),c=>c.Zone==CardZone.Hand,x=>result=x));
            entry=router.Active!;f.Game.Add("new-hand",CardZone.Hand);
            Assert(router.PrepareCards(entry)&&entry.Cards!.Min==2,"Queued fixed selection expanded to later draws");
            Assert(!router.SubmitCards(entry,new[]{second.Id,second.Id},false).IsSuccess,"Same physical card selected twice");
            Take(router.SubmitCards(entry,new[]{"temporary",second.Id},false));
            Assert(result!.Selected.Select(x=>x.InstanceId).SequenceEqual(new[]{"temporary",second.Id}),"Multi-selection order");
            var ordered=new CardSelectionRequest("指引",1,1,"关闭",refreshPool:true).WithFirstShownOnCancel().WithPoolWait();
            f.Game.Opening=true;
            result=null;
            Take(api.ChooseCards(f.Battle,ordered,c=>c.Zone==CardZone.Hand,x=>result=x));
            entry=router.Active!;
            for(int retry=0;retry<15;retry++)
            {
                entry.Cards!.RetryAfter=0;
                Assert(!router.PrepareCards(entry)&&router.Active==entry&&result==null,"Opening the hand expired a live guidance request");
            }
            f.Game.Opening=false;entry.Cards!.RetryAfter=0;
            Assert(router.PrepareCards(entry)&&entry.Cards.Shown.Length>0,"The recovered hand did not reopen the pending choice");
            Take(router.SubmitCards(entry,new[]{second.Id},false));
            Assert(result!.Selected.Single().InstanceId==second.Id,"Failed to resume guidance after a delayed hand");
            f.Game.Opening=true;result=null;
            bool alive=true;
            Take(router.RequestCards(f.A,f.Battle,ordered,c=>true,x=>result=x,()=>alive));
            entry=router.Active!;alive=false;
            Assert(!router.PrepareCards(entry)&&router.Active==null&&result==null,"An expired wait ran the close fallback");
            f.Game.Opening=false;
            var invalid=api.ChooseCards(f.Battle,ordered,c=>throw new InvalidOperationException("bad filter"),x=>result=x);
            Assert(!invalid.IsSuccess&&router.Active==null,"A failed filter must not wait for the hand");
            var caption=new Aura.Core.Api.GUI.GuiText("首张","首張","First card","先頭");
            var localized=ordered.WithPresentation(caption,caption,caption);
            Assert(localized.SelectFirstShownOnCancel&&localized.WaitForPool&&ordered.LocalizedTitle==null&&localized.CancelLabel==ordered.CancelLabel&&
                localized.LocalizedCancel?.Resolve("en")=="First card","Picker text changed selection or cancellation policy");
            var rule=new Aura.Core.Api.Combat.Careers.CareerRule("One.Test","1",Array.Empty<string>(),Array.Empty<string>(),Array.Empty<string>(),Array.Empty<string>());
            string[] requiredBuffs={"pouch"};
            var registered=rule.WithBeforeCardEffects(requiredBuffs);
            requiredBuffs[0]="changed";
            Assert(!rule.HandlesBeforeCardEffects&&registered.HandlesBeforeCardEffects&&registered.BeforeCardEffectsBuffs.Single()=="pouch",
                "A published career declaration must retain its frozen prerequisite");
            bool InDiscard(CombatCardView card)=>card.Zone==CardZone.Discard;
            var fourth=f.Game.Add("other-copy",CardZone.Discard);
            result=null;
            Take(api.ChooseCards(f.Battle,ordered,InDiscard,x=>result=x));
            entry=router.Active!;
            Assert(router.PrepareCards(entry)&&entry.Cards!.Shown[0].InstanceId==third.Id,"Expected shown discard order");
            fourth.Position=-1;
            var viewLease=Take(((IChoiceViewLifetime)service).TrackChoice(entry.State.Request));
            viewLease.Dispose();router.Tick();
            Assert(result!.Cancelled&&result.Selected.Single().InstanceId==third.Id,"Closing the tracked view must pick the shown first copy after reordering");
            result=null;
            Take(api.ChooseCards(f.Battle,ordered,InDiscard,x=>result=x));
            entry=router.Active!;
            Assert(router.PrepareCards(entry)&&entry.Cards!.Shown[0].InstanceId==fourth.Id,"Shown order not refreshed for a new request");
            fourth.Zone=CardZone.Hand;
            Assert(!service.Cancel(entry.State.Request).IsSuccess&&router.Active==entry&&result==null,"Removed first copy was silently replaced");
            Take(service.Cancel(entry.State.Request));
            Assert(result!.Selected.Single().InstanceId==third.Id,"Refreshed first copy was not applied");
            third.Zone=CardZone.Hand;
            var trace=new List<string>();
            var paid=PaidActionPolicy.Next(PaidSignals.None,CareerMoment.PaymentConfirmed,"original","original");
            Assert(paid==PaidSignals.Payment&&PaidActionPolicy.Handles(paid,true,false)&&!PaidActionPolicy.Handles(paid,false,true)&&
                PaidActionPolicy.Next(paid,CareerMoment.PaymentConfirmed,"original","original")==PaidSignals.None&&
                PaidActionPolicy.Next(paid,CareerMoment.ActionResolved,"original","replacement")==PaidSignals.None&&
                PaidActionPolicy.Next(paid,CareerMoment.ActionCommitted,"original","original")==PaidSignals.Committed&&
                PaidActionPolicy.Next(PaidSignals.Resolved,CareerMoment.ActionCommitted,"original","original")==PaidSignals.None,
                "Paid callback reentry, an unrelated physical card or an expired play changed the original dispatch");
            var step=new Aura.Core.Combat.Careers.CareerRuleService.EffectWait(ok=>trace.Add(ok?"native":"aborted"));
            var parent=step.Hold();
            step.Return(true);
            var nested=step.Hold();
            Take(router.RequestCards(f.A,f.Battle,ordered,InDiscard,outcome=>{
                Assert(outcome.Candidates.Count==0&&outcome.Selected.Count==0,"False empty result");
                trace.Add("write-empty");
            },()=>true,()=>nested(true)));
            Assert(trace.SequenceEqual(new[]{"write-empty"}),"Synchronous child returned before its parent applied the result");
            parent(true);parent(true);nested(false);
            Assert(trace.SequenceEqual(new[]{"write-empty","native"}),"Late callback repeated the original play");
            trace.Clear();
            step=new Aura.Core.Combat.Careers.CareerRuleService.EffectWait(ok=>trace.Add(ok?"native":"aborted"));
            parent=step.Hold();nested=step.Hold();step.Return(true);
            nested(false);parent(true);nested(true);
            Assert(trace.SequenceEqual(new[]{"aborted"}),"An invalidated child resumed its paid parent");
            int count=0,releases=0;
            Take(router.RequestCards(f.A,f.Battle,spec,c=>c.InBattleDeck,_=>count++,()=>true,()=>releases++));
            Take(api.ChooseCards(f.Battle,spec,c=>c.InBattleDeck,_=>count++));
            router.RetireCards(router.Active!);
            Assert(releases==1&&count==0&&router.Active!=null,"Invalidation incorrectly executed cancellation or lost next request");
            f.Scopes.Close(f.Battle);
            Assert(!router.Pending&&count==0,"Scope closure left a live request");
            router.Close();
        }

        private static void CapabilityPaths(string root)
        {
            var f=new Fixture(Path.Combine(root,"typed"));
            var commands=(ICardCommands)f.Api;
            var domain=new CardDomain(f.Api,null!);
            f.Game.Add("top",CardZone.DrawPile);
            f.Game.Add("occupied",CardZone.Hand);
            int batches=0;
            f.Game.BeforeDraw=count=>{Assert(count==1,"batch count");batches++;};
            var signals=new List<CardSignal>();
            var listener=Take(commands.Observe(new CardWatch(f.Battle,f.Player,signals.Add),CardSignalKind.ZoneChanged));
            var plan=new HandPlan(f.Zones().Revision,new HandEntryRequest(HandEntryKind.Draw),new OverflowPolicy());
            var command=new CardCommand<HandPlan>(f.Battle,f.Player,"draw-once",plan);
            var first=Take(domain.Enter(command,HandEntryKind.Draw));
            var again=Take(domain.Enter(command,HandEntryKind.Draw));
            Assert(first.Receipt.Status==OperationStatus.Committed && again.Receipt.Operation.Equals(first.Receipt.Operation)
                && batches==1 && f.Game.DrawCalls==1,"repeated intent fired the draw twice");
            f.Game.Build("top");
            Assert(signals.Any(x=>x.Current==CardZone.QueuedHand)&&signals.Any(x=>x.Current==CardZone.Hand),"missing observed transitions");
            listener.Dispose();
            var bad=new CardCommand<HandPlan>(f.Battle,f.Player,"stale",plan);
            var rejected=Take(domain.Enter(bad,HandEntryKind.Draw));
            Assert(rejected.Receipt.Status!=OperationStatus.Committed && Take(domain.Enter(bad,HandEntryKind.Draw)).Receipt.Operation.Equals(rejected.Receipt.Operation)
                && batches==1,"stale staging was replayed or consumed a batch");

            var entry=f.Enter(new HandEntryRequest(HandEntryKind.Generate,nativeId:"sample",count:2),
                new OverflowPolicy(OverflowKind.ReplaceHandCard,CardZone.Discard));
            var foreign=Take(f.OpsB.BeginOperation(new OperationRequest(f.Battle,"foreign",f.Player,"CardTest"))).Transaction!;
            Assert(!((ICardCommands)f.ApiB).ResolveReplacement(foreign,f.Player,entry.Operation,1,null).IsSuccess,"foreign replacement");
            f.Write(t=>commands.ResolveReplacement(t,f.Player,entry.Operation,1,null));
            var lines=Take(f.Api.GetHandEntry(f.Battle,f.Player,entry.Operation)).Lines;
            Assert(lines[0].Outcome==HandOutcome.Waiting && lines[1].Outcome==HandOutcome.Cancelled,"replacement targeted wrong line");
            f.A.Close();
            Assert(Take(f.ApiB.GetHandEntry(f.Battle,f.Player,entry.Operation)).Lines[0].Outcome==HandOutcome.Cancelled,"orphaned replacement");

            var g=new Fixture(Path.Combine(root,"deferred"));
            g.Game.Board.Capacity=0;
            var pending=g.Enter(new HandEntryRequest(HandEntryKind.Generate,nativeId:"sample"),
                new OverflowPolicy(OverflowKind.Defer,fallback:new OverflowPolicy()));
            g.Game.Board.Capacity=1;g.Game.FailQueue=true;g.World.Pump();g.World.Pump();
            Assert(Take(g.Api.GetHandEntry(g.Battle,g.Player,pending.Operation)).Lines[0].Outcome==HandOutcome.NeedsReconciliation
                && g.Game.Generated==1,"uncertain deferred line retried or left waiting");

            var capacity=new Fixture(Path.Combine(root,"capacity"));
            var change=(ICardCommands)capacity.Api;
            var resize=new CardCommand<HandCapacityChange>(capacity.Battle,capacity.Player,"grow",
                new HandCapacityChange(capacity.Zones().Revision,50));
            var resized=Take(change.Submit("ChangeHandCapacity",resize,
                (stage,request)=>change.StageCapacity(stage,capacity.Player,request),change.GetCapacity));
            var actual=Take(resized.Outcome);
            Assert(actual.Before==2 && actual.RequestedDelta==50 && actual.Actual==20 &&
                actual.Revision.Value==capacity.Zones().Revision.Value,"capacity must use the host result");

            var h=new Fixture(Path.Combine(root,"acquire"));
            h.Game.Add("original",CardZone.Discard);
            var router=new ChoiceRouter(h.Scopes,_=>{}){Cards=h.World};
            var select=(ICardCommands)h.Api;
            var request=new CardCommand<SelectCardPlan>(h.Battle,h.Player,"choose",new SelectCardPlan("pick",CardZone.Discard));
            Assert(Take(select.Select(router.RequestCards,request)).Status==CardSelectionStatus.Waiting,"choice not pending");
            var active=router.Active!;
            Assert(router.PrepareCards(active),"no original offered");
            Take(router.SubmitCards(active,new[]{"original"},false));
            var selected=Take(select.SelectionReceipt(new ChoiceLookup(h.Battle,h.Player,"choose")));
            Assert(selected.Status==CardSelectionStatus.Submitted && selected.SelectedInstance=="original" &&
                h.Game.Board.Find("original")!.Zone==CardZone.QueuedHand,"selected original not submitted");
            Assert(Take(select.Select(router.RequestCards,request)).Status==CardSelectionStatus.Submitted && router.Active==null,"choice was replayed");
        }

        public static void Run(string root)
        {
            NativePaidHooks(root);
            PhysicalTagChecks();
            var mutable=new CardBoard();
            var revisionCard=new CardRecord{Id="revisionCard",Tags=new[]{"tag"},Targets=new[]{"enemy"}};
            mutable.BetweenZones.Add(revisionCard);
            var revision=mutable.CaptureRevision();
            if(!mutable.Matches(revision))throw new InvalidOperationException("Unchanged board advanced.");
            revisionCard.Targets[0]="new";
            if(mutable.Matches(revision))throw new InvalidOperationException("Target mutation escaped the revision.");
            revisionCard.Targets[0]="enemy";revisionCard.Tags[0]="other";
            if(mutable.Matches(revision))throw new InvalidOperationException("Tag mutation escaped the revision.");
            RulePaths(root);
            PartyReturnChecks(root);
            SeatCareerChecks();
            CapabilityPaths(root);
            OriginalGenerationChecks(root);
            SelectPhysicalCards(Path.Combine(root,"select"));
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
