#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Registration;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Cards
{
    internal interface IDrawBatchHost
    {
        void DrawBatch(OwnerRef owner,int count,Action consume);
    }

    internal sealed partial class CombatCardService
    {
        private static Result<Unit> EntryValid(HandEntryRequest? request,OverflowPolicy? policy,CardBoard board,ICombatCardHost host)
        {
            if(request==null || policy==null || !Enum.IsDefined(typeof(HandEntryKind),request.Kind) || request.Count<=0 || request.Count>128)
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"Missing entry, policy, or valid bounded count.");
            if(request.Kind==HandEntryKind.Draw && (request.Source!=CardZone.DrawPile || request.InstanceId!=null || request.NativeId!=null) ||
                request.Kind==HandEntryKind.Take && request.NativeId!=null ||
                request.Kind==HandEntryKind.Generate && (request.InstanceId!=null || request.Source is not (CardZone.Generated or CardZone.DrawPile)))
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"Entry source and identity must match the requested hand operation.");
            if(request.Kind==HandEntryKind.Take && (request.Count!=1 || board.Find(request.InstanceId)?.Zone!=request.Source ||
                request.Source!=CardZone.DrawPile && request.Source!=CardZone.Discard && request.Source!=CardZone.Preemptive))
                return CostLedger.Fail(CoreErrorCode.SourceUnavailable,"The specified physical card is absent from its named source.");
            if(request.Kind==HandEntryKind.Generate && (string.IsNullOrEmpty(request.NativeId) || !host.CanGenerate(request.NativeId!)))
                return CostLedger.Fail(CoreErrorCode.SourceUnavailable,"The requested generation definition is unavailable.");
            return PolicyValid(policy);
        }
        private static Result<Unit> PolicyValid(OverflowPolicy p)
        {
            if(!Enum.IsDefined(typeof(OverflowKind),p.Kind))return CostLedger.Fail(CoreErrorCode.InvalidInput,"Unknown overflow policy.");
            if(p.Kind==OverflowKind.RouteTo && p.Destination!=CardZone.DrawPile && p.Destination!=CardZone.Discard && p.Destination!=CardZone.Removed)
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"Routing requires a concrete pile or battle removal.");
            if(p.Kind==OverflowKind.Defer && (p.WaitTurns<1 || p.WaitTurns>99 || p.Fallback==null || p.Fallback.Kind==OverflowKind.Defer ||
                p.Fallback.Kind==OverflowKind.Named || p.Fallback.Kind==OverflowKind.ReplaceHandCard || !PolicyValid(p.Fallback).IsSuccess))
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"A bounded wait with a terminal fallback is required.");
            if(p.Kind==OverflowKind.Named && (string.IsNullOrWhiteSpace(p.NamedId) || string.IsNullOrWhiteSpace(p.NamedProvider)))
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"A named policy needs its provider and local ID.");
            if(p.Kind==OverflowKind.ReplaceHandCard && p.Destination!=CardZone.Discard && p.Destination!=CardZone.DrawPile && p.Destination!=CardZone.Removed)
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"A replacement needs a valid destination for the displaced physical card.");
            return CostLedger.Ok();
        }
        private Result<OverflowPolicy> Effective(Battle b,CardBoard board,OperationId op,HandEntryRequest req,OverflowPolicy declared)
        {
            string source="Card."+req.Kind;
            var preview=new HandEntryPreview(Snapshot(b,board),board.Vacancies,req,declared);
            var frame=registrations.Capture(b.Scope,op,new Revision(b.Revision),source);
            var selected=frame.Transform(CombatCardPoints.DrawInput,()=>preview,(provider,error)=>Diag.For(Log, "combat.draw-hook-rejected")?.Write(("provider", provider), ("reason", error.Message)));
            if(!selected.IsSuccess)return Result<OverflowPolicy>.Failure(selected.Error);
            var unique=selected.Value.Where(x=>x!=null && PolicyValid(x).IsSuccess).GroupBy(x=>JsonConvert.SerializeObject(x)).ToArray();
            var p=unique.Length==1?unique[0].First():declared;
            if(unique.Length>1)Diag.For(Log, "combat.overflow-conflict")?.Write(("operation", op));
            if(p.Kind!=OverflowKind.Named)return Result<OverflowPolicy>.Success(p);
            string identity=p.NamedProvider+"/"+p.NamedId;
            var namedFrame=registrations.Capture(b.Scope,op,new Revision(b.Revision),"Overflow."+identity);
            var actual=new List<OverflowPolicy>();
            var named=namedFrame.Transform(CombatCardPoints.Overflow,()=>preview,(provider,error)=>Diag.For(Log, "combat.named-overflow-rejected")?.Write(("provider", provider), ("reason", error.Message)),
                (provider,value)=>{if(provider.Value==p.NamedProvider && value!=null)actual.Add(value);});
            if(!named.IsSuccess)return Result<OverflowPolicy>.Failure(named.Error);
            return actual.Count==1 && actual[0].Kind!=OverflowKind.Named && PolicyValid(actual[0]).IsSuccess?Result<OverflowPolicy>.Success(actual[0]):
                Result<OverflowPolicy>.Failure(CoreErrorCode.SourceUnavailable,"Named overflow strategy is unavailable or recursive: "+identity);
        }
        private static bool CanDisplace(CardRecord? card)=>card!=null && card.Zone==CardZone.Hand &&
            !card.Tags.Contains("Froze") && !card.Tags.Contains("Retain");
        private static HandEntryRequest One(HandEntryRequest req,string? id=null)=>new HandEntryRequest(req.Kind,id??req.InstanceId,req.NativeId,req.Source);
        private string? Acquire(HandEntryRequest req)=>req.Kind==HandEntryKind.Generate?Source!.Generate(req.NativeId!):
            req.Kind==HandEntryKind.Draw?Source!.TopDraw(true):req.InstanceId;
        internal Func<ScopeRef,OperationId,string,bool>? CheckGeneratedSource;
        internal Action<ScopeRef,OperationId,string,string>? OnGenerated;
        private HandEntryLine ExecuteLine(Battle b,CardBoard board,OperationId op,int line,HandEntryRequest req,OverflowPolicy policy,string? supplied=null,string? cloneFrom=null,Dictionary<string,long>? inherit=null,Aura.Core.Hosting.Modules.SessionAccess? issuer=null,bool observedFull=false)
        {
            CardZone origin=req.Kind==HandEntryKind.Generate?CardZone.Generated:req.Source;
            var existing=board.Find(req.InstanceId);
            string? id=req.InstanceId,definition=existing?.Definition??req.NativeId;
            string? Materialize()
            {
                if(supplied!=null)return supplied;
                if(cloneFrom!=null){string copy=Source!.Clone(cloneFrom);b.Costs.Inherit(copy,inherit);return copy;}
                if(req.Kind!=HandEntryKind.Generate)return Acquire(req);
                b.OriginalGenerations.Remove(op,out var original);
                if(original!=null&&!original.CanGenerate())
                    throw new InvalidOperationException("原生成请求的玩家或战斗已结束。");
                if(CheckGeneratedSource?.Invoke(b.Scope,op,req.NativeId!)==false)
                    throw new InvalidOperationException("The accepted physical card definition has changed.");
                string? physical=Acquire(req);
                if(physical!=null)
                {
                    original?.Prepare?.Invoke(physical);
                    OnGenerated?.Invoke(b.Scope,op,req.NativeId!,physical);
                }
                return physical;
            }
            HandEntryLine End(CardZone destination,HandOutcome outcome,string why="",string? displaced=null)
            {
                if(outcome==HandOutcome.Routed&&destination is CardZone.DrawPile or CardZone.Discard&&req.Kind!=HandEntryKind.Draw&&
                    id!=null&&definition!=null&&Source!.Read(b.Owner).Find(id)?.Zone==destination)
                    ReceivedInPile(id,definition);
                return new HandEntryLine(id,definition,origin,destination,outcome,why,displaced);
            }
            if(req.Kind==HandEntryKind.Take && (existing==null || existing.Zone!=req.Source))
                return End(origin,HandOutcome.Rejected,"Original instance left its source.");
            // The native batch may free a slot in EndCreateCardItem. Never displace or wait for a slot
            // that is already available. Explicit routing still belongs to the observed full branch.
            bool full=board.Vacancies==0 || observedFull && policy.Kind is not (OverflowKind.Defer or OverflowKind.ReplaceHandCard);
            if(full)
            {
                switch(policy.Kind)
                {
                    case OverflowKind.Native:
                        if(req.Kind==HandEntryKind.Draw)
                        {Source!.NativeFull(req,null);return End(origin,HandOutcome.Kept,"Native draw reports a full hand before consuming the pile.");}
                        id=Materialize();
                        if(id==null)return End(origin,HandOutcome.Rejected,"缺少可入手的原件。");
                        Source!.NativeFull(req,id);
                        var observed=Source.Read(b.Owner).Find(id);
                        return observed?.Zone==CardZone.DrawPile
                            ?End(CardZone.DrawPile,HandOutcome.Routed,"满手，原件已回到抽牌堆。")
                            :End(observed?.Zone??origin,HandOutcome.NeedsReconciliation,"无法确认满手原件已回到抽牌堆。");
                    case OverflowKind.KeepSource:return End(origin,req.Kind==HandEntryKind.Generate?HandOutcome.NotGenerated:HandOutcome.Kept);
                    case OverflowKind.Reject:return End(origin,HandOutcome.Rejected,"No unreserved hand slot.");
                    case OverflowKind.Defer:
                    case OverflowKind.ReplaceHandCard when string.IsNullOrEmpty(policy.DisplacedInstance):
                        // Preserve the accepted copy's data while its original can transform or leave the battle.
                        if(NeedsIssuer(policy) && issuer?.IsActive!=true)
                            return End(origin,HandOutcome.Rejected,"替换请求缺少有效的发起模块。");
                        string? frozen=supplied??(cloneFrom!=null?Materialize():null);
                        if(frozen!=null)id=frozen;
                        var wait=new Deferred{Issuer=NeedsIssuer(policy)?issuer:null,Operation=op,Line=line,Request=One(req),Policy=policy,Turns=policy.WaitTurns,Turn=board.Turn,Existing=frozen};
                        b.Waiting.Add(wait);
                        if(wait.Issuer!=null)
                        {
                            wait.Cleanup=()=>
                            {
                                if(!b.Waiting.Remove(wait))return;
                                ReplaceLine(b,op,line,End(origin,HandOutcome.Cancelled,"发起模块已关闭。"));
                            };
                            wait.Issuer.OnClose(wait.Cleanup);
                        }
                        return End(origin,HandOutcome.Waiting,policy.Kind==OverflowKind.Defer?"Waiting for a slot.":"Waiting for an explicit replacement decision.");
                    case OverflowKind.ReplaceHandCard:
                        if(!CanDisplace(board.Find(policy.DisplacedInstance)))return End(origin,HandOutcome.Rejected,"Selected card disappeared, is retained or is frozen.");
                        break;
                }
            }
            id=Materialize();
            if(id==null)return End(origin,HandOutcome.Rejected,"The draw pile and permitted discard refill have no card.");
            definition??=board.Find(id)?.Definition;
            if(full && (policy.Kind==OverflowKind.RemoveFromBattle || policy.Kind==OverflowKind.RouteTo))
            {
                var dest=policy.Kind==OverflowKind.RemoveFromBattle?CardZone.Removed:policy.Destination;
                Source!.Move(id,dest,policy.Position);
                if(req.Kind==HandEntryKind.Generate)
                {
                    var observed=Source.Read(b.Owner).Find(id);
                    if(observed?.Zone!=dest)return End(observed?.Zone??origin,HandOutcome.NeedsReconciliation,"无法确认生成原件的溢出去向。");
                }
                return End(dest,dest==CardZone.Removed?HandOutcome.Removed:HandOutcome.Routed);
            }
            if(full && policy.Kind==OverflowKind.ReplaceHandCard)Source!.Move(policy.DisplacedInstance!,policy.Destination,policy.Position);
            if(!b.EntryCauses.TryGetValue(op,out var cause))b.EntryCauses.Add(op,cause=new RuleLink(op,RuleLink.Current));
            b.ArrivalCauses[id]=cause;
            Source!.Queue(id);
            var actual=Source.Read(b.Owner).Find(id);
            if(actual?.Zone==CardZone.Hand)return End(CardZone.Hand,full?HandOutcome.Replaced:HandOutcome.Entered,displaced:full?policy.DisplacedInstance:null);
            if(actual?.Zone!=CardZone.QueuedHand)return End(actual?.Zone??origin,HandOutcome.NeedsReconciliation,"Native queue binding was not observed.");
            if(!b.Pending.TryGetValue(id,out var listeners))b.Pending.Add(id,listeners=new List<(OperationId,int)>());
            listeners.Add((op,line));
            return End(CardZone.QueuedHand,HandOutcome.Queued,displaced:full?policy.DisplacedInstance:null);
        }
        private static bool NeedsIssuer(OverflowPolicy policy) =>
            policy.Kind==OverflowKind.ReplaceHandCard && string.IsNullOrEmpty(policy.DisplacedInstance);

        private void Resume(Battle battle,CardBoard board,Deferred wait,OverflowPolicy? policy,bool propagate)
        {
            RemoveWait(battle,wait);
            var original=battle.Entries[wait.Operation].Lines[wait.Line];
            try
            {
                var result=policy==null
                    ?new HandEntryLine(original.InstanceId,original.NativeId,original.Source,original.Source,HandOutcome.Cancelled,"已取消替换。")
                    :ExecuteLine(battle,board,wait.Operation,wait.Line,wait.Request,policy,wait.Existing);
                ReplaceLine(battle,wait.Operation,wait.Line,result,!propagate);
            }
            catch(Exception error)
            {
                // A drop script may already have consumed the displaced card. Never repeat this line.
                ReplaceLine(battle,wait.Operation,wait.Line,new HandEntryLine(original.InstanceId,original.NativeId,
                    original.Source,original.Source,HandOutcome.NeedsReconciliation,error.GetBaseException().Message,policy?.DisplacedInstance));
                Diag.For(Log,"combat.hand-resume-uncertain")?.Write(("operation",wait.Operation),("line",wait.Line),("reason",error.Message));
                if(propagate)throw;
            }
        }

        private static void RemoveWait(Battle battle,Deferred wait)
        {
            battle.Waiting.Remove(wait);
            if(wait.Cleanup!=null)wait.Issuer!.RemoveCleanup(wait.Cleanup);
        }

        private void ReplaceLine(Battle b,OperationId op,int index,HandEntryLine line,bool notify=true)
        {
            if(!b.Entries.TryGetValue(op,out var previous) || index<0 || index>=previous.Lines.Count)return;
            var rows=previous.Lines.ToArray();rows[index]=line;b.Entries[op]=new HandEntryReceipt(op,rows);
            if(notify)TryResolveEntry(b,op);
        }
        internal string HandArrival(ScopeRef scope,OwnerRef owner,string physical)
        {
            if(battles.TryGetValue(scope,out var battle)&&battle.Owner.Equals(owner)&&battle.HandArrivals.TryGetValue(physical,out var arrival))return arrival;
            return "";
        }
        internal event Action<ScopeRef,OwnerRef,string,string,string>? NativeHandEntered;
        internal event Action<ScopeRef,OwnerRef,string,string,string>? NativePileReceived;
        internal void ReceivedInPile(string instance,string definition)
        {
            if(Current is {} scope)NativePileReceived?.Invoke(scope,Player,instance,definition,Guid.NewGuid().ToString("N"));
        }
        private void SubmittedEntry(Battle b,OperationId op)
        {
            b.SubmittedEntries.Add(op);
            if(!b.EntryCauses.ContainsKey(op))b.EntryCauses.Add(op,new RuleLink(op,RuleLink.Current));
            TryResolveEntry(b,op);
        }
        private void TryResolveEntry(Battle b,OperationId op)
        {
            if(!b.SubmittedEntries.Contains(op) || b.BuildingEntries.ContainsKey(op) || !b.Entries.TryGetValue(op,out var receipt) ||
                receipt.Lines.Any(l=>l.Outcome is HandOutcome.Waiting or HandOutcome.Queued))return;
            b.SubmittedEntries.Remove(op);
            using var cause=b.EntryCauses[op].Enter();
            b.EntryCauses.Remove(op);
            bool uncertain=receipt.Lines.Any(l=>l.Outcome==HandOutcome.NeedsReconciliation);
            b.EntryFrames.Remove(op,out var captured);
            if(!uncertain)Append(b.Scope,"card/entry-result/"+op.Value,CombatCardPoints.HandEntryResolved,receipt,captured);
            var applied=receipt.Lines.All(l=>l.Outcome is HandOutcome.Entered or HandOutcome.Replaced);
            registrations.Schedule.Report(b.Scope,op,RuleMilestone.Applied,uncertain?RuleDecision.Uncertain:
                applied?RuleDecision.Continue:RuleDecision.Cancel);
            registrations.Schedule.Report(b.Scope,op,RuleMilestone.Resolved,uncertain?RuleDecision.Uncertain:RuleDecision.Continue);
        }
        internal sealed class Arrival
        {
            internal CombatCardFact Fact=null!;
            internal RegistrationFrame? Late;
            internal bool Delivered;
            internal RuleLink? Cause;
            internal OperationId[] Operations=Array.Empty<OperationId>();
        }
        internal bool HandEntryReturned(ScopeRef scope,OperationId operation)=>
            battles.TryGetValue(scope,out var battle)&&battle.Entries.TryGetValue(operation,out var receipt)&&
            !battle.BuildingEntries.ContainsKey(operation)&&!battle.SubmittedEntries.Contains(operation)&&
            receipt.Lines.All(line=>line.Outcome is not (HandOutcome.Waiting or HandOutcome.Queued or HandOutcome.NeedsReconciliation));
        internal Arrival? RegisteredHand(string instance,string definition,bool early=true)
        {
            var scope=Current;if(!scope.HasValue || Source is NativeCombatCards native && !native.IsLocalBattle(Player))return null;
            var found=Context(host,scope.Value,Player);if(!found.IsSuccess)return null;
            var b=found.Value;
            // Claim only this arrival before any listener can requeue the same physical card.
            b.ArrivalCauses.Remove(instance,out var cause);
            b.Pending.Remove(instance,out var listeners);
            var operations=listeners?.Select(x=>x.op).Distinct().ToArray()??Array.Empty<OperationId>();
            foreach(var op in operations)
            {
                b.BuildingEntries.TryGetValue(op,out int building);
                b.BuildingEntries[op]=building+1;
            }
            if(listeners!=null)
                foreach(var listener in listeners)
                    if(b.Entries.TryGetValue(listener.op,out var receipt))
                    {
                        var line=receipt.Lines[listener.line];
                        ReplaceLine(b,listener.op,listener.line,new HandEntryLine(instance,definition,line.Source,
                            CardZone.Hand,line.DisplacedInstance==null?HandOutcome.Entered:HandOutcome.Replaced,"",line.DisplacedInstance),false);
                    }
            var id="hand/"+Guid.NewGuid().ToString("N");
            var source=cause?.Operation;
            cause??=new RuleLink(new OperationId(id),RuleLink.Current);
            using var active=cause.Enter();
            b.HandArrivals[instance]=id;
            string[]? tags=null;
            if(registrations.HasHook(b.Scope,CombatCardPoints.HandRegistered,CombatCardPoints.EnteredHand))
            {
                try{tags=Read(b).Find(instance)?.Tags.ToArray();}
                catch(Exception error){host.ReportCapability("Combat.HandRegistered",1,error);}
            }
            var fact=new CombatCardFact(b.Scope,Player,instance,definition,id,CardZone.Hand,tags,new Revision(b.Revision),source);
            var late=Freeze(b,CombatCardPoints.EnteredHand);
            if(early)Append(b.Scope,id+"/registered",CombatCardPoints.HandRegistered,fact,Freeze(b,CombatCardPoints.HandRegistered));
            return new Arrival{Fact=fact,Late=late,Cause=cause,Operations=operations};
        }
        internal void Entered(string instance,string definition,Arrival? registered=null)
        {
            var scope=Current;if(!scope.HasValue)return;
            var found=Context(host,scope.Value,Player);if(!found.IsSuccess)return;var b=found.Value;
            var arrival=registered??RegisteredHand(instance,definition,false);
            if(arrival==null || arrival.Delivered || !arrival.Fact.Battle.Equals(b.Scope))return;
            arrival.Delivered=true;
            var fact=arrival.Fact;
            using var active=arrival.Cause?.Enter();
            Append(scope.Value,fact.ActionId,CombatCardPoints.EnteredHand,fact,arrival.Late);
            NativeHandEntered?.Invoke(scope.Value,Player,instance,definition,fact.ActionId);
            foreach(var op in arrival.Operations)
            {
                int remaining=b.BuildingEntries[op]-1;
                if(remaining==0)b.BuildingEntries.Remove(op);else b.BuildingEntries[op]=remaining;
                TryResolveEntry(b,op);
            }
            SampleZones(scope.Value);
        }
        internal void Pump()
        {
            var scope=Current;if(!scope.HasValue || !battles.TryGetValue(scope.Value,out var b) || b.Draining)return;
            if(b.Waiting.Count==0 && !HasCardWatchers)return;
            if(Source is NativeCombatCards nativeHost && !nativeHost.IsLocalBattle(b.Owner))return;
            SampleZones(scope.Value);
            if(b.Waiting.Count==0)return;
            b.Draining=true;
            try
            {
                foreach(var wait in b.Waiting.ToArray())
                {
                    if(wait.Policy.Kind!=OverflowKind.Defer || !b.Waiting.Contains(wait))continue;
                    // A previous continuation can end the battle, replace its owner or drain another row.
                    if(!scope.Equals(Current) || !battles.TryGetValue(scope.Value,out var live) || live!=b ||
                        Source==null || Source is NativeCombatCards current && !current.IsLocalBattle(b.Owner))break;
                    var board=Read(b);
                    if(board.Turn!=wait.Turn){wait.Turn=board.Turn;wait.Turns--;}
                    if(board.Vacancies==0 && wait.Turns>0)continue;
                    Resume(b,board,wait,board.Vacancies>0?wait.Policy:wait.Policy.Fallback!,false);
                }
            }
            finally{b.Draining=false;}
        }
        private sealed partial class Bound
        {
            public Result<HandEntryPreview> PreviewHandEntry(ScopeRef scope,OwnerRef owner,HandEntryRequest req,OverflowPolicy policy)=>
                world.Query(access,scope,owner,(b,x)=>{var check=EntryValid(req,policy,x,world.Source!);return check.IsSuccess?
                    Result<HandEntryPreview>.Success(new HandEntryPreview(Snapshot(b,x),x.Vacancies,req,policy)):Result<HandEntryPreview>.Failure(check.Error);});
            public Result<RegistrationHandle> RegisterOverflowPolicy(ScopeRef scope,string localId,string semanticVersion,Func<HandEntryPreview,Result<OverflowPolicy>> resolve)
            {
                if(resolve==null || string.IsNullOrWhiteSpace(localId) || localId.Contains("/"))return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"Invalid named overflow declaration.");
                var decl=new HookDeclaration("Overflow."+localId,scope,"ResolveOverflow."+localId,semanticVersion,new[]{"Overflow."+access.Provider.Value+"/"+localId});
                return world.registrations.Bind(access).RegisterHook(decl,CombatCardPoints.Overflow,x=>resolve(x.Snapshot));
            }
            public Result<StepId> RequestHandEntry(IStagingContext stage,OwnerRef owner,Revision expected,HandEntryRequest req,OverflowPolicy policy)
            {
                if(stage==null)return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing parent transaction.");
                var permission=world.operations.ValidateStaging(access,stage);
                if(!permission.IsSuccess)return Result<StepId>.Failure(permission.Error);
                var frozen=world.Query(access,stage.Scope,owner,(b,x)=>
                {
                    if(b.Revision!=expected.Value)return Result<OverflowPolicy>.Failure(CoreErrorCode.StaleRevision,"入手前牌区修订已变化。");
                    var check=EntryValid(req,policy,x,world.Source!);
                    return check.IsSuccess?world.Effective(b,x,stage.Operation,req,policy):Result<OverflowPolicy>.Failure(check.Error);
                });
                if(!frozen.IsSuccess)return Result<StepId>.Failure(frozen.Error);
                return world.Stage(access,stage,owner,expected,"hand/"+stage.Operation,(b,x)=>
                {
                    var check=EntryValid(req,frozen.Value,x,world.Source!);if(!check.IsSuccess)return check;
                    if(req.Atomic && (req.Count>x.Vacancies || req.Kind==HandEntryKind.Draw &&
                        req.Count>x.Cards.Count(c=>c.Zone==CardZone.DrawPile || c.Zone==CardZone.Discard)))
                        return CostLedger.Fail(CoreErrorCode.UnsupportedBoundary,"Every member of the atomic batch must have a known available slot and source before the first write.");
                    return CostLedger.Ok();
                },(b,x)=>
                {
                    b.EntryFrames[stage.Operation]=world.Freeze(b,CombatCardPoints.HandEntryResolved);
                    void Consume()
                    {
                        // Notification handlers can change capacity or even end the original battle.
                        var live=world.Context(access,stage.Scope,owner);
                        if(!live.IsSuccess || live.Value!=b)throw new InvalidOperationException("入手期间原战斗已失效。");
                        var now=world.Read(b);
                        if(req.Atomic && (req.Count>now.Vacancies || req.Kind==HandEntryKind.Draw &&
                            req.Count>now.Cards.Count(c=>c.Zone==CardZone.DrawPile || c.Zone==CardZone.Discard)))
                            throw new InvalidOperationException("入手通知后已不满足整批预留条件。");
                        for(int i=0;i<req.Count;i++)
                        {
                            void Record(HandEntryLine result)
                            {
                                // A nested callback may have completed an earlier row during this write.
                                IReadOnlyList<HandEntryLine> prior=i==0?Array.Empty<HandEntryLine>():b.Entries[stage.Operation].Lines;
                                b.Entries[stage.Operation]=new HandEntryReceipt(stage.Operation,prior.Append(result));
                            }
                            HandEntryLine line;
                            try
                            {
                                var active=world.Context(access,stage.Scope,owner);
                                if(!active.IsSuccess || active.Value!=b)throw new InvalidOperationException("原战斗已失效。");
                                line=world.ExecuteLine(b,i==0?now:world.Read(b),stage.Operation,i,One(req),frozen.Value,issuer:access);
                            }
                            catch(Exception error)
                            {
                                var origin=req.Kind==HandEntryKind.Generate?CardZone.Generated:req.Source;
                                line=new HandEntryLine(req.InstanceId,req.NativeId,origin,origin,
                                    HandOutcome.NeedsReconciliation,error.GetBaseException().Message,frozen.Value.DisplacedInstance);
                                Record(line);
                                throw;
                            }
                            Record(line);
                        }
                    }
                    if(!b.EntryCauses.TryGetValue(stage.Operation,out var cause))
                        b.EntryCauses.Add(stage.Operation,cause=new RuleLink(stage.Operation,RuleLink.Current));
                    using var chain=cause.Enter();
                    if(req.Kind==HandEntryKind.Draw && world.Source is IDrawBatchHost batch)batch.DrawBatch(owner,req.Count,Consume);
                    else Consume();
                },()=>{if(world.battles.TryGetValue(stage.Scope,out var live))world.SubmittedEntry(live,stage.Operation);},false);
            }
            public Result<HandEntryReceipt> GetHandEntry(ScopeRef scope,OwnerRef owner,OperationId operation)=>world.Query(access,scope,owner,(b,x)=>
                b.Entries.TryGetValue(operation,out var value)?Result<HandEntryReceipt>.Success(value):Result<HandEntryReceipt>.Failure(CoreErrorCode.SourceUnavailable,"Unknown hand operation."));
            public Result<StepId> ResolveHandReplacement(IStagingContext stage,OwnerRef owner,OperationId operation,string? displacedInstance)=>
                ResolveReplacement(stage,owner,operation,null,displacedInstance);
            public Result<StepId> ResolveReplacement(IStagingContext stage,OwnerRef owner,OperationId operation,int? targetLine,string? displacedInstance)
            {
                Deferred? selected=null;
                return world.Stage(access,stage,owner,null,"replacement/"+operation,(b,x)=>
                {
                    if(!targetLine.HasValue && b.Entries.TryGetValue(operation,out var receipt) && receipt.Lines.Count!=1)
                        return CostLedger.Fail(CoreErrorCode.InvalidInput,"多张等待需要指定原回执行号。");
                    var match=b.Waiting.FirstOrDefault(w=>w.Operation.Equals(operation) && w.Line==(targetLine??0) && w.Policy.Kind==OverflowKind.ReplaceHandCard);
                    if(match==null || selected!=null && selected!=match || displacedInstance!=null && !CanDisplace(x.Find(displacedInstance)))
                        return CostLedger.Fail(CoreErrorCode.SourceUnavailable,"Selection or replacement candidate is no longer valid.");
                    if(match.Issuer!=access)return CostLedger.Fail(CoreErrorCode.NotAuthorized,"仅原请求模块可以处理该替换。");
                    selected=match;return CostLedger.Ok();
                },(b,x)=>
                {
                    var wait=selected!;
                    var chosen=new OverflowPolicy(OverflowKind.ReplaceHandCard,wait.Policy.Destination,wait.Policy.Position,displacedInstance);
                    world.Resume(b,x,wait,displacedInstance==null?null:chosen,true);
                },()=>{if(world.battles.TryGetValue(stage.Scope,out var live))world.TryResolveEntry(live,operation);});
            }
        }
    }
}
