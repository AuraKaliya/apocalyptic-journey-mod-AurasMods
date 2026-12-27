using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class PartySignal
    {
        internal const string Start="start",Delivered="delivered",Failed="failed",Uncertain="uncertain";
        public string Sequence="",Kind="",Order="",Room="",Operation="";
        public bool Applied;
        public long Membership;
        public int Stage,Accounted;
    }
    private sealed class PartySubmission
    {
        internal PartySignal Signal=null!;
        internal TimeSpan Poll;
        internal NetworkTicket? Ticket;
        internal readonly SequenceWait Wait=new();
    }
    private readonly Dictionary<(ScopeRef Scope,string Intent),PartySubmission> pendingPartySignals=new();
    private const string SignalAction="CareerPartyDrawProgress";
    private void RegisterPartySignals()
    {
        var registration=commands.RegisterNetworkAction<PartySignal>(new NetworkActionSpec(SignalAction,1,ScopeKind.Battle,
            NetworkInitiator.RoomMember,"Career.PartyDraw.OriginalOrder","Career.PartyDraw.Progress"),c=>CheckPartySignal(c.Scope,c.Player.Id,c.Payload),
            (stage,c)=>
            {
                var result=transactions.StageMemory(system,stage,"career-party/"+c.IntentId,()=>CheckPartySignal(c.Scope,c.Player.Id,c.Payload),
                    ()=>ApplyPartySignal(c.Scope,c.Player.Id,c.Payload),network.ProjectionsChanged);
                return result.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(result.Error);
            });
        if(!registration.IsSuccess)throw new InvalidOperationException(registration.Error.Message);
    }
    private Result<Unit> CheckPartySignal(ScopeRef scope,string member,PartySignal p)
    {
        var room=network.CurrentMembership;
        if(p==null||p.Sequence==null||!partySequences.TryGetValue((scope,p.Sequence),out var seq)||p.Stage<0||p.Stage>=seq.Draws.Length||
            p.Room!=room.RoomId||p.Membership!=room.Generation||p.Room!=seq.View.Room||p.Membership!=seq.View.Membership)
            return Refuse("The original party draw or membership is unavailable.");
        if(p.Kind==PartySignal.Start)
        {
            if(seq.View.Payer!=member||p.Order!=""||p.Operation!=""||p.Applied||p.Accounted!=0||seq.Draws[p.Stage]==0||p.Stage>seq.View.Gate)
                return Refuse("Only the original payer may start the current draw.");
        }
        else
        {
            if(p.Order==null||!teamOrders.TryGetValue((scope,p.Order),out var order)||order.Sequence!=p.Sequence||order.Stage!=p.Stage||
                order.Receiver!=member||order.Room!=p.Room||order.Membership!=p.Membership||
                p.Operation==null||p.Operation!=""&&!ValidId(p.Operation)||p.Applied&&p.Operation==""||
                !(p.Kind==PartySignal.Delivered&&p.Accounted==order.Count||
                    (p.Kind==PartySignal.Failed||p.Kind==PartySignal.Uncertain)&&p.Accounted>=0&&p.Accounted<order.Count))
                return Refuse("The recipient and count must match the original personal draw order.");
            if(order.Received is {} previous&&(previous.Kind!=p.Kind||previous.Accounted!=p.Accounted||previous.Operation!=p.Operation||previous.Applied!=p.Applied))
                return Refuse("The original recipient already supplied a different terminal draw receipt.");
        }
        return Result<Unit>.Success(Unit.Value);
    }
    private void ApplyPartySignal(ScopeRef scope,string member,PartySignal p)
    {
        var seq=partySequences[(scope,p.Sequence)];
        if(p.Kind!=PartySignal.Start)
        {
            var order=teamOrders[(scope,p.Order)];
            if(order.Received!=null)return;
            order.Received=p;
            if(p.Kind!=PartySignal.Delivered)
                Diag.For(log,"career.team-draw-unconfirmed")?.Write(("original",p.Order),("player",member),("operation",p.Operation),
                    ("applied",p.Applied),("accounted",p.Accounted),("status",p.Kind));
        }
        if(seq.View.Failure.Length!=0||seq.View.Gate!=p.Stage)return;
        if(p.Kind==PartySignal.Start)
        {
            if(!seq.BeginDraw(p.Stage))return;
            if(seq.Members.Any(m=>!AliveMember(m))){EndPartySequence(scope,seq,"逐句效果的原受益人已失效。");return;}
            DrawPlayerSeats?.Invoke(scope,seq.Draws[p.Stage]);
            foreach(string receiver in seq.Members)
            {
                AddTeamOrder(scope,seq.Rule,seq.View.Payer,seq.Play,seq.Step,seq.Draws[p.Stage],receiver,p.Sequence,p.Stage);
            }
            seq.View.Revision++;
            waitingPartyStages[(scope,p.Sequence)]=new SequenceWait();
        }
        else if(p.Kind==PartySignal.Failed)
            EndPartySequence(scope,seq,"原受益人的队伍抽牌被拒绝，本次逐句效果中止。");
        else if(p.Kind==PartySignal.Uncertain)
            EndPartySequence(scope,seq,"原受益人的抽牌去向待核对，本次逐句效果中止。");
        else if(seq.Returned(p.Stage,member))
        {
            seq.View.Revision++;
            if(seq.View.Gate==seq.Draws.Length)waitingPartyStages.Remove((scope,p.Sequence));
            else waitingPartyStages[(scope,p.Sequence)]=new SequenceWait();
        }
    }
    private void ReportPartyDelivery(ScopeRef battle,TeamOrder order)=>
        SendPartySignal(battle,new PartySignal{Sequence=order.Sequence,Order=order.Id,Accounted=order.Accounted,Stage=order.Stage,
            Applied=order.NativeStageApplied,Operation=order.Current?.Value??order.Batches.LastOrDefault().Value??"",
            Kind=order.Status switch {CareerDrawStatus.Completed=>PartySignal.Delivered,CareerDrawStatus.NeedsReconciliation=>PartySignal.Uncertain,_=>PartySignal.Failed}});
    private void SendPartySignal(ScopeRef scope,PartySignal signal)
    {
        var room=network.CurrentMembership;
        signal.Room=room.RoomId;signal.Membership=room.Generation;
        if(!room.Connected||room.IsHost)
        {
            var check=CheckPartySignal(scope,scopes.LocalPlayer.Id,signal);
            if(!check.IsSuccess)throw new InvalidOperationException(check.Error.Message);
            ApplyPartySignal(scope,scopes.LocalPlayer.Id,signal);network.ProjectionsChanged();return;
        }
        string intent="party-draw/"+AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{signal.Sequence,signal.Stage,signal.Order,signal.Kind}));
        if(!pendingPartySignals.ContainsKey((scope,intent)))pendingPartySignals.Add((scope,intent),new PartySubmission{Signal=signal});
    }
    private void PumpPartySignals()
    {
        var room=network.CurrentMembership;
        foreach(var pending in pendingPartySignals.ToArray())
        {
            var key=pending.Key;var row=pending.Value;var signal=row.Signal;
            if(!room.Connected||room.RoomId!=signal.Room||room.Generation!=signal.Membership||!scopes.IsLive(key.Scope))
            {pendingPartySignals.Remove(key);continue;}
            if(row.Wait.Check(0,System.Diagnostics.Stopwatch.GetTimestamp())==WaitDecision.Uncertain)
            {
                pendingPartySignals.Remove(key);
                if(ownerSequences.TryGetValue((key.Scope,signal.Sequence),out var original))original.Failure="原队伍抽牌回执逾期，停止后续效果。";
                continue;
            }
            if(row.Poll>RuntimeClock.Elapsed)continue;
            row.Poll=RuntimeClock.AfterSeconds(1);
            string? failure=null;
            if(row.Ticket==null)
            {
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<PartySignal>(system.Provider.Value+"/"+SignalAction,1,key.Scope,key.Intent,signal));
                if(sent.IsSuccess){row.Ticket=sent.Value;continue;}
                if(sent.Error.Code==CoreErrorCode.SourceUnavailable)continue;
                failure=sent.Error.Message;
            }
            else
            {
                var seen=commands.GetNetworkResult(row.Ticket);
                if(!seen.IsSuccess||seen.Value.Status==OperationStatus.Accepted)
                {commands.RefreshNetworkResult(row.Ticket);continue;}
                if(seen.Value.Status!=OperationStatus.Committed)failure=seen.Value.Error?.Message??seen.Value.Status.ToString();
            }
            pendingPartySignals.Remove(key);
            if(failure==null)continue;
            Diag.For(log,"career.team-receipt-rejected")?.Write(("original",signal.Sequence),("order",signal.Order),("reason",failure));
            if(ownerSequences.TryGetValue((key.Scope,signal.Sequence),out var owner))owner.Failure=failure;
        }
    }
}
