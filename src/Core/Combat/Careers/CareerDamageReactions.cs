using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Effects;
using Aura.Core.Companions;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class DividendRecipient
        {
            internal ReactionEntry Terms=null!;
            internal StatusManager Body=null!;
            internal string Member="";
            internal bool Seat;
        }

        private readonly Dictionary<CombatSettlement,List<DividendRecipient>> pendingDividends=new Dictionary<CombatSettlement,List<DividendRecipient>>();
        private readonly Dictionary<(ScopeRef Battle,string Operation,string Step),(CombatSettlement Fact,DividendRecipient[] Terms)> waitingForOwner=
            new Dictionary<(ScopeRef,string,string),(CombatSettlement,DividendRecipient[])>();
        private CompanionProjectionService companionOrigins=null!;
        private CardWalletService dividendWallet=null!;

        internal void ConfigureDividends(CombatEffectsService effects,CompanionProjectionService companions,CardWalletService wallet)
        {
            companionOrigins=companions;
            dividendWallet=wallet;wallet.TradeReady=CanWriteTrade;
            companionOrigins.VerifiedDamageOwner+=ApplyVerifiedOwner;
            effects.RecordInput+=CaptureDividends;
            effects.RecordOutcome+=SettleDividends;
        }

        private string? AttackingMember(CombatSettlement fact,FightManager fight)
        {
            var executor=fact.Source.Executor;
            if(executor==null)return null;
            var action=CompanionProjectionService.CurrentAction(executor);
            if(action!=null)return action.OriginalOwner?.Id;
            if(companionOrigins.RequiresOriginalAction(executor))return null;
            if(fact.Source.Owner is OwnerRef owner&&owner.Kind==OwnerKind.Player)return owner.Id;
            if(fight.statuses.TryGetValue(executor.InstanceId,out var source)&&
                (source.fatherObject is FightPlayer||source.fatherObject is OtherPlayer))return FieldOwner(source);
            return null;
        }

        private void CaptureDividends(CombatSettlement fact,CombatTeam actorTeam,CombatHostUnit target)
        {
            if(fact.Kind!=CombatEffectKind.Damage||FightManager.Instance is not FightManager fight||
                fight.IsFake||fight.statuses==null||target.Dead||target.Identity is not StatusManager original||
                !cards.Current.Equals(fact.Target.Battle)||!scopes.IsLive(fact.Target.Battle))return;
            try
            {
                var recipients=new List<DividendRecipient>();
                // The companion's controller is a real player. A combat seat's earnings
                // belong to that specific body and must never fall back to the controller.
                var attackingSeat=fact.Source.Executor is CombatUnitRef executing&&
                    fight.statuses.TryGetValue(executing.InstanceId,out var sourceBody)&&
                    NativeCompanions.SeatCareer(sourceBody)!=null?sourceBody:null;
                string? actor=attackingSeat==null?AttackingMember(fact,fight):null;
                foreach(var entry in reactions.Values.Where(r=>r.Live&&r.Rule is DamageDividend)
                    .OrderBy(r=>r.Provider,StringComparer.Ordinal).ThenBy(r=>r.Rule.LocalId,StringComparer.Ordinal))
                {
                    var rule=(DamageDividend)entry.Rule;
                    string? member;
                    if(rule.Receiver==DamageReceiver.InjuredCareer)
                    {
                        if(IsFieldAuthority&&NativeCompanions.SeatCareer(original)==rule.Career)
                        {
                            recipients.Add(new DividendRecipient{Terms=entry,Member=original.InstanceId,Body=original,Seat=true});
                            continue;
                        }
                        if(original.fatherObject is not FightPlayer&&original.fatherObject is not OtherPlayer)continue;
                        if(!ReferenceEquals(original,FightPlayer.Instance?.Status)||!IsLocalBuffOwner(original))continue;
                        member=scopes.LocalPlayer.Id;
                        if(NativeCareer(member)!=rule.Career)continue;
                    }
                    else
                    {
                        if(!IsFieldAuthority||target.Level(rule.TargetMark!)<=0)continue;
                        if(attackingSeat!=null)
                        {
                            recipients.Add(new DividendRecipient{Terms=entry,Member=attackingSeat.InstanceId,Body=attackingSeat,Seat=true});
                            continue;
                        }
                        member=actor;
                        if(member==null&&fact.Source.Executor is CombatUnitRef source&&companionOrigins.RequiresOriginalAction(source))
                        {
                            // The native target transfer and the original companion slot are verified independently.
                            recipients.Add(new DividendRecipient{Terms=entry});
                            continue;
                        }
                    }
                    if(member==null||!fight.statuses.TryGetValue(member,out var body)||body==null||
                        (body.fatherObject is not FightPlayer&&body.fatherObject is not OtherPlayer)||FieldOwner(body)!=member)continue;
                    recipients.Add(new DividendRecipient{Terms=entry,Member=member,Body=body});
                }
                if(recipients.Count>0)pendingDividends[fact]=recipients;
            }
            catch(Exception error){Diag.For(log, "career.dividend-input-unavailable")?.Write(("operation", fact.Operation.Value), ("reason", error.GetBaseException()));}
        }

        private void SettleDividends(CombatSettlement fact,CombatHostUnit after)
        {
            if(!pendingDividends.TryGetValue(fact,out var frozen))return;
            pendingDividends.Remove(fact);
            if(fact.Outcome!=CombatOutcome.Applied||FightManager.Instance is not FightManager fight||
                fight.IsFake||!scopes.IsLive(fact.Target.Battle)||!cards.Current.Equals(fact.Target.Battle))return;
            var missing=frozen.Where(r=>r.Member.Length==0&&DividendAmount((DamageDividend)r.Terms.Rule,fact)>0).ToArray();
            if(missing.Length>0)waitingForOwner[(fact.Target.Battle,fact.Operation.Value,fact.Step.Value)]=(fact,missing);
            foreach(var recipient in frozen.Where(r=>r.Member.Length>0))
            {
                var rule=(DamageDividend)recipient.Terms.Rule;
                int amount=DividendAmount(rule,fact);
                if(amount<=0)continue;
                try
                {
                    if(rule.Benefit==DamageBenefit.AdventureGold)
                    {
                        if(recipient.Seat)
                        {
                            if(!NativeCompanions.TryCreditSeat(recipient.Body,amount))
                                Diag.For(log,"career.dividend-unresolved")?.Write(("operation",fact.Operation.Value),
                                    ("step",fact.Step.Value),("member",recipient.Member),("reason","original-seat-retired"));
                            continue;
                        }
                        dividendWallet.AdmitSettlementGold(fact,recipient.Member,recipient.Terms.Provider,rule.LocalId,rule.Version,amount);
                    }
                    else if(Living(fight,recipient.Body)&&!recipient.Body.IsApplyingAuthoritativeStatus)
                    {
                        int before=recipient.Body.Defend;
                        recipient.Body.Defend=(int)Math.Min(int.MaxValue,(long)before+amount);
                        Diag.For(log, "career.dividend-shield")?.Write(
                            ("operation", fact.Operation.Value), ("step", fact.Step.Value), ("member", recipient.Member),
                            ("actual", (recipient.Body.Defend-before)));
                    }
                }
                catch(Exception error){Diag.For(log, "career.dividend-unresolved")?.Write(
                    ("operation", fact.Operation.Value), ("step", fact.Step.Value), ("member", recipient.Member),
                    ("reason", error.GetBaseException()));}
            }
        }

        private static int DividendAmount(DamageDividend rule,CombatSettlement fact)=>(int)Math.Min(int.MaxValue,
            (rule.Measure==DamageMeasure.ShieldAbsorbed?0L:fact.HealthLost)+(rule.Measure==DamageMeasure.HealthLost?0L:fact.ShieldAbsorbed));

        private void ApplyVerifiedOwner(ScopeRef battle,string operation,string step,CompanionActionFact action)
        {
            var key=(battle,operation,step);
            if(!waitingForOwner.TryGetValue(key,out var original)||!scopes.IsLive(battle)||!IsFieldAuthority||
                action.OriginalOwner is not OwnerRef player||player.Kind!=OwnerKind.Player)return;
            var actor=original.Fact.Source.Executor;
            if(actor==null||actor.InstanceId!=action.Unit.InstanceId||actor.Generation!=action.Unit.Generation||!actor.Battle.Equals(action.Unit.Battle))return;
            foreach(var recipient in original.Terms)
            {
                var rule=(DamageDividend)recipient.Terms.Rule;
                dividendWallet.AdmitSettlementGold(original.Fact,player.Id,recipient.Terms.Provider,rule.LocalId,rule.Version,DividendAmount(rule,original.Fact));
            }
            waitingForOwner.Remove(key);
        }

        private void ReleaseDamageReactions(ScopeRef scope)
        {
            foreach(var key in waitingForOwner.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())
            {
                waitingForOwner.Remove(key);
                Diag.For(log, "career.dividend-unresolved")?.Write(
                    ("operation", key.Operation), ("step", key.Step), ("reason", "original-companion-slot-unconfirmed"));
            }
            foreach(var pending in pendingDividends.Keys.Where(k=>k.Target.Battle.Equals(scope)).ToArray())pendingDividends.Remove(pending);
        }

        private void CloseReactionDamage()
        {
            if(boardEffects!=null){boardEffects.RecordInput-=CaptureDividends;boardEffects.RecordOutcome-=SettleDividends;}
            if(companionOrigins!=null)companionOrigins.VerifiedDamageOwner-=ApplyVerifiedOwner;
            cards.CaptureTradeSources=null;priorTrades.Clear();paidTrades.Clear();
            if(dividendWallet!=null)dividendWallet.TradeReady=_=>false;
            pendingDividends.Clear();waitingForOwner.Clear();
        }
    }
}
