using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Combat.Careers;

// The combat service owns the state. Eligibility does not consult the current hand or a replacement actor.
[Flags]
internal enum PaidSignals { None=0,Payment=1,Accepted=2,Committed=4,Resolved=8 }
internal static class PaidActionPolicy
{
    internal static PaidSignals Next(PaidSignals seen,CareerMoment moment,string original,string physical)
    {
        if(original!=physical||(seen&PaidSignals.Resolved)!=0)return PaidSignals.None;
        var signal=moment switch
        {
            CareerMoment.PaymentConfirmed=>PaidSignals.Payment,
            CareerMoment.CardUseAccepted=>PaidSignals.Accepted,
            CareerMoment.ActionCommitted=>PaidSignals.Committed,
            CareerMoment.ActionResolved=>PaidSignals.Resolved,
            _=>PaidSignals.None
        };
        return signal&~seen;
    }

    internal static bool Handles(PaidSignals signal,bool payment,bool accepted)=>signal switch
    {
        PaidSignals.Payment=>payment,
        PaidSignals.Accepted=>accepted,
        PaidSignals.Committed or PaidSignals.Resolved=>true,
        _=>false
    };
}

internal sealed partial class CareerRuleService
{
    private sealed class PaidActor
    {
        internal Active Rule=null!;internal ScriptExecutor Executor=null!;internal SessionAccess Source=null!;
        internal Action<ICareerTurn> Run=null!;internal bool OriginalCareer,HandlesPrelude,HandlesPayment,HandlesAccepted;
    }
    private sealed class PaidAction
    {
        internal string Physical="",Definition="";internal int Debit;internal IReadOnlyCollection<string> Tags=Array.Empty<string>();
        internal RoleTable Role=null!;internal IStatusManager Body=null!;internal FightManager Fight=null!;
        internal long PlayerTurn;internal bool WaitingForEffects;
        internal PaidSignals Sent;
        internal readonly List<PaidActor> Actors=new();
    }
    private readonly Dictionary<(ScopeRef Scope,string Player,string Play),PaidAction> paidActions=new();
    private readonly HashSet<(ScopeRef Scope,string Player,long Round)> firstCommittedTurns=new();
    private readonly Dictionary<(ScopeRef Scope,IStatusManager Body,string Provider,string Career,string Id),long> receivedRounds=new();
    private void FreezePaidActions(ScopeRef scope,OwnerRef owner,string play,string physical,string definition,int debit,IReadOnlyCollection<string> tags)
    {
        if(!owner.Equals(scopes.LocalPlayer)||FightPlayer.Instance?.Status is not IStatusManager body||RoleTable.Instance?.Id!=owner.Id||FightManager.Instance==null)return;
        var key=(scope,owner.Id,play);
        if(paidActions.ContainsKey(key))return;
        var action=new PaidAction{Physical=physical,Definition=definition,Debit=debit,Tags=Array.AsReadOnly(tags.ToArray()),Role=RoleTable.Instance,Body=body,Fight=FightManager.Instance};
        if(!action.Fight.IsFake&&!Witch.UI.Window.FightUI.IsReset)gearRoundNumber.TryGetValue((scope,owner.Id,false),out action.PlayerTurn);
        foreach(var rule in active.Values)
        {
            if(rule.Battle.HasValue&&!rule.Battle.Value.Equals(scope)||!Live(rule)||!ReferenceEquals(rule.Unit,body))continue;
            var handler=rule.Rule.Handlers.FirstOrDefault(v=>v.Key.IsActive);
            if(handler.Value!=null)action.Actors.Add(new PaidActor{Rule=rule,Executor=rule.Executor,Source=handler.Key,Run=handler.Value,
                OriginalCareer=rule.OwnCareer,HandlesPayment=rule.Rule.Spec.HandlesPaymentConfirmed,
                HandlesAccepted=rule.Rule.Spec.HandlesCardUseAccepted,HandlesPrelude=rule.Rule.Spec.HandlesBeforeCardEffects&&
                    (rule.Rule.Spec.BeforeCardEffectsBuffs.Count==0||rule.Rule.Spec.BeforeCardEffectsBuffs.Any(id=>body.GetBuff(id)?.buffConfig!=null))});
        }
        if(action.Actors.Count>0||action.PlayerTurn>0)paidActions.Add(key,action);
        if(!action.Fight.IsFake&&!Witch.UI.Window.FightUI.IsReset&&action.Actors.Any(a=>a.HandlesPayment))
            DispatchPaidAction(scope,owner,play,physical,CareerMoment.PaymentConfirmed);
    }
    private void AcceptedAction(ScopeRef scope,OwnerRef player,string play,string physical,string definition,int debit,IReadOnlyCollection<string> tags)
    {
        if(FightManager.Instance!=null&&!FightManager.Instance.IsFake&&!Witch.UI.Window.FightUI.IsReset)
            DispatchPaidAction(scope,player,play,physical,CareerMoment.CardUseAccepted);
    }
    private void CommittedAction(ScopeRef scope,OwnerRef player,string play,string physical,string definition,int debit,IReadOnlyCollection<string> tags)
        =>DispatchPaidAction(scope,player,play,physical,CareerMoment.ActionCommitted);
    private void ResolvePaidActions(ScopeRef scope,OwnerRef player,string play,string physical)
    {
        if(!paidActions.TryGetValue((scope,player.Id,play),out var action)||action.Physical!=physical)return;
        if(HasPendingEffects(scope,player.Id,play)){action.WaitingForEffects=true;return;}
        DispatchPaidAction(scope,player,play,physical,CareerMoment.ActionResolved);
    }
    private bool HasPendingEffects(ScopeRef scope,string player,string play)
        =>tradeWait.Values.Concat(uncertainTrades.Values).Any(entry=>entry.Battle.Equals(scope)&&entry.Quote.Player==player&&
            entry.Quote.Origin.StartsWith(play+"/",StringComparison.Ordinal));
    private void FinishPaidActions()
    {
        if(!paidActions.Values.Any(a=>a.WaitingForEffects))return;
        foreach(var pair in paidActions.Where(p=>p.Value.WaitingForEffects).ToArray())
        {
            var (scope,player,play)=pair.Key;
            if(player==scopes.LocalPlayer.Id&&!HasPendingEffects(scope,player,play))
                DispatchPaidAction(scope,scopes.LocalPlayer,play,pair.Value.Physical,CareerMoment.ActionResolved);
        }
    }
    private void DispatchPaidAction(ScopeRef scope,OwnerRef player,string play,string physical,CareerMoment moment)
    {
        var key=(scope,player.Id,play);
        if(!paidActions.TryGetValue(key,out var action))return;
        var signal=PaidActionPolicy.Next(action.Sent,moment,action.Physical,physical);
        if(signal==PaidSignals.None)return;
        action.Sent|=signal;
        if(moment==CareerMoment.ActionResolved)paidActions.Remove(key);
        bool SameBody()=>scopes.IsLive(scope)&&scopes.LocalPlayer.Equals(player)&&ReferenceEquals(action.Role,RoleTable.Instance)&&
            ReferenceEquals(action.Body,FightPlayer.Instance?.Status)&&ReferenceEquals(action.Fight,FightManager.Instance)&&action.Physical==physical;
        bool first=moment==CareerMoment.ActionCommitted&&action.PlayerTurn>0&&SameBody()&&firstCommittedTurns.Add((scope,player.Id,action.PlayerTurn));
        if(moment==CareerMoment.ActionCommitted&&action.Actors.Count==0)paidActions.Remove(key);
        foreach(var actor in action.Actors)
        {
            if(!PaidActionPolicy.Handles(signal,actor.HandlesPayment,actor.HandlesAccepted))continue;
            bool Open()=>SameBody()&&actor.Source.IsActive&&ReferenceEquals(actor.Executor.Self,action.Body)&&ReferenceEquals(actor.Executor.dataConfig,action.Role.Career);
            if(!Open()){Diag.For(log, "career.paid-action-cancelled")?.Write(
                ("player", player.Id), ("play", play), ("provider", actor.Rule.Rule.Provider),
                ("reason", "original actor or module expired"));continue;}
            var turn=new Turn(this,actor.Rule,actor.Executor,moment,action.Definition,action.Debit,action.Tags,actor.Source,Open){OriginalCareer=actor.OriginalCareer,PaidRound=action.PlayerTurn,FirstCommitted=first,frozenTradePhysical=physical,frozenTradeAction=play};
            try{actor.Run(turn);}catch(Exception ex){Diag.For(log, "career.paid-action-failed")?.Write(("player", player.Id), ("play", play), ("reason", ex.GetBaseException()));}
            finally{turn.Closed=true;}
        }
    }
    private void ReleasePaidActions(ScopeRef scope)
    {
        foreach(var key in paidActions.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())
        {Diag.For(log, "career.paid-action-cancelled")?.Write(("player", key.Player), ("play", key.Play), ("reason", "original scope closed"));paidActions.Remove(key);}
        foreach(var key in receivedRounds.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())receivedRounds.Remove(key);
        firstCommittedTurns.RemoveWhere(k=>k.Scope.Equals(scope));
        RetireOriginalWork(scope);
    }
    private sealed partial class Turn:ICareerReceivedBuff,ICareerOriginalPlayerAction
    {
        internal long PaidRound;
        internal bool FirstCommitted;
        public long PlayerTurn {get{CheckRead();return PaidRound;}}
        public bool FirstCommittedAction {get{CheckRead();return FirstCommitted;}}
        public bool TryClaimRound(string localId)
        {
            Check();
            if(Moment!=CareerMoment.ReceivedBuff||!ValidId(localId)||!ReferenceEquals(active.Unit,FightPlayer.Instance?.Status))
                throw new InvalidOperationException("A round claim requires the original local buff recipient.");
            var scope=Battle;
            host.gearRoundNumber.TryGetValue((scope,active.Unit.InstanceId,false),out long ordinal);
                if(host.opening is {} round&&round.Scope.Equals(scope))ordinal=round.Number;
            var key=(scope,active.Unit,active.Rule.Provider,active.Rule.Spec.Career,localId);
            if(host.receivedRounds.TryGetValue(key,out var claimed)&&claimed==ordinal)return false;
            host.receivedRounds[key]=ordinal;return true;
        }
    }
}
