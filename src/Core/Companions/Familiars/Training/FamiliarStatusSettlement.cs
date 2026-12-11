using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Careers;
using Aura.Core.Combat.Effects;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class OriginalGrant
    {
        internal OriginalFamiliar Owner=null!;
        internal CareerRuleService.OriginalBody Receiver=null!;
        internal string Source="",Status="",Order="";
        internal int Amount;
    }
    private sealed class StatusWork
    {
        internal FamiliarFight Fight=null!;internal OriginalFamiliar Owner=null!;internal StatusManager Body=null!;
        internal Selection Choice=null!;internal string Status="",Version="",Order="";internal long Round;
        internal StatusRule[] Rules=Array.Empty<StatusRule>();
        internal OriginalGrant? Base;
        internal (StatusManager Body,CombatUnitRef Ref)[]? Candidates;
        internal int SourceLevel;
    }
    private readonly List<StatusWork> pendingStatus=new();
    private readonly HashSet<(ScopeRef Scope,string Key)> statusRoundClaims=new();
    private bool pumpingStatus;
    private Selection? StatusChoice(FamiliarFight f,OriginalFamiliar owner)
    {
        var choice=Stored(f.Save,owner.Member);
        if(choice==null&&f.Save.roleTable.TryGetValue(owner.Member,out var role)&&role!=null)choice=OpeningCandidate(f.Save,role,f.Original);
        return choice!=null&&choice.Operation==owner.Choice&&choice.Partner==owner.Partner?choice:null;
    }
    private void BindStatusResults(FamiliarFight fight,OriginalStatusResolution original,List<OriginalGrant> grants)
    {
        string trigger=original.Settlement.Source.DefinitionId;
        var all=statusRules.Values.Where(r=>r.Spec.ObservedStatus==trigger&&r.Spec.Rule!=FamiliarStatusReactionKind.TransferAtDefeat).OrderBy(r=>r.Signature,StringComparer.Ordinal).ToArray();
        bool originalStatus=false;
        try{originalStatus=all.Length!=0&&benefits.OpeningBuffMatches(original.Holder,trigger,benefits.OpeningBuffVersion(trigger));}
        catch(Exception e){Diag.For(log, "familiar.status-source-unavailable")?.Write(("status", trigger), ("reason", e.GetBaseException()));}
        foreach(var owner in fight.Party)
        {
            var baseRows=grants.Where(g=>ReferenceEquals(g.Owner,owner)).ToList();
            var choice=originalStatus?StatusChoice(fight,owner):null;
            if(choice?.Training!=null&&fight.Original.statuses.TryGetValue(owner.Member,out var body)&&body!=null&&
                (owner.Body==null||ReferenceEquals(owner.Body,body)))
            {
                owner.Body??=body;
                foreach(var group in all.Where(r=>choice.Training.ContainsKey(r.Spec.Plan)).GroupBy(r=>(r.Spec.GrantedStatus,r.Spec.OriginalGrant)))
                {
                    var rules=group.ToArray();var basis=baseRows.FirstOrDefault(g=>g.Source==group.Key.OriginalGrant&&g.Status==group.Key.GrantedStatus);
                    if(basis==null&&rules.All(r=>r.Spec.Rule==FamiliarStatusReactionKind.MultiplyOriginalGrant))continue;
                    var work=NewStatusWork(fight,owner,body,choice,rules,group.Key.GrantedStatus,original.Settlement);
                    if(work==null)continue;work.Base=basis;if(basis!=null)baseRows.Remove(basis);
                    original.WhenCompleted(()=>EnqueueStatus(work));
                }
            }
            foreach(var remaining in baseRows)original.WhenCompleted(()=>benefits.DeliverStatus(remaining.Receiver,remaining.Status,remaining.Amount,remaining.Order));
        }
    }
    private StatusWork? NewStatusWork(FamiliarFight f,OriginalFamiliar owner,StatusManager body,Selection choice,StatusRule[] rules,string status,CombatSettlement fact)
    {
        try
        {
            return new StatusWork{Fight=f,Owner=owner,Body=body,Choice=choice,Status=status,Version=benefits.OpeningBuffVersion(status),Rules=rules,
                Round=benefits.ObservedPlayerRound(f.Scope,owner.Member),Order=FamiliarTrainingStore.Key("familiar-status",f.Scope.InstanceId,owner.Choice,
                    fact.Operation.Value,fact.Step.Value,status,rules.Select(r=>r.Signature).ToArray())};
        }
        catch(Exception e){Report(owner.Member,"status source "+status+" "+e.GetBaseException().Message);return null;}
    }
    private void EnqueueStatus(StatusWork work){pendingStatus.Add(work);PumpStatusBenefits();}
    private void PumpStatusBenefits()
    {
        if(pumpingStatus||pendingStatus.Count==0)return;pumpingStatus=true;
        try
        {
            var waiting=new HashSet<(ScopeRef,string,string)>();
            foreach(var work in pendingStatus.ToArray())
            {
                var key=(work.Fight.Scope,work.Owner.Member,work.Status);
                if(!CurrentBattle(work.Fight)||Witch.UI.Window.FightUI.IsReset||!work.Fight.Original.statuses.TryGetValue(work.Owner.Member,out var actor)||
                    !ReferenceEquals(work.Body,actor)||actor.CurHp<=0||actor.state==IStatusManager.State.Dead)
                {pendingStatus.Remove(work);Report(work.Owner.Member,"status original ended "+work.Order);continue;}
                if(!waiting.Add(key))continue;
                try
                {
                    var choice=Stored(work.Fight.Save,work.Owner.Member);if(choice?.Training==null||choice.Operation!=work.Choice.Operation)continue;
                    var rows=new List<(StatusRule Rule,JToken Effect,string Trait,int Index)>();bool all=true;
                    foreach(var group in work.Rules.GroupBy(r=>r.Spec.Plan))
                    {
                        if(!choice.Training.TryGetValue(group.Key,out string signature)||work.Choice.Training![group.Key]!=signature||
                            !sourceHistory.TryGetValue(signature,out var catalog)){all=false;break;}
                        var load=OriginalTrainingLoadout(work.Fight,work.Owner,choice,group.Key,signature);if(load==null){all=false;break;}
                        foreach(string trait in load.Growth.Concat(new[]{load.Final}).Where(catalog.Traits.ContainsKey))
                        {
                            var effects=catalog.Traits[trait].Effects;
                            for(int i=0;i<effects.Count;i++)if(group.FirstOrDefault(r=>r.Spec.EffectKind==(string?)effects[i]["kind"]) is StatusRule rule)
                                rows.Add((rule,effects[i],trait,i));
                        }
                    }
                    if(!all)continue;
                    var receiver=work.Base?.Receiver??benefits.CaptureBenefitBody(work.Fight.Scope,work.Owner.Member,work.Rules[0].Spec.Plan);
                    if(receiver==null||!ReferenceEquals(receiver.Body,work.Body))continue;
                    pendingStatus.Remove(work);waiting.Remove(key);
                    if(work.Candidates!=null)TransferAtDefeat(work,rows);
                    else SettleStatusGain(work,receiver,rows);
                }
                catch(Exception ex){Report(work.Owner.Member,"status result "+work.Order+" "+ex.GetBaseException().Message);}
            }
        }
        finally{pumpingStatus=false;}
    }
    private void SettleStatusGain(StatusWork work,CareerRuleService.OriginalBody receiver,List<(StatusRule Rule,JToken Effect,string Trait,int Index)> rows)
    {
        long basis=work.Base?.Amount??0;long bonus=0;int? cap=null;
        foreach(var row in rows)
        {
            int amount=(int?)row.Effect["amount"]??0;if(amount<1)continue;
            if(row.Rule.Spec.Rule==FamiliarStatusReactionKind.MultiplyOriginalGrant)
            {
                basis=Math.Min(int.MaxValue,basis*amount);
                if(int.TryParse((string?)row.Effect["parameters"]?["cap"],NumberStyles.Integer,CultureInfo.InvariantCulture,out int max)&&max>0)cap=Math.Min(max,cap??int.MaxValue);
            }
            else if(row.Rule.Spec.Rule==FamiliarStatusReactionKind.FirstResolutionEachTurn)
            {
                string first=FamiliarTrainingStore.Key(work.Choice.Operation,row.Rule.Spec.Plan,row.Rule.Spec.EffectKind,row.Trait,row.Index,work.Round);
                if(statusRoundClaims.Add((work.Fight.Scope,first)))bonus=Math.Min(int.MaxValue,bonus+amount);
            }
        }
        int total=(int)Math.Min(int.MaxValue,basis+bonus);if(total==0)return;
        string order=work.Base?.Order??work.Order;
        bool given=benefits.DeliverStatus(receiver,work.Status,total,order,work.Version,cap);
        Diag.For(log, "familiar.status-gain")?.Write(
            ("member", work.Owner.Member), ("order", work.Order), ("original", order),
            ("status", work.Status), ("basis", (work.Base?.Amount??0)), ("amount", total),
            ("cap", cap), ("result", (given?"Ordered":"OriginalUnavailable")));
    }
    private void CloseStatusBenefits(ScopeRef scope)
    {
        foreach(var w in pendingStatus.Where(w=>w.Fight.Scope.Equals(scope)).ToArray())
        {pendingStatus.Remove(w);Diag.For(log, "familiar.status-pending-closed")?.Write(("order", w.Order), ("player", w.Owner.Member));}
        statusRoundClaims.RemoveWhere(k=>k.Scope.Equals(scope));
    }
}
