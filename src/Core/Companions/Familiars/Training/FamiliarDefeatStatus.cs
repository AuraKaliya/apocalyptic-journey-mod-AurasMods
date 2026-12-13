using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Effects;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private Action<CombatSettlement>? FamiliarEnemyRetiring(CombatHostUnit before)
    {
        if(!scopes.IsAuthority||battleCards.Current is not ScopeRef scope||!familiarFights.TryGetValue(scope,out var f)||!CurrentBattle(f)||
            before.Identity is not StatusManager enemy||enemy.fatherObject is not Enemy||Witch.UI.Window.FightUI.IsReset)return null;
        var declarations=statusRules.Values.Where(r=>r.Spec.Rule==FamiliarStatusReactionKind.TransferAtDefeat&&before.Level(r.Spec.ObservedStatus)>0).ToArray();
        if(declarations.Length==0)return null;
        var snapshot=battleEffects.Bind(host).GetCombatSnapshot(scope);
        var dying=snapshot.IsSuccess?snapshot.Value.Units.FirstOrDefault(u=>u.InstanceId==before.Id):null;
        if(dying==null||controllers.RecordTargetSide(dying.Unit,CombatTeam.Enemies)!=CombatTeam.Enemies)return null;
        var offers=new List<(OriginalFamiliar Owner,StatusManager Body,Selection Choice,StatusRule[] Rules,int Layers)>();
        foreach(var owner in f.Party)
        {
            var choice=StatusChoice(f,owner);
            if(choice?.Training==null||!f.Original.statuses.TryGetValue(owner.Member,out var body)||body.CurHp<=0||owner.Body!=null&&!ReferenceEquals(owner.Body,body))continue;
            owner.Body??=body;
            foreach(var group in declarations.Where(r=>choice.Training.ContainsKey(r.Spec.Plan)).GroupBy(r=>(r.Spec.ObservedStatus,r.Spec.GrantedStatus)))
            {
                if(!benefits.OpeningBuffMatches(enemy,group.Key.ObservedStatus,benefits.OpeningBuffVersion(group.Key.ObservedStatus)))continue;
                offers.Add((owner,body,choice,group.OrderBy(r=>r.Signature,StringComparer.Ordinal).ToArray(),before.Level(group.Key.ObservedStatus)));
            }
        }
        if(offers.Count==0)return null;
        return death=>
        {
            if(death.FinalDefeat!=true||!death.Target.Equals(dying.Unit)||!CurrentBattle(f))return;
            var state=battleEffects.Bind(host).GetCombatSnapshot(scope);if(!state.IsSuccess){Diag.For(log, "familiar.defeat-targets-unavailable")?.Write(("original", death.Operation));return;}
            var candidates=state.Value.Units.Where(u=>!u.Unit.Equals(dying.Unit)&&!u.Dead&&u.CurHp>0&&u.Team==CombatTeam.Enemies&&
                f.Original.statuses.TryGetValue(u.InstanceId,out var real)&&real.fatherObject is Enemy&&controllers.RecordTargetSide(u.Unit,CombatTeam.Enemies)==CombatTeam.Enemies)
                .OrderBy(u=>u.InstanceId,StringComparer.Ordinal).Select(u=>(Body:f.Original.statuses[u.InstanceId],Ref:u.Unit)).ToArray();
            foreach(var original in offers)
            {
                var work=NewStatusWork(f,original.Owner,original.Body,original.Choice,original.Rules,original.Rules[0].Spec.GrantedStatus,death);
                if(work==null)continue;work.SourceLevel=original.Layers;work.Candidates=candidates;EnqueueStatus(work);
            }
        };
    }
    private void TransferAtDefeat(StatusWork w,List<(StatusRule Rule,JToken Effect,string Trait,int Index)> rows)
    {
        var candidates=w.Candidates!;
        foreach(var row in rows)
        {
            int factor=(int?)row.Effect["amount"]??0;if(factor<=0)continue;
            string order=FamiliarTrainingStore.Key(w.Order,row.Rule.Signature,row.Trait,row.Index);
            if(candidates.Length==0){Diag.For(log, "familiar.defeat-transfer-empty")?.Write(("original", order));continue;}
            ulong draw=ulong.Parse(order.Substring(0,16),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
            var selected=candidates[(int)(draw%(uint)candidates.Length)];
            var state=battleEffects.Bind(host).GetCombatSnapshot(w.Fight.Scope);
            var current=state.IsSuccess?state.Value.Units.FirstOrDefault(u=>u.Unit.Equals(selected.Ref)&&!u.Dead&&u.CurHp>0):null;
            var enemy=selected.Body;
            if(current==null||!w.Fight.Original.statuses.TryGetValue(current.InstanceId,out var live)||!ReferenceEquals(live,enemy)||
                !NativeCompanions.IsRoleWriter(enemy)||controllers.RecordTargetSide(selected.Ref,CombatTeam.Enemies)!=CombatTeam.Enemies||
                !benefits.OpeningBuffMatches(enemy,w.Status,w.Version))
            {Diag.For(log, "familiar.defeat-transfer-unavailable")?.Write(("original", order), ("target", selected.Ref.InstanceId));continue;}
            int amount=(int)Math.Min(int.MaxValue,(long)factor*w.SourceLevel);int before=enemy.GetBuff(w.Status)?.buffConfig.Level??0;
            string outcome="NeedsReconciliation";
            try{benefits.TransferStatus(enemy,w.Status,amount,w.SourceLevel);if(enemy.GetBuff(w.Status)!=null)outcome="Applied";}
            finally{Diag.For(log, "familiar.defeat-transfer")?.Write(
                ("original", order), ("target", current.InstanceId), ("generation", selected.Ref.Generation),
                ("status", w.Status), ("requested", amount), ("before", before),
                ("after", (enemy.GetBuff(w.Status)?.buffConfig.Level??0)), ("outcome", outcome));}
        }
    }
}
