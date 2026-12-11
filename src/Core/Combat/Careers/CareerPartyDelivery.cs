using System;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using EntryOutcome=Aura.Core.Api.Combat.Cards.HandOutcome;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private void SetDrawState(TeamOrder order,CareerDrawStatus status,string reason)
        {
            if(order.Status==status&&order.Reason==reason)return;
            order.Status=status;order.Reason=reason;
            Diag.For(log, "career.team-draw")?.Write(
                ("original", order.Id), ("player", order.Receiver), ("play", order.Play),
                ("effect", order.Step), ("accounted", order.Accounted + "/" + order.Count), ("operation", (order.Current?.Value??"-")),
                ("status", status), ("reason", reason));
        }
        private static bool Retryable(CoreErrorCode code)=>code==CoreErrorCode.StaleRevision||code==CoreErrorCode.Conflict||
            code==CoreErrorCode.SourceUnavailable||code==CoreErrorCode.NotAuthorized;
        private void TickPartyCards()
        {
            var room=network.CurrentMembership;
            foreach(var pair in localOrders.ToArray())
            {
                var order=pair.Value;var battle=pair.Key.Scope;
                if(order.Cancelled)
                    SetDrawState(order,order.Current.HasValue?CareerDrawStatus.NeedsReconciliation:CareerDrawStatus.Rejected,"Party sequence ended before this original draw was confirmed.");
                else if(!scopes.IsLive(battle)||order.Receiver!=scopes.LocalPlayer.Id||order.Room!=room.RoomId||order.Membership!=room.Generation||
                    order.Sequence.Length!=0&&!AliveMember(order.Receiver))
                    SetDrawState(order,CareerDrawStatus.Rejected,"Original battle, member or room generation ended.");
                else if(cards.Current.Equals(battle)&&cards.Source!=null&&FightPlayer.Instance?.Status!=null&&UnityEngine.Time.realtimeSinceStartup>=order.Retry)
                {
                    order.Retry=UnityEngine.Time.realtimeSinceStartup+.25;
                    try{AdvanceDraw(battle,order);}
                    catch(Exception e)
                    {SetDrawState(order,order.Current.HasValue?CareerDrawStatus.NeedsReconciliation:CareerDrawStatus.Pending,e.GetBaseException().Message);}
                }
                if(order.Status==CareerDrawStatus.Completed||order.Status==CareerDrawStatus.Rejected||
                    order.Sequence.Length!=0&&order.Status==CareerDrawStatus.NeedsReconciliation)
                {
                    terminalOrders[pair.Key]=order;localOrders.Remove(pair.Key);
                    if(order.Sequence.Length!=0&&!order.Cancelled&&scopes.IsLive(battle)&&order.Room==room.RoomId&&order.Membership==room.Generation)
                        ReportPartyDelivery(battle,order);
                }
            }
            TickPartySequences();
        }
        private void AdvanceDraw(ScopeRef battle,TeamOrder order)
        {
            var cardApi=cards.Bind(system);var ops=transactions.Bind(system);
            int count=Math.Min(64,order.Count-order.Accounted);
            if(!order.Current.HasValue)
            {
                var draw=new HandEntryRequest(HandEntryKind.Draw,count:count);var policy=new OverflowPolicy();
                var preview=cardApi.PreviewHandEntry(battle,system.LocalPlayer,draw,policy);
                if(!preview.IsSuccess){BeforeDraw(order,preview.Error);return;}
                string intent="career-draw/"+order.Id+"/"+order.Accounted+"/"+order.Attempt;
                var begin=ops.BeginOperation(new OperationRequest(battle,intent,system.LocalPlayer,"career.team.draw"));
                if(!begin.IsSuccess){BeforeDraw(order,begin.Error);return;}
                order.Current=begin.Value.Operation;
                if(!order.Batches.Contains(begin.Value.Operation))order.Batches.Add(begin.Value.Operation);
                if(begin.Value.Transaction is IWriteTransaction tx)
                {
                    var stage=cardApi.RequestHandEntry(tx,system.LocalPlayer,preview.Value.Zones.Revision,draw,policy);
                    if(!stage.IsSuccess)
                    {
                        order.PriorFailure=stage.Error.Code;
                        ops.Cancel(tx,CancelReason.PrerequisiteLost);
                    }
                    else
                    {
                        var commit=ops.Commit(tx);
                        if(!commit.IsSuccess)order.PriorFailure=commit.Error.Code;
                    }
                }
            }
            var original=ops.GetOperationResult(order.Current.Value);
            if(!original.IsSuccess){SetDrawState(order,CareerDrawStatus.NeedsReconciliation,original.Error.Message);return;}
            var result=original.Value;
            order.NativeStageApplied|=result.Steps.Any(s=>s.Applied);
            if(result.Status==OperationStatus.Accepted){SetDrawState(order,CareerDrawStatus.Pending,"The original operation is still open.");return;}
            if(result.Status==OperationStatus.Rejected||result.Status==OperationStatus.Cancelled)
            {
                if(result.Steps.Any(s=>s.Applied)){SetDrawState(order,CareerDrawStatus.NeedsReconciliation,"Original rejection contains a native write.");return;}
                // The coordinator rejects at preflight. A cancelled operation is retryable only
                // when the staging call explicitly failed before handing it a native action.
                if(order.PriorFailure.HasValue&&Retryable(order.PriorFailure.Value))
                {
                    SetDrawState(order,CareerDrawStatus.Pending,"Original operation closed before any native write: "+result.Reason);
                    order.Current=null;order.PriorFailure=null;order.Attempt++;return;
                }
                SetDrawState(order,CareerDrawStatus.Rejected,result.Reason);return;
            }
            var hand=cardApi.GetHandEntry(battle,system.LocalPlayer,order.Current.Value);
            if(!hand.IsSuccess||hand.Value.Lines.Count!=count)
            {
                SetDrawState(order,CareerDrawStatus.NeedsReconciliation,hand.IsSuccess?"Incomplete original hand-entry receipt.":hand.Error.Message);return;
            }
            if(hand.Value.Lines.Any(l=>l.Outcome==EntryOutcome.NeedsReconciliation))
            {SetDrawState(order,CareerDrawStatus.NeedsReconciliation,"An original physical hand entry still needs reconciliation.");return;}
            if(hand.Value.Lines.Any(l=>l.Outcome==EntryOutcome.Queued||l.Outcome==EntryOutcome.Waiting))
            {SetDrawState(order,CareerDrawStatus.Pending,"Waiting for the original physical hand entries.");return;}
            if(!cards.HandEntryReturned(battle,order.Current.Value))
            {SetDrawState(order,CareerDrawStatus.Pending,"Waiting for the original hand construction and on-draw scripts to return.");return;}
            // Only a complete original line set can settle a batch after a native exception.
            // Kept / rejected / routed are final physical dispositions under the original policy.
            string dispositions=string.Join(",",hand.Value.Lines.GroupBy(l=>l.Outcome).Select(g=>g.Key+"="+g.Count()));
            order.Accounted+=count;
            SetDrawState(order,order.Accounted==order.Count?CareerDrawStatus.Completed:CareerDrawStatus.Pending,dispositions);
            order.Current=null;order.PriorFailure=null;order.Attempt=0;order.Retry=0;
        }
        private void BeforeDraw(TeamOrder order,CoreError error)
        {
            var state=error.Code==CoreErrorCode.NeedsReconciliation?CareerDrawStatus.NeedsReconciliation:
                Retryable(error.Code)?CareerDrawStatus.Pending:CareerDrawStatus.Rejected;
            SetDrawState(order,state,error.Message);
        }
    }
}
