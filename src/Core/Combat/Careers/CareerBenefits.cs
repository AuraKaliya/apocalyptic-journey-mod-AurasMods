using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private string? ownerBenefitAction;
        private void ConfigureBenefits()
        {
            ConfigureOwnerStatus();
            benefitProjection=network.RegisterMemberProjection("Combat.CareerBenefits.v1",(scope,member)=>
            {
                var room=network.CurrentMembership;
                return benefits.Where(p=>p.Key.Scope.Equals(scope)&&p.Value.Actor==member&&p.Value.Room==room.RoomId&&p.Value.Membership==room.Generation)
                    .ToDictionary(p=>p.Key.Key,p=>JsonConvert.SerializeObject(p.Value),StringComparer.Ordinal);
            },(scope,delta)=>
            {
                var room=network.CurrentMembership;if(!room.Connected||room.IsHost||scope.Kind!=ScopeKind.Battle)return;
                foreach(var item in delta.Where(k=>k.Value!=null))
                {
                    var b=JsonConvert.DeserializeObject<Benefit>(item.Value!);
                    if(b!=null&&b.Key==item.Key&&b.Actor==room.LocalMember&&b.Room==room.RoomId&&b.Membership==room.Generation&&(b.OwnerStatus!=null?ValidId(b.OwnerStatus)&&b.Amount>=0:b.Amount>0)&&b.Sequence>0&&
                        Enum.IsDefined(typeof(CareerOwnerBenefit),b.Kind)&&!deliveredBenefits.Contains((scope,item.Key)))benefitInbox[(scope,item.Key)]=b;
                }
            });
        }
        private void ApplyBenefit(ScopeRef scope,Benefit benefit)
        {
            if(!deliveredBenefits.Add((scope,benefit.Key)))return;
            var room=network.CurrentMembership;
            bool Live()=>scopes.IsLive(scope)&&cards.Current.Equals(scope)&&room.RoomId==benefit.Room&&room.Generation==benefit.Membership&&
                benefit.Actor==scopes.LocalPlayer.Id&&benefitOwners.TryGetValue((scope,benefit.Action),out var original)&&original.Room==room.RoomId&&
                original.Generation==room.Generation&&original.Actor==benefit.Actor&&ReferenceEquals(original.Body,FightPlayer.Instance?.Status);
            if(!Live()||!benefitExecutors.TryGetValue((scope,benefit.Action,benefit.Career),out var frozen)||!frozen.Source.IsActive||
                !ReferenceEquals(frozen.Executor,RoleTable.Instance?.Career?.scriptExecutor)||!ReferenceEquals(frozen.Executor.Self,FightPlayer.Instance?.Status))
            {Diag.For(log, "career.benefit-unavailable")?.Write(("original", benefit.Key), ("reason", "original-owner-or-battle-unavailable"));return;}
            if(benefit.OwnerStatus is string buff)
            {
                if(!frozen.Active.Rule.Spec.Buffs.Contains(buff))return;
                var actual=frozen.Executor.Self;var witness=TrackOwnerStatus(scope,benefit,actual);int before=actual.GetBuff(buff)?.buffConfig.Level??0;
                try
                {
                    if(benefit.Amount==0&&before>0)actual.RemoveBuff(buff);
                    else if(before!=benefit.Amount)actual.AddBuff(buff,benefit.Amount-before);
                    int after=actual.GetBuff(buff)?.buffConfig.Level??0;
                    Diag.For(log, "career.owner-status")?.Write(
                        ("original", benefit.Key), ("player", benefit.Actor), ("buff", buff),
                        ("previous", before), ("target", benefit.Amount), ("actual", after),
                        ("result", (after==benefit.Amount?"applied":"needs-reconciliation")));
                }
                catch(Exception error){Diag.For(log, "career.owner-status-unavailable")?.Write(("original", benefit.Key), ("reason", error.GetBaseException()));}
                SampleOwnerStatus(witness);
                return;
            }
            if(benefit.Kind==CareerOwnerBenefit.Draw)
            {
                var draw=new TeamOrder{Id=benefit.Key,Room=room.RoomId,Membership=room.Generation,Receiver=benefit.Actor,Payer=benefit.Actor,
                    Rule=benefit.Career,Play=benefit.Action,Step=1,Count=benefit.Amount};
                localOrders[(scope,benefit.Key)]=draw;return;
            }
            var turn=new Turn(this,frozen.Active,frozen.Executor,CareerMoment.FieldResolved,benefit.Career,0,null,frozen.Source,Live);
            var previous=ownerBenefitAction;ownerBenefitAction=benefit.Key;
            try
            {
                switch(benefit.Kind)
                {
                    case CareerOwnerBenefit.Power:turn.ChangeEnergy(benefit.Amount);break;
                    case CareerOwnerBenefit.AdventureHealth:turn.IncreaseAdventureHealth(benefit.Amount,benefit.Step);break;
                    case CareerOwnerBenefit.Shield:turn.GainShield(benefit.Amount);break;
                }
                Diag.For(log, "career.benefit-committed")?.Write(
                    ("original", benefit.Key), ("owner", benefit.Actor), ("amount", benefit.Amount),
                    ("type", benefit.Kind));
            }
            catch(Exception e){Diag.For(log, "career.benefit-needs-reconciliation")?.Write(("original", benefit.Key), ("reason", e.GetBaseException()));}
            finally{turn.Closed=true;ownerBenefitAction=previous;}
        }
        private void ReleaseWorldEffects(ScopeRef scope)
        {
            foreach(var k in benefits.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())benefits.Remove(k);
            foreach(var k in benefitOwners.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())benefitOwners.Remove(k);
            foreach(var k in benefitInbox.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())
            {Diag.For(log, "career.benefit-cancelled")?.Write(("original", k.Key), ("reason", "original-scope-ended"));benefitInbox.Remove(k);}
            foreach(var k in benefitExecutors.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())benefitExecutors.Remove(k);
            ReleaseOwnerStatus(scope);
            foreach(var k in benefitOffered.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())benefitOffered.Remove(k);
            foreach(var k in benefitReceived.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())benefitReceived.Remove(k);
            foreach(var k in combatValues.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())combatValues.Remove(k);
            deliveredBenefits.RemoveWhere(k=>k.Scope.Equals(scope));originalEffects.RemoveWhere(k=>k.Scope.Equals(scope));
        }
        private void CloseWorldEffects()
        {
            benefitProjection?.Dispose();benefits.Clear();benefitInbox.Clear();benefitOwners.Clear();benefitExecutors.Clear();benefitOffered.Clear();benefitReceived.Clear();deliveredBenefits.Clear();
            authorityRules.Clear();worldEffects.Clear();combatValues.Clear();originalEffects.Clear();CloseOwnerStatus();
        }
    }
}
