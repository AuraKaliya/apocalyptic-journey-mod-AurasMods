#nullable enable
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class CombatCardService
    {
        private sealed partial class Bound
        {
            public Result<StepId> CopyCard(IStagingContext stage,OwnerRef owner,Revision expected,string instance,CardZone destination,OverflowPolicy policy)=>
                CopyCard(stage,owner,expected,instance,destination,new CardCopyOptions(policy));
            public Result<StepId> CopyCard(IStagingContext stage,OwnerRef owner,Revision expected,string instance,CardZone destination,CardCopyOptions options)
            {
                if(options==null || stage==null)return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"A copy needs its parent transaction and options.");
                var permission=world.operations.ValidateStaging(access,stage);
                if(!permission.IsSuccess)return Result<StepId>.Failure(permission.Error);
                var policy=options.Overflow;Dictionary<string,long>? inheritance=null;
                var frozen=world.Query(access,stage.Scope,owner,(b,x)=>
                {
                    if(b.Revision!=expected.Value)return Result<OverflowPolicy>.Failure(CoreErrorCode.StaleRevision,"复制前牌区修订已变化。");
                    var src=x.Find(instance);
                    if(src==null)return Result<OverflowPolicy>.Failure(CoreErrorCode.SourceUnavailable,"The source card disappeared.");
                    var rules=b.Costs.FreezeInheritance(access.Provider.Value,src,options.InheritOwnCostModifiers);
                    if(!rules.IsSuccess)return Result<OverflowPolicy>.Failure(rules.Error);inheritance=rules.Value;
                    return destination==CardZone.Hand?world.Effective(b,x,stage.Operation,new HandEntryRequest(HandEntryKind.Generate,nativeId:src.Definition),policy):Result<OverflowPolicy>.Success(policy);
                });
                if(!frozen.IsSuccess)return Result<StepId>.Failure(frozen.Error);
                return world.Stage(access,stage,owner,expected,"copy/"+instance,(b,x)=>x.Find(instance)!=null &&
                    (destination==CardZone.Hand || destination==CardZone.DrawPile || destination==CardZone.Discard)?PolicyValid(frozen.Value):
                    CostLedger.Fail(CoreErrorCode.InvalidInput,"Missing card or unsupported destination."),(b,x)=>
                {
                    if(destination==CardZone.Hand)b.EntryFrames[stage.Operation]=world.Freeze(b,CombatCardPoints.HandEntryResolved);
                    var src=x.Find(instance)!;string? id;HandEntryLine? hand=null;
                    if(destination==CardZone.Hand)
                    {
                        var req=new HandEntryRequest(HandEntryKind.Generate,nativeId:src.Definition,source:CardZone.Generated);
                        hand=world.ExecuteLine(b,x,stage.Operation,0,req,frozen.Value,cloneFrom:instance,inherit:inheritance,issuer:access);
                        id=hand.InstanceId;b.Entries[stage.Operation]=new HandEntryReceipt(stage.Operation,new[]{hand});
                    }
                    else{id=world.Source!.Clone(instance);b.Costs.Inherit(id,inheritance);world.Source.Move(id,destination,PilePosition.Top);}
                    b.Mutations[stage.Operation]=new CardMutationReceipt(stage.Operation,CardMutationKind.Copy,instance,id,src.Definition,src.Definition,
                        src.Zone,hand?.Destination??destination,hand?.Outcome??HandOutcome.Routed,hand?.Reason??"");
                },()=>{if(destination==CardZone.Hand && world.battles.TryGetValue(stage.Scope,out var live))world.SubmittedEntry(live,stage.Operation);},destination==CardZone.Hand?false:(bool?)null);
            }
            public Result<CardMutationReceipt> GetCardMutation(ScopeRef scope,OwnerRef owner,OperationId operation)=>
                world.Query(access,scope,owner,(b,x)=>
                {
                    if(!b.Mutations.TryGetValue(operation,out var m))return Result<CardMutationReceipt>.Failure(CoreErrorCode.SourceUnavailable,"Unknown card copy or transformation.");
                    if(m.Kind==CardMutationKind.Copy && b.Entries.TryGetValue(operation,out var entry) && entry.Lines.Count==1)
                    {
                        var line=entry.Lines[0];return Result<CardMutationReceipt>.Success(new CardMutationReceipt(operation,m.Kind,m.SourceInstance,line.InstanceId,m.BeforeDefinition,
                            m.AfterDefinition,m.SourceZone,line.Destination,line.Outcome,line.Reason));
                    }
                    return Result<CardMutationReceipt>.Success(m);
                });
        }
    }
}
