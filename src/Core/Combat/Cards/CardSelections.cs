using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using System.Linq;
using Aura.Core.Api.Capabilities;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Cards;

internal delegate Result<Unit> RequestCardChoice(SessionAccess owner,ScopeRef battle,CardSelectionRequest request,
    Func<CombatCardView,bool> eligible,Action<CardSelectionResult> complete,Func<bool> live,Action release);

internal sealed partial class CombatCardService
{
    internal sealed class Selection
    {
        internal readonly string Fingerprint;
        internal SelectedCardReceipt Current;
        internal Selection(string fingerprint,string intent)
        { Fingerprint=fingerprint; Current=new SelectedCardReceipt(intent,CardSelectionStatus.Waiting); }
    }

    private sealed partial class Bound
    {
        private (string,string,string) SelectionKey(string intent)=>(access.Provider.Value,access.Module.Value,intent);

        public Result<SelectedCardReceipt> SelectionReceipt(ChoiceLookup lookup)
        {
            var context=world.Context(access,lookup.Battle,lookup.Owner);
            if(!context.IsSuccess)return Result<SelectedCardReceipt>.Failure(context.Error);
            return context.Value.Selections.TryGetValue(SelectionKey(lookup.Intent),out var found)
                ? Result<SelectedCardReceipt>.Success(found.Current)
                : Result<SelectedCardReceipt>.Failure(CoreErrorCode.SourceUnavailable,"找不到本模块的原选牌请求。");
        }

        public Result<SelectedCardReceipt> Select(RequestCardChoice requestChoice,CardCommand<SelectCardPlan> input)
        {
            var allowed=access.CheckWrite(input.Battle);
            if(!allowed.IsSuccess)return Result<SelectedCardReceipt>.Failure(allowed.Error);
            var context=world.Context(access,input.Battle,input.Owner);
            if(!context.IsSuccess)return Result<SelectedCardReceipt>.Failure(context.Error);
            var plan=input.Request;
            if(plan==null || string.IsNullOrWhiteSpace(input.Intent) || string.IsNullOrWhiteSpace(plan.Title) ||
                plan.Source is not (CardZone.DrawPile or CardZone.Discard or CardZone.Preemptive))
                return Result<SelectedCardReceipt>.Failure(CoreErrorCode.InvalidInput,"需要选牌意图、标题及有效来源。");
            var policy=PolicyValid(plan.Overflow);
            if(!policy.IsSuccess)return Result<SelectedCardReceipt>.Failure(policy.Error);
            var key=SelectionKey(input.Intent);
            var fingerprint=JsonConvert.SerializeObject(plan,Formatting.None);
            var selections=context.Value.Selections;
            if(selections.TryGetValue(key,out var prior))
                return prior.Fingerprint==fingerprint ? Result<SelectedCardReceipt>.Success(prior.Current)
                    : Result<SelectedCardReceipt>.Failure(CoreErrorCode.Conflict,"原选牌意图已绑定其他输入。");

            bool Eligible(CombatCardView card)=>card.Zone==plan.Source &&
                (plan.RequiredTag==null || card.Tags.Contains(plan.RequiredTag,StringComparer.Ordinal));
            var order=new Selection(fingerprint,input.Intent);
            selections.Add(key,order);
            void Finish(CardSelectionStatus status,string? id=null,Receipt? receipt=null,CoreError? error=null)
                =>order.Current=new SelectedCardReceipt(input.Intent,status,id,receipt,error);
            void Release()
            {
                if(order.Current.Status==CardSelectionStatus.Waiting)Finish(CardSelectionStatus.Invalidated);
            }
            void Complete(CardSelectionResult result)
            {
                if(result.Cancelled){Finish(CardSelectionStatus.Cancelled);return;}
                var selected=result.Selected.SingleOrDefault();
                if(selected==null){Finish(CardSelectionStatus.Empty);return;}
                var id=selected.InstanceId;
                var read=GetCardZones(input.Battle,input.Owner);
                if(!read.IsSuccess){Finish(CardSelectionStatus.Invalidated,id,error:read.Error);return;}
                if(!read.Value.Cards.Any(c=>c.InstanceId==id && c.NativeId==selected.NativeId && Eligible(c)))
                {Finish(CardSelectionStatus.Invalidated,id);return;}
                var revision=read.Value.Revision;
                var command=new CardCommand<SelectedRequest>(input.Battle,input.Owner,input.Intent,
                    new SelectedRequest(plan,id,selected.NativeId,revision));
                var submitted=Submit("SelectAndAcquire",command,(stage,_)=>plan.Copy
                    ? CopyCard(stage,input.Owner,revision,id,CardZone.Hand,new CardCopyOptions(plan.Overflow))
                    : RequestHandEntry(stage,input.Owner,revision,new HandEntryRequest(HandEntryKind.Take,id,source:plan.Source),plan.Overflow),
                    GetHandEntry);
                if(!submitted.IsSuccess)
                {
                    Finish(submitted.Error.Code==CoreErrorCode.NeedsReconciliation?CardSelectionStatus.NeedsReconciliation:
                        CardSelectionStatus.Rejected,id,error:submitted.Error);
                    return;
                }
                var receipt=submitted.Value.Receipt;
                var status=receipt.Status switch {
                    OperationStatus.Committed=>CardSelectionStatus.Submitted,
                    OperationStatus.NeedsReconciliation=>CardSelectionStatus.NeedsReconciliation,
                    _=>CardSelectionStatus.Rejected
                };
                Finish(status,id,receipt);
            }
            try
            {
                var opened=requestChoice(access,input.Battle,new CardSelectionRequest(plan.Title,1,1,"取消"),
                    Eligible,result=>
                    {
                        try { Complete(result); }
                        catch(Exception ex)
                        {
                            access.ReportCapability("Core/Action/Cards.SelectAndAcquire",1,ex);
                            Finish(CardSelectionStatus.NeedsReconciliation,result.Selected.FirstOrDefault()?.InstanceId,
                                error:new CoreError(CoreErrorCode.NeedsReconciliation,"选牌后续结果待核对。"));
                        }
                    },()=>access.IsActive && world.scopes.IsLive(input.Battle),Release);
                if(!opened.IsSuccess)
                {
                    selections.Remove(key);
                    return Result<SelectedCardReceipt>.Failure(opened.Error);
                }
                return Result<SelectedCardReceipt>.Success(order.Current);
            }
            catch
            {
                Finish(CardSelectionStatus.NeedsReconciliation);
                throw;
            }
        }

        private sealed class SelectedRequest
        {
            public SelectCardPlan Plan {get;}
            public string Instance {get;}
            public string Definition {get;}
            public Revision Revision {get;}
            public SelectedRequest(SelectCardPlan plan,string instance,string definition,Revision revision)
            {Plan=plan;Instance=instance;Definition=definition;Revision=revision;}
        }
    }
}
