using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Careers
{
    public enum CareerMoment { Initialized, BattleOpened, RoundStarted, Victory, Escape, Skill, Card, BuffApplied, BuffCleared, BuffChanged, ActionStarted, ActionResolved,
        CardPrepared, EquipmentPresent, EquipmentAcquired, RoundEnded, RoundDrawn, AppliedBuff, HandEntered, FieldResolved, EquipmentOffsetConsumed, CheckDiceRolled, ValueDiceRolled, PersonalRecordReady=32, PersonalRecordSettled=33,
        FormFirstEntered=34, FormResumed=35, FormSuspended=36, ReceivedBuff=37, ActionCommitted=38, BeforeCardEffects=39, PaymentConfirmed=40, StackGained=41, CardUseAccepted=42,
        SeatRestored=43, RoundOpening=44, RoundAfterField=45, RoundSnapshot=46, RoundResources=47,
        EnemyStatusIncreased=48, CardObtained=49 }
    public enum CareerTargets { Self, Enemies, All, Selected, Allies }

    /// <summary>Legacy host GameVars storing a counter by player digest or owner suffix. A bare key is accepted only in an original one-player save.</summary>
    public sealed class LegacyCareerCounter
    {
        public string Field { get; }
        public string HashedPrefix { get; }
        public string ValueMember { get; }
        public IReadOnlyList<string> OwnerKeys { get; }
        public string? SoloKey { get; }
        public int Minimum { get; }
        public int Maximum { get; }
        public LegacyCareerCounter(string field,string hashedPrefix,string valueMember,IEnumerable<string> ownerKeys,
            string? soloKey,int minimum,int maximum)
        {Field=field;HashedPrefix=hashedPrefix;ValueMember=valueMember;OwnerKeys=new List<string>(ownerKeys).AsReadOnly();SoloKey=soloKey;Minimum=minimum;Maximum=maximum;}
    }

    /// <summary>One player's native career and the package-owned card and buff scripts which call its rule.</summary>
    public sealed partial class CareerRule
    {
        /// <summary>Run after an original card has paid and before its native effects.
        /// A managed card selection in this callback keeps that original play waiting until the result is applied.</summary>
        public IReadOnlyList<string> DrawSettlementStatuses { get; private set; }=Array.Empty<string>();
        public CareerRule WithDrawSettlement(IEnumerable<string> statuses)
        {
            var copy=(CareerRule)MemberwiseClone();
            copy.DrawSettlementStatuses=new List<string>(statuses).AsReadOnly();
            return copy;
        }
        public string? OffsetStatus { get; private set; }
        public string? OffsetResource { get; private set; }
        public string? OpeningWard { get; private set; }

        /// <summary>指定在原生回合状态每次生效前一比一抵消的资源。消耗按实际扣除层数回报。</summary>
        public CareerRule WithStatusOffset(string status,string resource,string? openingWard=null)
        {
            var copy=(CareerRule)MemberwiseClone();
            copy.OffsetStatus=status;
            copy.OffsetResource=resource;copy.OpeningWard=openingWard;
            return copy;
        }

        public bool HandlesBeforeCardEffects { get; private set; }
        public IReadOnlyList<string> BeforeCardEffectsBuffs { get; private set; }=Array.Empty<string>();
        public bool HandlesPaymentConfirmed { get; private set; }
        public bool HandlesCardUseAccepted { get; private set; }
        /// <summary>Run once at accepted use, including zero cost. A pending listener never holds the native card.</summary>
        public CareerRule WithCardUseAccepted()
        {
            var copy=(CareerRule)MemberwiseClone();
            copy.HandlesCardUseAccepted=true;
            return copy;
        }
        /// <summary>Receive the actual paid quote even when the original card's target has since expired.</summary>
        public CareerRule WithPaymentConfirmed()
        {
            var copy=(CareerRule)MemberwiseClone();
            copy.HandlesPaymentConfirmed=true;
            return copy;
        }
        /// <param name="selfBuffs">When supplied, require at least one of these buffs on the original payer at payment.</param>
        public CareerRule WithBeforeCardEffects(params string[] selfBuffs)
        {
            if(selfBuffs==null||selfBuffs.Any(string.IsNullOrWhiteSpace))throw new ArgumentException("A buff identity is required.",nameof(selfBuffs));
            var copy=(CareerRule)MemberwiseClone();
            copy.HandlesBeforeCardEffects=true;
            copy.BeforeCardEffectsBuffs=Freeze(selfBuffs.Distinct(StringComparer.Ordinal));
            return copy;
        }
        public string Career { get; }
        public string Version { get; }
        public IReadOnlyList<string> Skills { get; }
        public IReadOnlyList<string> Cards { get; }
        public IReadOnlyList<string> Buffs { get; }
        public IReadOnlyList<string> WatchedBuffs { get; }
        public IReadOnlyList<string> PartyHandTags { get; }
        public IReadOnlyList<string> OnceHandTags { get; }
        public string? PartyHandSkill { get; }
        public int PartyHandCooldown { get; }
        public IReadOnlyList<LegacyCareerCounter> LegacyCounters { get; }
        public IReadOnlyList<string> Equipment { get; private set; }=Array.Empty<string>();
        public IReadOnlyList<string> PersonalRecordFields {get;private set;}=Array.Empty<string>();
        public CareerRule WithPersonalRecords(params string[] fields)
        {var copy=(CareerRule)MemberwiseClone();copy.PersonalRecordFields=Freeze(fields);return copy;}

        public CareerRule(string career,string version,IEnumerable<string> skills,IEnumerable<string> cards,
            IEnumerable<string> buffs,IEnumerable<string> watchedBuffs,IEnumerable<string> partyHandTags,string? partyHandSkill=null,int partyHandCooldown=0,IEnumerable<string>? onceHandTags=null,IEnumerable<LegacyCareerCounter>? legacyCounters=null)
        {
            Career=career;Version=version;Skills=Freeze(skills);Cards=Freeze(cards);
            Buffs=Freeze(buffs);WatchedBuffs=Freeze(watchedBuffs);PartyHandTags=Freeze(partyHandTags);PartyHandSkill=partyHandSkill;PartyHandCooldown=partyHandCooldown;
            OnceHandTags=Freeze(onceHandTags??Array.Empty<string>());
            LegacyCounters=new List<LegacyCareerCounter>(legacyCounters??Array.Empty<LegacyCareerCounter>()).AsReadOnly();
        }
        private static IReadOnlyList<string> Freeze(IEnumerable<string> ids)=>new List<string>(ids).AsReadOnly();
        public CareerRule(string career,string version,IEnumerable<string> skills,IEnumerable<string> cards,IEnumerable<string> buffs,IEnumerable<string> equipment)
            :this(career,version,skills,cards,buffs,Array.Empty<string>(),Array.Empty<string>())
        {Equipment=Freeze(equipment);}
    }

    /// <summary>Limits on the current actor's battle buff. An absent buff returns zero.</summary>
    public interface ICareerBuffLimits
    {
        int BuffCap(string definition);
        /// <summary>Reduce the live cap to at least minimum and clamp excess stacks. Returns the effective cap.</summary>
        int ReduceBuffCap(string definition,int amount,int minimum=1);
    }

    /// <summary>Live only during its original, local native callback. Targeted commands reuse the native script executor.</summary>
    public interface ICareerUnitTargets
    {
        IReadOnlyList<string> GetUnits(CareerTargets group);
        int GetStacks(string unit,string buff);
        void DamageUnit(string unit,int amount);
    }
    /// <summary>Explicit result of this card effect only. Independent triggers and costs keep their own results.</summary>
    public interface ICardEffectFeedback
    {
        void ReportSkippedEffect(string reason);
    }

    public interface ICareerTurn
    {
        CareerMoment Moment { get; }
        string Definition { get; }
        bool HasCareer { get; }
        int Debit { get; }
        IReadOnlyCollection<string> CardTags { get; }
        int MaxHealth { get; }
        int Buff(string definition,CareerTargets targets=CareerTargets.Self);
        void AddBuff(string definition,int amount,CareerTargets targets=CareerTargets.Self);
        void RemoveBuff(string definition,CareerTargets targets=CareerTargets.Self);
        void SetBuffCap(string definition,int maximum);
        void TriggerBuff(string definition,string nativeEvent,CareerTargets targets);
        void Heal(int amount);
        void ChangeMaxHealth(int amount);
        void ChangeDamagePercent(int delta);
        void Damage(int amount,CareerTargets targets=CareerTargets.Selected,string type="Normal");
        void GainShield(int amount);
        void Draw(int count);
        void ChangeEnergy(int amount);
        void GrantCard(string definition,bool applyPartyTags=false);
        void Notice(string message);
        Result<Unit> MarkPartyHands(Action<ICareerTurn> committed);
        int Cooldown(string skill);
        void SetCooldown(string skill,int turns);
        int ReadBattleValue(string key);
        void SetBattleValue(string key,int value);
        int ReadAdventureValue(string key);
        void SetAdventureValue(string key,int value);
        IReadOnlyList<string> NegativeBuffs();
    }

    /// <summary>Identifies the payer's original native turn. The first committed paid card shares one claim across all observing providers.</summary>
    public interface ICareerOriginalPlayerAction
    {
        long PlayerTurn { get; }
        bool FirstCommittedAction { get; }
    }

    /// <summary>Writes to the original living local player's body for this action.</summary>
    public interface ICareerLocalBody
    {
        void IncreaseBodyMaximum(int amount);
        /// <summary>Waits within the original payer's battle turn and live body. Readiness may be retried; execution is entered once.</summary>
        void ContinueWhenReady(string name,Func<ICareerBoardTurn,bool> ready,Action<ICareerBoardTurn> apply);
    }

    public interface ICareerRuleApi
    {
        Result<Revision> Register(CareerRule rule,Action<ICareerTurn> handler);
        Result<Revision> Update(CareerRule rule,Revision expected,Action<ICareerTurn> handler);
        Result<Unit> Withdraw(string career,Revision expected);
    }
}
