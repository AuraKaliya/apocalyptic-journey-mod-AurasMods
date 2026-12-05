#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;

namespace Aura.Core.Combat.Cards
{
    internal interface ICombatCardHost
    {
        CardBoard Read(OwnerRef player);
        bool CanGenerate(string definition);
        // A draw request returns the physically selected top card only while executing the command.
        string? TopDraw(bool reshuffle);
        string Generate(string definition);
        void Queue(string instance);
        void Move(string instance,CardZone destination,PilePosition position);
        void NativeFull(HandEntryRequest request,string? instance);
        void Transform(string instance,string definition);
        string Clone(string instance);
        void Play(string instance,string? target);
        void RefreshCosts();
    }

    internal sealed partial class CombatCardService
    {
        internal sealed class Battle
        {
            internal readonly ScopeRef Scope;
            internal readonly OwnerRef Owner;
            internal readonly CostLedger Costs;
            internal string Fingerprint="";
            internal long Revision,Epoch;
            internal readonly Dictionary<OperationId,HandEntryReceipt> Entries=new Dictionary<OperationId,HandEntryReceipt>();
            internal readonly Dictionary<OperationId,CardPlayReceipt> Plays=new Dictionary<OperationId,CardPlayReceipt>();
            internal readonly Dictionary<OperationId,CardMutationReceipt> Mutations=new Dictionary<OperationId,CardMutationReceipt>();
            internal readonly Dictionary<string,List<(OperationId op,int line)>> Pending=new Dictionary<string,List<(OperationId,int)>>(StringComparer.Ordinal);
            internal readonly Dictionary<string,string> HandArrivals=new Dictionary<string,string>(StringComparer.Ordinal);
            internal readonly List<Deferred> Waiting=new List<Deferred>();
            internal bool Draining;
            internal Battle(ScopeRef scope,OwnerRef owner,CostLedger costs){Scope=scope;Owner=owner;Costs=costs;}
            internal Revision Version(CardBoard board)
            {
                string fingerprint=board.Fingerprint(); if(fingerprint!=Fingerprint || Epoch!=Costs.Epoch)
                { Revision++;Epoch=Costs.Epoch;Fingerprint=fingerprint; }
                return new Revision(Revision);
            }
        }
        internal sealed class Deferred
        {
            internal OperationId Operation;
            internal int Line,Turns;
            internal string Turn="";
            internal string? Existing;
            internal HandEntryRequest Request=null!;
            internal OverflowPolicy Policy=null!;
        }
        private readonly ScopeCatalog scopes;
        private readonly SessionAccess host;
        private readonly RegistrationRegistry registrations;
        private readonly OperationCoordinator operations;
        private readonly IOperationApi commands;
        private readonly string dataRoot;
        internal readonly Action<string> Log;
        private readonly Dictionary<ScopeRef,Battle> battles=new Dictionary<ScopeRef,Battle>();
        private readonly Dictionary<string,CostLedger> ledgers=new Dictionary<string,CostLedger>(StringComparer.Ordinal);
        internal ICombatCardHost? Source;
        internal Func<ScopeRef,bool>? OriginalPricesAvailable;
        internal bool PriceReady(ScopeRef scope)=>OriginalPricesAvailable?.Invoke(scope)??true;
        internal const string PendingNativeCost="原房间难度尚未就绪，当前牌价正在核对。";
        internal Func<CardRecord,CardCostQuote,IReadOnlyList<CardCostContribution>>? CareerPrices;
        internal Func<string,IReadOnlyCollection<string>>? CareerPhysicalTags;
        internal CardCostQuote? DispatchQuote;
        internal string? DispatchPlay;
        private NativeCombatCards? native;
        private bool closed;
        internal CombatCardService(ScopeCatalog scopes,RegistrationRegistry registrations,OperationCoordinator operations,SessionAccess host,string dataRoot,Action<string> log)
        {this.scopes=scopes;this.registrations=registrations;this.operations=operations;this.host=host;this.dataRoot=dataRoot;Log=log;commands=operations.Bind(host);}
        internal ICombatCardApi Bind(SessionAccess access)=>new Bound(this,access);
        internal void AttachNative(){if(!closed){native??=new NativeCombatCards(this);Source=native;native.Attach();}}
        internal void CloseScope(ScopeRef scope)
        {ClosePublished(scope);if(battles.TryGetValue(scope,out var b)){b.Costs.CloseBattle();battles.Remove(scope);native?.EndBattle();}}
        internal void Close(){closed=true;CloseNetwork();native?.Detach();foreach(var key in battles.Keys.ToArray())CloseScope(key);ledgers.Clear();Source=null;}
        internal ScopeRef? Current => scopes.OfKind(ScopeKind.Battle).Count==1?scopes.OfKind(ScopeKind.Battle)[0]:(ScopeRef?)null;
        internal OwnerRef Player => host.LocalPlayer;
        internal string? GetBattleCardId(CardItem control)=>native?.KnownControl(control);
        private Result<Battle> Context(SessionAccess access,ScopeRef scope,OwnerRef owner)
        {
            var allowed=access.CheckRead(scope);
            if(!allowed.IsSuccess)return Result<Battle>.Failure(allowed.Error);
            if(closed || !scopes.IsLive(scope))return Result<Battle>.Failure(CoreErrorCode.ScopeClosed,"The battle ended.");
            if(scope.Kind!=ScopeKind.Battle || Source==null)return Result<Battle>.Failure(CoreErrorCode.SourceUnavailable,"The native battle has not opened.");
            if(!access.HasLocalPlayer || owner.Kind!=OwnerKind.Player || !owner.Equals(access.LocalPlayer))
                return Result<Battle>.Failure(CoreErrorCode.NotAuthorized,"Only one's local physical hand is visible.");
            if(!battles.TryGetValue(scope,out var battle))
            {
                if(!ledgers.TryGetValue(owner.Id,out var costs))ledgers.Add(owner.Id,costs=new CostLedger(dataRoot,owner.Id));
                costs.CareerPrices=(card,quote)=>CareerPrices?.Invoke(card,quote)??Array.Empty<CardCostContribution>();
                battle=new Battle(scope,owner,costs);battles.Add(scope,battle);
            }
            if(!battle.Owner.Equals(owner))return Result<Battle>.Failure(CoreErrorCode.NotAuthorized,"The battle owner changed.");
            return Result<Battle>.Success(battle);
        }
        internal CardBoard Read(Battle battle)
        {var board=Source!.Read(battle.Owner);battle.Costs.Observe(board);battle.Version(board);return board;}
        private Result<T> Query<T>(SessionAccess access,ScopeRef scope,OwnerRef owner,Func<Battle,CardBoard,Result<T>> body)
        {
            var found=Context(access,scope,owner);
            if(!found.IsSuccess)return Result<T>.Failure(found.Error);
            try{return body(found.Value,Read(found.Value));}
            catch(Exception e){return Result<T>.Failure(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        }
        private static CombatCardView View(OwnerRef owner,CardRecord c)=>new CombatCardView(c.Id,c.Definition,owner,c.Zone,
            c.Zone==CardZone.DrawPile?(int?)null:c.Position,c.Tags,c.NativeInstance);
        private static CardZoneSnapshot Snapshot(Battle b,CardBoard board)
        {
            var visible=board.Cards.OrderBy(c=>c.Zone).ThenBy(c=>c.Zone==CardZone.DrawPile?0:c.Position)
                .ThenBy(c=>c.Zone==CardZone.DrawPile?c.Id:"",StringComparer.Ordinal).Select(c=>View(b.Owner,c));
            return new CardZoneSnapshot(b.Scope,b.Owner,new Revision(b.Revision),board.Capacity,board.Cards.Count(c=>c.Zone==CardZone.QueuedHand),board.Turn,visible);
        }
        private static Result<CardCostQuote> Quote(Battle b,CardBoard board,string id,string? intent)
        {
            var card=board.Find(id); if(card==null)return Result<CardCostQuote>.Failure(CoreErrorCode.SourceUnavailable,"Physical card disappeared.");
            return Result<CardCostQuote>.Success(b.Costs.Quote(b.Scope,b.Owner,board,card,intent,new Revision(b.Revision)));
        }
        internal CardCostQuote? NativeQuote(string instance,string? intent)
        {var scope=Current;if(!scope.HasValue)return null;var q=Query(host,scope.Value,Player,(b,d)=>Quote(b,d,instance,intent));return q.IsSuccess?q.Value:null;}
        private static Result<Unit> Playable(CardBoard board,CardRecord? card,CardCostQuote quote,string? target)
        {
            if(card==null || card.Zone!=CardZone.Hand || !card.Usable || !board.Playable)
                return CostLedger.Fail(CoreErrorCode.SourceUnavailable,"The physical card or player turn is unavailable.");
            if(!quote.CanPay)return CostLedger.Fail(CoreErrorCode.InvalidInput,"Insufficient energy for threshold or debit.");
            if(card.NeedsTarget && (target==null || !card.Targets.Contains(target,StringComparer.Ordinal)) || !card.NeedsTarget && target!=null)
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"A legal visible target is required for this card.");
            return CostLedger.Ok();
        }
        private Result<StepId> Stage(SessionAccess access,IStagingContext stage,OwnerRef actor,Revision? expected,string target,
            Func<Battle,CardBoard,Result<Unit>> check,Action<Battle,CardBoard> apply,Action? committed=null)
        {
            if(stage==null)return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing parent operation.");
            var permission=operations.ValidateStaging(access,stage);if(!permission.IsSuccess)return Result<StepId>.Failure(permission.Error);
            Result<Unit> Verify()=>Query(access,stage.Scope,actor,(b,x)=>expected.HasValue && b.Revision!=expected.Value.Value?
                CostLedger.Fail(CoreErrorCode.StaleRevision,"The battle cards, energy or cost declarations changed."):check(b,x));
            var ready=Verify();if(!ready.IsSuccess)return Result<StepId>.Failure(ready.Error);
            return operations.StageNativeStep(access,stage,"combat/card/"+target,Verify,()=>
            {var match=Context(access,stage.Scope,actor);if(!match.IsSuccess)throw new InvalidOperationException(match.Error.Message);
                var board=Read(match.Value);apply(match.Value,board);},committed);
        }
        private void Append<T>(ScopeRef scope,string intent,AppendPoint<T> point,T value,RegistrationFrame? captured=null)
        {
            var begin=commands.BeginOperation(new OperationRequest(scope,intent,Player,point.Id));
            if(!begin.IsSuccess){Log("event=combat.card-fact-rejected point="+point.Id+" reason="+begin.Error.Message);return;}
            var start=begin.Value;
            var done=start.Transaction!=null?commands.Commit(start.Transaction):commands.GetOperationResult(start.Operation);
            if(!done.IsSuccess || done.Value.Status!=OperationStatus.Committed)return;
            var frame=captured??registrations.Capture(scope,start.Operation,new Revision(battles.TryGetValue(scope,out var b)?b.Revision:0),point.Id);
            var steps=frame.Append(point,()=>value,done.Value,operations.RunChild);
            if(!steps.IsSuccess)Log("event=combat.card-fact-rejected point="+point.Id+" reason="+steps.Error.Message);
        }
        private sealed partial class Bound:ICombatCardApi
        {
            private readonly CombatCardService world;
            private readonly SessionAccess access;
            internal Bound(CombatCardService world,SessionAccess access){this.world=world;this.access=access;}
            public Result<CardZoneSnapshot> GetCardZones(ScopeRef scope,OwnerRef owner)=>world.Query(access,scope,owner,(b,x)=>Result<CardZoneSnapshot>.Success(Snapshot(b,x)));
            public Result<CardCostQuote> GetCardCostQuote(ScopeRef scope,OwnerRef owner,string instance,string? intentId=null)=>
                world.Query(access,scope,owner,(b,x)=>world.PriceReady(scope)?Quote(b,x,instance,intentId):Result<CardCostQuote>.Failure(CoreErrorCode.SourceUnavailable,PendingNativeCost));
            public Result<IReadOnlyList<LegalCardAction>> GetLegalCardActions(ScopeRef scope,OwnerRef owner,string? intentId=null)=>
                world.Query(access,scope,owner,(b,x)=>!world.PriceReady(scope)?Result<IReadOnlyList<LegalCardAction>>.Failure(CoreErrorCode.SourceUnavailable,PendingNativeCost):Result<IReadOnlyList<LegalCardAction>>.Success(x.Cards.Where(c=>c.Zone==CardZone.Hand).Select(c=>
                {var q=Quote(b,x,c.Id,intentId).Value;var ok=Playable(x,c,q,c.NeedsTarget?c.Targets.FirstOrDefault():null);
                 return new LegalCardAction(View(owner,c),q,ok.IsSuccess,c.NeedsTarget,ok.IsSuccess?"":ok.Error.Message,c.Targets);}).ToArray()));
            public Result<IReadOnlyList<CardCostContribution>> GetCostModifiers(ScopeRef scope,OwnerRef owner)=>world.Query(access,scope,owner,(b,x)=>Result<IReadOnlyList<CardCostContribution>>.Success(b.Costs.List()));
            public Result<IReadOnlyList<CostConsumption>> GetCostConsumption(ScopeRef scope,OwnerRef owner)=>world.Query(access,scope,owner,(b,x)=>Result<IReadOnlyList<CostConsumption>>.Success(b.Costs.Consumption()));
            private Result<StepId> Change(IStagingContext stage,OwnerRef owner,string id,CostModifierSpec? spec,Revision? expected)=>
                world.Stage(access,stage,owner,null,"cost/"+access.Provider.Value+"/"+id,
                    (b,x)=>spec?.Lifetime==CostLifetime.Run && string.IsNullOrEmpty(x.Save)?CostLedger.Fail(CoreErrorCode.SourceUnavailable,"Missing stable native save identity."):
                    b.Costs.Check(access.Provider.Value,id,spec,expected),(b,x)=>b.Costs.Change(access.Provider.Value,id,spec,expected,x),()=>world.Source?.RefreshCosts());
            public Result<StepId> ApplyCardCostModifier(IStagingContext stage,OwnerRef owner,CostModifierSpec spec)=>spec==null?
                Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing cost declaration."):Change(stage,owner,spec.LocalId,spec,null);
            public Result<StepId> UpdateCardCostModifier(IStagingContext stage,OwnerRef owner,Revision expected,CostModifierSpec spec)=>spec==null?
                Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing cost declaration."):Change(stage,owner,spec.LocalId,spec,expected);
            public Result<StepId> RemoveCardCostModifier(IStagingContext stage,OwnerRef owner,string localId,Revision expected)=>Change(stage,owner,localId,null,expected);
            public Result<StepId> TransformCard(IStagingContext stage,OwnerRef owner,Revision expected,string instance,string nativeId)=>
                world.Stage(access,stage,owner,expected,"transform/"+instance,(b,x)=>x.Find(instance)?.Zone==CardZone.Hand && world.Source!.CanGenerate(nativeId)?
                CostLedger.Ok():CostLedger.Fail(CoreErrorCode.SourceUnavailable,"The hand binding or target definition disappeared."),(b,x)=>
                {
                    var before=x.Find(instance)!;string prior=before.Definition;var from=before.Zone;world.Source!.Transform(instance,nativeId);
                    var actual=world.Read(b).Find(instance);b.Mutations[stage.Operation]=new CardMutationReceipt(stage.Operation,CardMutationKind.Transform,instance,actual?.Id,
                        prior,actual?.Definition??nativeId,from,actual?.Zone??from,actual!=null?HandOutcome.Kept:HandOutcome.NeedsReconciliation);
                });
            public Result<StepId> CopyCard(IStagingContext stage,OwnerRef owner,Revision expected,string instance,CardZone destination)=>
                CopyCard(stage,owner,expected,instance,destination,new OverflowPolicy());
        }
    }
}
