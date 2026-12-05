using System;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Careers
{
    public abstract class CareerReaction
    {
        public string Career {get;}
        public string LocalId {get;}
        public string Version {get;}
        protected CareerReaction(string career,string id,string version){Career=career;LocalId=id;Version=version;}
    }
    public enum WalletDirection { Income, Spending }
    /// <summary>The bonus uses the accepted base delta once, before the original wallet notification.</summary>
    public sealed class WalletRebate : CareerReaction
    {
        public WalletDirection Direction {get;}
        public int Numerator {get;}
        public int Denominator {get;}
        public string? LegacyRemainder {get;}
        public WalletRebate(string career,string id,string version,WalletDirection direction,int numerator,int denominator,string? legacyRemainder=null)
            :base(career,id,version){Direction=direction;Numerator=numerator;Denominator=denominator;LegacyRemainder=legacyRemainder;}
    }
    /// <summary>Signed gold made up of a fixed part, native wallet fraction and an owned status fraction, less a status balance.
    /// A missing source card selects the original player's completed draw phase.</summary>
    public sealed class CareerGoldTrade : CareerReaction
    {
        public string? Card {get;}
        public int FixedAmount {get;}
        public int WalletDivisor {get;}
        public string? BalanceStatus {get;}
        public int StatusDivisor {get;}
        public string? CreditStatus {get;}
        public bool LimitToWallet {get;}
        public bool Expense {get;}
        public CareerGoldTrade(string career,string id,string version,string? card,int fixedAmount,bool expense,
            int walletDivisor=0,string? balanceStatus=null,int statusDivisor=1,string? creditStatus=null,bool limitToWallet=false)
            :base(career,id,version)
        {Card=card;FixedAmount=fixedAmount;Expense=expense;WalletDivisor=walletDivisor;BalanceStatus=balanceStatus;StatusDivisor=statusDivisor;CreditStatus=creditStatus;LimitToWallet=limitToWallet;}
        public int Quote(int gold,int balance,int credit)
        {
            long requested=Math.Max(0L,FixedAmount+(WalletDivisor>0?(long)gold/WalletDivisor:0L)+(BalanceStatus==null?0L:(long)balance/StatusDivisor)-(CreditStatus==null?0L:credit));
            int amount=(int)Math.Min(LimitToWallet?gold:int.MaxValue,requested);
            return Expense?-amount:amount;
        }
    }
    public enum DamageReceiver { InjuredCareer, OwnerHittingMarkedTarget }
    public enum DamageBenefit { Shield, AdventureGold }
    public enum DamageMeasure { HealthLost, ShieldAbsorbed, Both }
    /// <summary>Eligibility and the source owner are captured at damage input. Amounts use the completed native segment.</summary>
    public sealed class DamageDividend : CareerReaction
    {
        public DamageReceiver Receiver {get;}
        public DamageMeasure Measure {get;}
        public DamageBenefit Benefit {get;}
        public string? TargetMark {get;}
        public DamageDividend(string career,string id,string version,DamageReceiver receiver,DamageMeasure measure,DamageBenefit benefit,string? targetMark=null)
            :base(career,id,version){Receiver=receiver;Measure=measure;Benefit=benefit;TargetMark=targetMark;}
    }
    public sealed class TargetedBuffSkill : CareerReaction
    {
        public string Skill {get;}
        public string Buff {get;}
        public int Stacks {get;}
        public int Cooldown {get;}
        public TargetedBuffSkill(string career,string id,string version,string skill,string buff,int stacks,int cooldown)
            :base(career,id,version){Skill=skill;Buff=buff;Stacks=stacks;Cooldown=cooldown;}
    }
    public interface ICareerReactionApi
    {
        Result<Revision> Register(CareerReaction rule);
        Result<Revision> Update(CareerReaction rule,Revision expected);
        Result<Unit> Withdraw(string localId,Revision expected);
    }
}
