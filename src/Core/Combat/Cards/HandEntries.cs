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
    internal sealed partial class CombatCardService
    {
        private static Result<Unit> EntryValid(HandEntryRequest? request,OverflowPolicy? policy,CardBoard board,ICombatCardHost host)
        {
            if(request==null || policy==null || !Enum.IsDefined(typeof(HandEntryKind),request.Kind) || request.Count<=0 || request.Count>128)
                return CostLedger.Fail(CoreErrorCode.InvalidInput,"Missing entry, policy, or valid bounded count.");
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
            var selected=frame.Transform(CombatCardPoints.DrawInput,()=>preview,(provider,error)=>Log("event=combat.draw-hook-rejected provider="+provider+" reason="+error.Message));
            if(!selected.IsSuccess)return Result<OverflowPolicy>.Failure(selected.Error);
            var unique=selected.Value.Where(x=>x!=null && PolicyValid(x).IsSuccess).GroupBy(x=>JsonConvert.SerializeObject(x)).ToArray();
            var p=unique.Length==1?unique[0].First():declared;
            if(unique.Length>1)Log("event=combat.overflow-conflict operation="+op);
            if(p.Kind!=OverflowKind.Named)return Result<OverflowPolicy>.Success(p);
            string identity=p.NamedProvider+"/"+p.NamedId;
            var namedFrame=registrations.Capture(b.Scope,op,new Revision(b.Revision),"Overflow."+identity);
            var actual=new List<OverflowPolicy>();
            var named=namedFrame.Transform(CombatCardPoints.Overflow,()=>preview,(provider,error)=>Log("event=combat.named-overflow-rejected provider="+provider+" reason="+error.Message),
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
        private HandEntryLine ExecuteLine(Battle b,CardBoard board,OperationId op,int line,HandEntryRequest req,OverflowPolicy policy,string? supplied=null,string? cloneFrom=null,Dictionary<string,long>? inherit=null)
        {
            CardZone origin=req.Kind==HandEntryKind.Generate?CardZone.Generated:req.Source;
            var existing=board.Find(req.InstanceId);
            string? id=req.InstanceId,definition=existing?.Definition??req.NativeId;
            string? Materialize()
            {
                if(supplied!=null)return supplied;
                if(cloneFrom!=null){string copy=Source!.Clone(cloneFrom);b.Costs.Inherit(copy,inherit);return copy;}
                if(req.Kind!=HandEntryKind.Generate)return Acquire(req);
                if(CheckGeneratedSource?.Invoke(b.Scope,op,req.NativeId!)==false)
                    throw new InvalidOperationException("The accepted physical card definition has changed.");
                string? physical=Acquire(req);
                if(physical!=null)OnGenerated?.Invoke(b.Scope,op,req.NativeId!,physical);
                return physical;
            }
            HandEntryLine End(CardZone destination,HandOutcome outcome,string why="",string? displaced=null)=>
                new HandEntryLine(id,definition,origin,destination,outcome,why,displaced);
            if(req.Kind==HandEntryKind.Take && (existing==null || existing.Zone!=req.Source))
                return End(origin,HandOutcome.Rejected,"Original instance left its source.");
            bool full=board.Vacancies==0;
            if(full)
            {
                switch(policy.Kind)
                {
                    case OverflowKind.Native:
                        if(req.Kind==HandEntryKind.Draw)
                        {Source!.NativeFull(req,null);return End(origin,HandOutcome.Kept,"Native draw reports a full hand before consuming the pile.");}
                        id=Materialize();Source!.NativeFull(req,id);return End(CardZone.DrawPile,HandOutcome.Routed,"Native explicit or generated input returns to the draw top.");
                    case OverflowKind.KeepSource:return End(origin,req.Kind==HandEntryKind.Generate?HandOutcome.NotGenerated:HandOutcome.Kept);
                    case OverflowKind.Reject:return End(origin,HandOutcome.Rejected,"No unreserved hand slot.");
                    case OverflowKind.Defer:
                    case OverflowKind.ReplaceHandCard when string.IsNullOrEmpty(policy.DisplacedInstance):
                        // Preserve the accepted copy's data while its original can transform or leave the battle.
                        string? frozen=supplied??(cloneFrom!=null?Materialize():null);
                        b.Waiting.Add(new Deferred{Operation=op,Line=line,Request=One(req),Policy=policy,Turns=policy.WaitTurns,Turn=board.Turn,Existing=frozen});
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
                Source!.Move(id,dest,policy.Position);return End(dest,dest==CardZone.Removed?HandOutcome.Removed:HandOutcome.Routed);
            }
            if(full && policy.Kind==OverflowKind.ReplaceHandCard)Source!.Move(policy.DisplacedInstance!,policy.Destination,policy.Position);
            Source!.Queue(id);
            var actual=Source.Read(b.Owner).Find(id);
            if(actual?.Zone==CardZone.Hand)return End(CardZone.Hand,full?HandOutcome.Replaced:HandOutcome.Entered,displaced:full?policy.DisplacedInstance:null);
            if(actual?.Zone!=CardZone.QueuedHand)return End(actual?.Zone??origin,HandOutcome.NeedsReconciliation,"Native queue binding was not observed.");
            if(!b.Pending.TryGetValue(id,out var listeners))b.Pending.Add(id,listeners=new List<(OperationId,int)>());
            listeners.Add((op,line));
            return End(CardZone.QueuedHand,HandOutcome.Queued,displaced:full?policy.DisplacedInstance:null);
        }
        private static void ReplaceLine(Battle b,OperationId op,int index,HandEntryLine line)
        {
            if(!b.Entries.TryGetValue(op,out var previous) || index<0 || index>=previous.Lines.Count)return;
            var rows=previous.Lines.ToArray();rows[index]=line;b.Entries[op]=new HandEntryReceipt(op,rows);
        }
        internal string HandArrival(ScopeRef scope,OwnerRef owner,string physical)
        {
            if(battles.TryGetValue(scope,out var battle)&&battle.Owner.Equals(owner)&&battle.HandArrivals.TryGetValue(physical,out var arrival))return arrival;
            return "";
        }
        internal event Action<ScopeRef,OwnerRef,string,string,string>? NativeHandEntered;
        internal void Entered(string instance,string definition)
        {
            var scope=Current;if(!scope.HasValue)return;
            var found=Context(host,scope.Value,Player);if(!found.IsSuccess)return;var b=found.Value;
            if(b.Pending.TryGetValue(instance,out var listeners))
            {
                b.Pending.Remove(instance);
                foreach(var listener in listeners)
                    if(b.Entries.TryGetValue(listener.op,out var receipt))
                    {
                        var line=receipt.Lines[listener.line];ReplaceLine(b,listener.op,listener.line,new HandEntryLine(instance,definition,line.Source,
                            CardZone.Hand,line.DisplacedInstance==null?HandOutcome.Entered:HandOutcome.Replaced,"",line.DisplacedInstance));
                    }
            }
            string id="hand/"+Guid.NewGuid().ToString("N");
            b.HandArrivals[instance]=id;
            Append(scope.Value,id,CombatCardPoints.EnteredHand,new CombatCardFact(scope.Value,Player,instance,definition,id,CardZone.Hand));
            NativeHandEntered?.Invoke(scope.Value,Player,instance,definition,id);
        }
        internal void Pump()
        {
            var scope=Current;if(!scope.HasValue || !battles.TryGetValue(scope.Value,out var b) || b.Draining || b.Waiting.Count==0)return;
            b.Draining=true;
            try
            {
                foreach(var wait in b.Waiting.ToArray())
                {
                    if(wait.Policy.Kind!=OverflowKind.Defer)continue;
                    var board=Read(b);
                    if(board.Turn!=wait.Turn){wait.Turn=board.Turn;wait.Turns--;}
                    if(board.Vacancies==0 && wait.Turns>0)continue;
                    b.Waiting.Remove(wait);
                    var updated=ExecuteLine(b,board,wait.Operation,wait.Line,wait.Request,board.Vacancies>0?wait.Policy:wait.Policy.Fallback!,wait.Existing);
                    ReplaceLine(b,wait.Operation,wait.Line,updated);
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
                var frozen=world.Query(access,stage.Scope,owner,(b,x)=>
                {var check=EntryValid(req,policy,x,world.Source!);return check.IsSuccess?world.Effective(b,x,stage.Operation,req,policy):Result<OverflowPolicy>.Failure(check.Error);});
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
                    var lines=new List<HandEntryLine>();
                    for(int i=0;i<req.Count;i++)
                    {
                        lines.Add(world.ExecuteLine(b,world.Read(b),stage.Operation,i,One(req),frozen.Value));
                        b.Entries[stage.Operation]=new HandEntryReceipt(stage.Operation,lines);
                    }
                });
            }
            public Result<HandEntryReceipt> GetHandEntry(ScopeRef scope,OwnerRef owner,OperationId operation)=>world.Query(access,scope,owner,(b,x)=>
                b.Entries.TryGetValue(operation,out var value)?Result<HandEntryReceipt>.Success(value):Result<HandEntryReceipt>.Failure(CoreErrorCode.SourceUnavailable,"Unknown hand operation."));
            public Result<StepId> ResolveHandReplacement(IStagingContext stage,OwnerRef owner,OperationId operation,string? displacedInstance)=>
                world.Stage(access,stage,owner,null,"replacement/"+operation,(b,x)=>b.Waiting.Any(w=>w.Operation.Equals(operation) && w.Policy.Kind==OverflowKind.ReplaceHandCard) &&
                    (displacedInstance==null || CanDisplace(x.Find(displacedInstance)))?CostLedger.Ok():CostLedger.Fail(CoreErrorCode.SourceUnavailable,"Selection or replacement candidate is no longer valid."),(b,x)=>
                {
                    var wait=b.Waiting.First(w=>w.Operation.Equals(operation) && w.Policy.Kind==OverflowKind.ReplaceHandCard);b.Waiting.Remove(wait);
                    var req=wait.Request;var origin=req.Kind==HandEntryKind.Generate?CardZone.Generated:req.Source;
                    var chosen=new OverflowPolicy(OverflowKind.ReplaceHandCard,wait.Policy.Destination,wait.Policy.Position,displacedInstance);
                    var line=displacedInstance==null?new HandEntryLine(req.InstanceId,req.NativeId,origin,origin,HandOutcome.Cancelled,"Player cancelled replacement."):
                        world.ExecuteLine(b,x,operation,wait.Line,req,chosen,wait.Existing);
                    ReplaceLine(b,operation,wait.Line,line);
                });
        }
    }
}
