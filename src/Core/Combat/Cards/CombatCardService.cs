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
            private CardBoard? lastBoard;
            internal long Revision,Epoch;
            internal readonly Dictionary<OperationId,HandEntryReceipt> Entries=new Dictionary<OperationId,HandEntryReceipt>();
            internal readonly Dictionary<OperationId,OriginalGeneration> OriginalGenerations=new();
            internal readonly Dictionary<OperationId,CardPlayReceipt> Plays=new Dictionary<OperationId,CardPlayReceipt>();
            internal readonly Dictionary<OperationId,CardMutationReceipt> Mutations=new Dictionary<OperationId,CardMutationReceipt>();
            internal readonly Dictionary<OperationId,Aura.Core.Api.Capabilities.HandCapacityReceipt> CapacityChanges=new();
            internal readonly Dictionary<OperationId,Aura.Core.Api.Capabilities.CardMovement> Movements=new();
            internal readonly Dictionary<(string,string,string),Selection> Selections=new();
            internal readonly Dictionary<string,List<(OperationId op,int line)>> Pending=new Dictionary<string,List<(OperationId,int)>>(StringComparer.Ordinal);
            internal readonly Dictionary<string,RuleLink> ArrivalCauses=new(StringComparer.Ordinal);
            internal readonly Dictionary<OperationId,RuleLink> EntryCauses=new();
            internal readonly Dictionary<OperationId,RegistrationFrame?> EntryFrames=new();
            internal readonly HashSet<OperationId> SubmittedEntries=new();
            internal readonly Dictionary<OperationId,int> BuildingEntries=new();
            internal readonly Dictionary<string,string> HandArrivals=new Dictionary<string,string>(StringComparer.Ordinal);
            internal readonly List<Deferred> Waiting=new List<Deferred>();
            internal readonly Contributions Properties=new();
            private long propertyRevision;
            internal bool Draining;
            internal Battle(ScopeRef scope,OwnerRef owner,CostLedger costs){Scope=scope;Owner=owner;Costs=costs;}
            internal Revision Version(CardBoard board)
            {
                bool changed=lastBoard==null||!board.Matches(lastBoard);
                if(changed)lastBoard=board.CaptureRevision();
                if(changed||Epoch!=Costs.Epoch||propertyRevision!=Properties.Revision)
                { Revision++;propertyRevision=Properties.Revision;Epoch=Costs.Epoch; }
                return new Revision(Revision);
            }
        }
        internal sealed class Deferred
        {
            internal OperationId Operation;
            internal SessionAccess? Issuer;
            internal Action? Cleanup;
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
        internal Func<string,HashSet<string>,HashSet<string>>? CareerPhysicalTags;
        internal void RefreshHandTags(string id)=>native?.RefreshHandTags(id);
        internal CardCostQuote? DispatchQuote;
        internal string? DispatchPlay;
        private NativeCombatCards? native;
        private bool closed;
        internal CombatCardService(ScopeCatalog scopes,RegistrationRegistry registrations,OperationCoordinator operations,SessionAccess host,string dataRoot,Action<string> log)
        {this.scopes=scopes;this.registrations=registrations;this.operations=operations;this.host=host;this.dataRoot=dataRoot;Log=log;commands=operations.Bind(host);}
        internal ICombatCardApi Bind(SessionAccess access)=>new Bound(this,access);
        internal void AttachNative(){if(!closed){native??=new NativeCombatCards(this);Source=native;native.Attach();}}
        internal void CloseScope(ScopeRef scope)
        {StopObserving(scope);ClosePublished(scope);if(battles.TryGetValue(scope,out var b)){foreach(var wait in b.Waiting.ToArray())RemoveWait(b,wait);b.Costs.CloseBattle();battles.Remove(scope);native?.EndBattle();}}
        internal void Close(){closed=true;CloseNetwork();native?.Detach();foreach(var key in battles.Keys.ToArray())CloseScope(key);ledgers.Clear();Source=null;}
        internal ScopeRef? Current => scopes.OfKind(ScopeKind.Battle).Count==1?scopes.OfKind(ScopeKind.Battle)[0]:(ScopeRef?)null;
        internal OwnerRef Player => host.LocalPlayer;
        internal IEnumerable<(string Provider,CostModifierSpec Rule)> BattleDefinitionAdds(OwnerRef owner)
        {
            if(Current is not ScopeRef scope||!battles.TryGetValue(scope,out var battle)||!battle.Owner.Equals(owner))
                throw new InvalidOperationException("原玩家的战斗费用规则已经失效。");
            return battle.Costs.BattleDefinitionAdds().ToArray();
        }
        internal int? SnapshotFixedCost(OwnerRef owner,CardRecord card)
        {
            if(Current is not ScopeRef scope||!battles.TryGetValue(scope,out var battle)||!battle.Owner.Equals(owner))
                throw new InvalidOperationException("实牌费用的原战斗或持有者已失效。");
            return battle.Costs.SnapshotFixedCost(card);
        }
        internal string? GetBattleCardId(CardItem control)=>native?.KnownControl(control);
        internal bool CurrentLocalBattle(ScopeRef scope,OwnerRef owner)=>
            scope.Equals(Current)&&Source is NativeCombatCards source&&source.IsLocalBattle(owner);
        private Result<Battle> Context(SessionAccess access,ScopeRef scope,OwnerRef owner)
        {
            var allowed=access.CheckRead(scope);
            if(!allowed.IsSuccess)return Result<Battle>.Failure(allowed.Error);
            if(closed || !scopes.IsLive(scope))return Result<Battle>.Failure(CoreErrorCode.ScopeClosed,"The battle ended.");
            if(scope.Kind!=ScopeKind.Battle || Source==null)return Result<Battle>.Failure(CoreErrorCode.SourceUnavailable,"The native battle has not opened.");
            if(!access.HasLocalPlayer || owner.Kind!=OwnerKind.Player || !owner.Equals(access.LocalPlayer))
                return Result<Battle>.Failure(CoreErrorCode.NotAuthorized,"Only one's local physical hand is visible.");
            if(access!=host && Source is NativeCombatCards nativeHost &&
                (!scope.Equals(Current) || !nativeHost.IsLocalBattle(owner)))
                return Result<Battle>.Failure(CoreErrorCode.SourceUnavailable,"当前原生战斗与请求的本机角色不匹配。");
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
        private Result<T> Query<T>(SessionAccess access,ScopeRef scope,OwnerRef owner,Func<Battle,CardBoard,Result<T>> body,bool distinguishFaults=false)
        {
            var found=Context(access,scope,owner);
            if(!found.IsSuccess)return Result<T>.Failure(found.Error);
            try{return body(found.Value,Read(found.Value));}
            catch(Exception e)
            {
                // An invalid filter or an exception while pricing a card cannot be
                // fixed by waiting for the native hand to finish opening.
                var code=distinguishFaults&&e is not NativeCombatCards.HandNotReadyException
                    ?CoreErrorCode.NeedsReconciliation:CoreErrorCode.SourceUnavailable;
                return Result<T>.Failure(code,e.GetBaseException().Message);
            }
        }
        private static CombatCardView View(OwnerRef owner,CardRecord c)=>new CombatCardView(c.Id,c.Definition,owner,c.Zone,
            c.Zone is CardZone.DrawPile or CardZone.BetweenZones?(int?)null:c.Position,c.Tags,c.NativeInstance){InBattleDeck=c.InBattleDeck};
        private static CardZoneSnapshot Snapshot(Battle b,CardBoard board)
        {
            var visible=board.Cards.Concat(board.BetweenZones).OrderBy(c=>c.Zone).ThenBy(c=>c.Zone==CardZone.DrawPile?0:c.Position)
                .ThenBy(c=>c.Zone==CardZone.DrawPile?c.Id:"",StringComparer.Ordinal).Select(c=>View(b.Owner,c));
            return new CardZoneSnapshot(b.Scope,b.Owner,new Revision(b.Revision),board.Capacity,board.Cards.Count(c=>c.Zone==CardZone.QueuedHand),board.Turn,visible){BattleDeckComplete=board.RosterComplete};
        }
        internal Result<CombatCardView[]> SelectionSnapshot(SessionAccess access,ScopeRef scope,Func<CombatCardView,bool> eligible,bool quote,bool requiresBattleDeck,bool waitForPool)
            =>Query(access,scope,access.LocalPlayer,(battle,board)=>{
                if(requiresBattleDeck&&!board.RosterComplete)return Result<CombatCardView[]>.Failure(CoreErrorCode.SourceUnavailable,"本场卡组有尚未核实的实牌身份。");
                var snapshot=Snapshot(battle,board);
                CombatCardView[] filtered;
                using(ExecutionGuard.Restrict(access))filtered=snapshot.Cards.Where(eligible).ToArray();
                if(quote&&filtered.Length!=0)
                {
                    var byId=board.Cards.Concat(board.BetweenZones).ToDictionary(c=>c.Id,StringComparer.Ordinal);
                    foreach(var view in filtered)
                        view.CurrentCost=battle.Costs.Quote(battle.Scope,battle.Owner,board,byId[view.InstanceId],null,snapshot.Revision).Debit;
                }
                return Result<CombatCardView[]>.Success(filtered);
            },distinguishFaults:waitForPool);
        private static Result<CardCostQuote> Quote(Battle b,CardBoard board,string id,string? intent)
        {
            var card=board.Find(id); if(card==null)return Result<CardCostQuote>.Failure(CoreErrorCode.SourceUnavailable,"Physical card disappeared.");
            return Result<CardCostQuote>.Success(b.Costs.Quote(b.Scope,b.Owner,board,card,intent,new Revision(b.Revision)));
        }
        // One redraw uses one board revision. Actual plays and native payment
        // still perform their own fresh checks and never consume this projection.
        internal CardCostQuote?[]? HandPrices(string[] instances)
        {
            var scope=Current;
            if(!scope.HasValue)return null;
            var result=Query(host,scope.Value,Player,(b,board)=>
            {
                var quotes=new CardCostQuote?[instances.Length];
                for(int i=0;i<instances.Length;i++)
                {
                    var quote=Quote(b,board,instances[i],null);
                    if(quote.IsSuccess)quotes[i]=quote.Value;
                }
                return Result<CardCostQuote?[]>.Success(quotes);
            });
            return result.IsSuccess?result.Value:null;
        }
        internal CardCostQuote? NativeQuote(string instance,string? intent)
        {var scope=Current;if(!scope.HasValue)return null;var q=Query(host,scope.Value,Player,(b,d)=>Quote(b,d,instance,intent));return q.IsSuccess?q.Value:null;}
        private static Result<Unit> Playable(CardBoard board,CardRecord? card,CardCostQuote quote,string? target,bool ignoreEnergy=false)
        {
            if(card==null || card.Zone!=CardZone.Hand || !card.Usable || !board.Playable)
                return CostLedger.Fail(CoreErrorCode.SourceUnavailable,"The physical card or player turn is unavailable.");
            if(!ignoreEnergy&&!quote.CanPay)return CostLedger.Fail(CoreErrorCode.InvalidInput,"Insufficient energy for threshold or debit.");
            if(card.NeedsTarget && (target==null || !card.Targets.Contains(target,StringComparer.Ordinal)) || !card.NeedsTarget && target!=null)
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"A legal visible target is required for this card.");
            return CostLedger.Ok();
        }
        private Result<StepId> Stage(SessionAccess access,IStagingContext stage,OwnerRef actor,Revision? expected,string target,
            Func<Battle,CardBoard,Result<Unit>> check,Action<Battle,CardBoard> apply,Action? committed=null,bool? confirmsSettlement=null)
        {
            if(stage==null)return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing parent operation.");
            var permission=operations.ValidateStaging(access,stage);if(!permission.IsSuccess)return Result<StepId>.Failure(permission.Error);
            Result<Unit> Verify()=>Query(access,stage.Scope,actor,(b,x)=>expected.HasValue && b.Revision!=expected.Value.Value?
                CostLedger.Fail(CoreErrorCode.StaleRevision,"The battle cards, energy or cost declarations changed."):check(b,x));
            var ready=Verify();if(!ready.IsSuccess)return Result<StepId>.Failure(ready.Error);
            var staged=operations.StageNativeStep(access,stage,"combat/card/"+target,Verify,()=>
            {var match=Context(access,stage.Scope,actor);if(!match.IsSuccess)throw new InvalidOperationException(match.Error.Message);
                var board=Read(match.Value);apply(match.Value,board);},()=>{committed?.Invoke();SampleZones(stage.Scope);});
            if(staged.IsSuccess && confirmsSettlement.HasValue)registrations.Schedule.Supplies(stage,confirmsSettlement.Value);
            return staged;
        }
        private RegistrationFrame? Freeze(Battle battle,RegistrationPoint point)=>
            registrations.HasHook(battle.Scope,point)
                ?registrations.Capture(battle.Scope,new OperationId("capture/"+point.Id),new Revision(battle.Revision),point.Id):null;
        private void Append<T>(ScopeRef scope,string intent,AppendPoint<T> point,T value,RegistrationFrame? captured)
        {
            if(captured==null || Source is NativeCombatCards actual && !actual.IsLocalBattle(Player))return;
            var begin=commands.BeginOperation(new OperationRequest(scope,intent,Player,point.Id));
            if(!begin.IsSuccess){Diag.For(Log, "combat.card-fact-rejected")?.Write(("point", point.Id), ("reason", begin.Error.Message));return;}
            var start=begin.Value;
            var done=start.Transaction!=null?commands.Commit(start.Transaction):commands.GetOperationResult(start.Operation);
            if(!done.IsSuccess || done.Value.Status!=OperationStatus.Committed)return;
            var frame=captured.ForFact(start.Operation,new Revision(battles.TryGetValue(scope,out var b)?b.Revision:0));
            var steps=frame.Append(point,()=>value,done.Value,operations.RunChild);
            if(!steps.IsSuccess)Diag.For(Log, "combat.card-fact-rejected")?.Write(("point", point.Id), ("reason", steps.Error.Message));
        }
        private static LegalCardAction[] Actions(Battle b,CardBoard board,OwnerRef owner,string? intent)=>
            board.Cards.Where(c=>c.Zone==CardZone.Hand).Select(c=>
            {
                var q=Quote(b,board,c.Id,intent).Value;
                var target=c.NeedsTarget?c.Targets.FirstOrDefault():null;
                var ok=Playable(board,c,q,target);
                return new LegalCardAction(View(owner,c),q,ok.IsSuccess,c.NeedsTarget,ok.IsSuccess?"":ok.Error.Message,c.Targets)
                    {EligibleIgnoringEnergy=ok.IsSuccess||!q.CanPay&&Playable(board,c,q,target,true).IsSuccess};
            }).ToArray();

        // One host read for the entire observation. Neither a mutable board nor a quotation is cached across calls.
        internal Result<(LegalCardAction[] Actions,CardZoneSnapshot? Zones,bool Unmodified,bool Playable)> ReadSimulation(
            ScopeRef battle,OwnerRef player,bool zones)=>Query<(LegalCardAction[],CardZoneSnapshot?,bool,bool)>(host,battle,player,(b,x)=>
                !PriceReady(battle)?Result<(LegalCardAction[],CardZoneSnapshot?,bool,bool)>.Failure(CoreErrorCode.SourceUnavailable,PendingNativeCost):
                Result<(LegalCardAction[],CardZoneSnapshot?,bool,bool)>.Success((Actions(b,x,player,null),zones?Snapshot(b,x):null,b.Costs.List().Count==0,x.Playable)));

        private sealed partial class Bound:ICombatCardApi
        {
            private readonly CombatCardService world;
            private readonly SessionAccess access;
            internal Bound(CombatCardService world,SessionAccess access){this.world=world;this.access=access;}
            public Result<CardZoneSnapshot> GetCardZones(ScopeRef scope,OwnerRef owner)=>world.Query(access,scope,owner,(b,x)=>Result<CardZoneSnapshot>.Success(Snapshot(b,x)));
            public Result<CardCostQuote> GetCardCostQuote(ScopeRef scope,OwnerRef owner,string instance,string? intentId=null)=>
                world.Query(access,scope,owner,(b,x)=>world.PriceReady(scope)?Quote(b,x,instance,intentId):Result<CardCostQuote>.Failure(CoreErrorCode.SourceUnavailable,PendingNativeCost));
            public Result<IReadOnlyList<LegalCardAction>> GetLegalCardActions(ScopeRef scope,OwnerRef owner,string? intentId=null)=>
                world.Query(access,scope,owner,(b,x)=>!world.PriceReady(scope)?Result<IReadOnlyList<LegalCardAction>>.Failure(CoreErrorCode.SourceUnavailable,PendingNativeCost):
                    Result<IReadOnlyList<LegalCardAction>>.Success(Actions(b,x,owner,intentId)));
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
