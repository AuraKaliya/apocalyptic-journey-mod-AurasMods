using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class ReactionEntry
        {
            internal CareerReaction Rule=null!;
            internal string Provider="",Signature="";
            internal long Revision;
            internal readonly HashSet<SessionAccess> Sessions=new HashSet<SessionAccess>();
            internal bool Live=>Sessions.Any(session=>session.IsActive);
        }
        private readonly Dictionary<(string Provider,string Id),ReactionEntry> reactions=new Dictionary<(string,string),ReactionEntry>();
        private long reactionVersion;
        internal ICareerReactionApi BindReactions(SessionAccess owner)=>new ReactionApi(this,owner);
        private sealed class ReactionApi:ICareerReactionApi
        {
            private readonly CareerRuleService service;
            private readonly SessionAccess owner;
            internal ReactionApi(CareerRuleService service,SessionAccess owner){this.service=service;this.owner=owner;}
            public Result<Revision> Register(CareerReaction rule)=>service.SaveReaction(owner,rule,null);
            public Result<Revision> Update(CareerReaction rule,Revision expected)=>service.SaveReaction(owner,rule,expected);
            public Result<Unit> Withdraw(string localId,Revision expected)
            {
                var allowed=owner.CheckControl();if(!allowed.IsSuccess)return allowed;
                if(!ValidId(localId)||!service.reactions.TryGetValue((owner.Provider.Value,localId),out var entry))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The original reaction is unavailable.");
                if(entry.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The reaction changed.");
                service.KeepTrade(entry);service.reactions.Remove((owner.Provider.Value,localId));service.network.ProjectionsChanged();return Result<Unit>.Success(Unit.Value);
            }
        }
        private Result<Revision> SaveReaction(SessionAccess source,CareerReaction rule,Revision? expected)
        {
            var allowed=source.CheckControl();if(!allowed.IsSuccess)return Result<Revision>.Failure(allowed.Error);
            if(rule==null||!ValidId(rule.Career)||!ValidId(rule.Version)||!ValidId(rule.LocalId)||
                !declarations.TryGetValue(rule.Career,out var career)||!career.Handlers.ContainsKey(source)||!ValidReaction(career.Spec,rule))
                return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"The original career, mark, skill or reaction terms are invalid.");
            var key=(source.Provider.Value,rule.LocalId);reactions.TryGetValue(key,out var entry);
            if(expected.HasValue&&(entry==null||entry.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"The original reaction changed.");
            var signature=Aura.Foundation.Storage.AtomicFileStore.Key(rule.GetType().Name+"/"+JsonConvert.SerializeObject(rule));
            if(entry!=null&&entry.Signature!=signature&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"Another reaction has this identity.");
            if(entry==null||entry.Signature!=signature)
            {
                if(rule is TargetedBuffSkill skill&&reactions.Any(x=>x.Key!=key&&x.Value.Rule is TargetedBuffSkill other&&other.Skill==skill.Skill))
                    return Result<Revision>.Failure(CoreErrorCode.Conflict,"The native skill already has a targeted reaction.");
                if(entry!=null)KeepTrade(entry);
                reactions[key]=entry=new ReactionEntry{Rule=rule,Provider=source.Provider.Value,Signature=signature,Revision=++reactionVersion};
            }
            var current=entry;
            if(current.Sessions.Add(source))source.OnClose(()=>{
                current.Sessions.Remove(source);
                if(!current.Live&&reactions.TryGetValue(key,out var installed)&&ReferenceEquals(current,installed)){KeepTrade(current);reactions.Remove(key);}
            });
            network.ProjectionsChanged();return Result<Revision>.Success(new Revision(current.Revision));
        }
        private static bool ValidReaction(CareerRule rule,CareerReaction entry)
        {
            switch(entry)
            {
                case CareerGoldTrade trade:return (trade.Card==null||rule.Cards.Contains(trade.Card))&&trade.FixedAmount>=0&&trade.WalletDivisor>=0&&trade.StatusDivisor>0&&
                    (trade.BalanceStatus==null||rule.Buffs.Contains(trade.BalanceStatus))&&(trade.CreditStatus==null||rule.Buffs.Contains(trade.CreditStatus));
                case WalletRebate rebate:return Enum.IsDefined(typeof(WalletDirection),rebate.Direction)&&rebate.Numerator>=0&&rebate.Denominator>0&&
                    (rebate.LegacyRemainder==null||ValidId(rebate.LegacyRemainder));
                case TargetedBuffSkill skill:return rule.Skills.Contains(skill.Skill)&&rule.Buffs.Contains(skill.Buff)&&skill.Stacks>0&&skill.Cooldown>=0;
                case DamageDividend benefit:return Enum.IsDefined(typeof(DamageMeasure),benefit.Measure)&&Enum.IsDefined(typeof(DamageBenefit),benefit.Benefit)&&
                    (benefit.Receiver==DamageReceiver.InjuredCareer&&benefit.Benefit==DamageBenefit.Shield&&benefit.TargetMark==null||
                     benefit.Receiver==DamageReceiver.OwnerHittingMarkedTarget&&benefit.Benefit==DamageBenefit.AdventureGold&&rule.Buffs.Contains(benefit.TargetMark));
                default:return false;
            }
        }
    }
}
