using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Careers
{
    public enum FieldTriggerMode { Add, IfDifferent, Observe, AfterSource }
    public sealed class CareerFieldTrigger
    {
        public string Definition {get;}
        public int Amount {get;}
        public FieldTriggerMode Mode {get;}
        public string? HandCondition {get;}
        public CareerFieldTrigger(string definition,int amount=1,FieldTriggerMode mode=FieldTriggerMode.Add,string? handCondition=null)
        {Definition=definition;Amount=amount;Mode=mode;HandCondition=handCondition;}
    }
    public sealed partial class CareerFieldDefinition
    {
        public string Field {get;}
        public string Career {get;}
        public string Version {get;}
        public int Maximum {get;}
        public IReadOnlyList<CareerFieldTrigger> Cards {get;}
        public IReadOnlyList<CareerFieldTrigger> Skills {get;}
        public CareerFieldDefinition(string field,string career,string version,int maximum,IEnumerable<string> cards,IEnumerable<string> skills)
            :this(field,career,version,maximum,System.Linq.Enumerable.Select(cards,c=>new CareerFieldTrigger(c)),System.Linq.Enumerable.Select(skills,c=>new CareerFieldTrigger(c))){}
        public CareerFieldDefinition(string field,string career,string version,int maximum,IEnumerable<CareerFieldTrigger> cards,IEnumerable<CareerFieldTrigger> skills)
        {Field=field;Career=career;Version=version;Maximum=maximum;Cards=new List<CareerFieldTrigger>(cards).AsReadOnly();Skills=new List<CareerFieldTrigger>(skills).AsReadOnly();}
    }
    public sealed class BattleFieldSnapshot
    {
        public string Field {get;}
        public string Source {get;}
        public int Stacks {get;}
        public long Revision {get;}
        public BattleFieldSnapshot(string field,string source,int stacks,long revision){Field=field;Source=source;Stacks=stacks;Revision=revision;}
    }
    public interface ICareerWorldApi
    {
        Result<Revision> RegisterEquipmentEffects(string career,string version,IReadOnlyList<string> items,Action<ICareerEquipmentTurn> handler,params string[] observedOwnerBuffs);
        Result<Revision> UpdateEquipmentEffects(string career,string version,IReadOnlyList<string> items,Revision expected,Action<ICareerEquipmentTurn> handler,params string[] observedOwnerBuffs);
        Result<Unit> WithdrawEquipmentEffects(string career,Revision expected);
        Result<Revision> RegisterField(CareerFieldDefinition definition);
        Result<Revision> UpdateField(CareerFieldDefinition definition,Revision expected);
        Result<Unit> WithdrawField(string field,Revision expected);
        Result<BattleFieldSnapshot> ReadField(ScopeRef battle);
        Result<IDisposable> ObserveField(ScopeRef battle,Action<BattleFieldSnapshot> changed);
        Result<Revision> RegisterNextTurnBuff(string career,string buff,string version,Action<ICareerNextTurnBuff> next);
        Result<Revision> UpdateNextTurnBuff(string career,string buff,string version,Revision expected,Action<ICareerNextTurnBuff> next);
        Result<Unit> WithdrawNextTurnBuff(string buff,Revision expected);
        Result<Revision> RegisterAuthorityRules(string career,string version,string afterActionBuff,string originalCard,Action<ICareerAuthorityTurn> handler,params string[] ownerStatuses);
        Result<Revision> UpdateAuthorityRules(string career,string version,string afterActionBuff,string originalCard,Revision expected,Action<ICareerAuthorityTurn> handler,params string[] ownerStatuses);
        Result<Unit> WithdrawAuthorityRules(string career,Revision expected);
        Result<IReadOnlyList<CareerShieldClaim>> GetShieldClaims(ScopeRef battle);
        Result<Unit> ClaimShield(ScopeRef battle,string originalId);
    }
    public enum FieldDisposition { Applied, AlreadyActive, Observed }
    public sealed class FieldApplication
    {
        public string Action {get;}
        public int Step {get;}
        public long Sequence {get;}
        public string Definition {get;}
        public BattleFieldSnapshot Before {get;}
        public BattleFieldSnapshot After {get;}
        public FieldDisposition Disposition {get;}
        public FieldApplication(string action,int step,string definition,BattleFieldSnapshot before,BattleFieldSnapshot after,FieldDisposition disposition,long sequence=0)
        {Action=action;Step=step;Definition=definition;Before=before;After=after;Disposition=disposition;Sequence=sequence;}
    }
    /// <summary>Only available in the original player's native career callback. Unit handles must still match the existing battle generation.</summary>
    public interface ICareerWorldTurn:ICareerBoardTurn
    {
        IReadOnlyList<CombatUnitSnapshot> Units(CareerTargets side);
        void At(CombatUnitRef target,Action<ICareerWorldTurn> effect);
        void AsCard(string ownDefinition,Action<ICareerWorldTurn> effect);
        string OriginalAction {get;}
        string? OriginalCard {get;}
        void ChooseOneHand(string title,Action<ICareerWorldTurn,CombatCardView,CardCostQuote> selected);
        BattleFieldSnapshot SharedField {get;}
        FieldApplication? FieldApplication {get;}
        void AdjustBattleEnergyMaximum(int amount);
        void IncreaseAdventureHealth(int amount,string step="health");
        void RepeatNextCard(int uses);
    }
    /// <summary>Available on the battle field service. At each native end of the original holder's turn,
    /// grant the current stack count to each declared status in order.</summary>
    public interface ICareerRoundEndBuffApi
    {
        Result<Revision> RegisterRoundEndBuff(string career,string buff,string version,IReadOnlyList<string> grants);
        Result<Revision> UpdateRoundEndBuff(string career,string buff,string version,Revision expected,IReadOnlyList<string> grants);
        Result<Unit> WithdrawNextTurnBuff(string buff,Revision expected);
    }
    public interface ICareerNextTurnBuff
    {
        int Stacks {get;}
        int MaximumHealth {get;}
        void Damage(int amount,string damageType);
        void SkipTurn();
        void Remove();
    }
    public enum CareerAuthorityMoment { FieldSource, AfterAction }
    public enum ShieldClaimStatus { Available, Claimed, TimedOut, Cancelled, NeedsReconciliation, Settling }
    /// <summary>Optional view on the live authority turn. At capacity, the oldest available offer in this channel settles for its original timeout target.</summary>
    public interface IBoundedShieldClaimTurn
    {
        void OpenShieldClaim(CombatUnitRef target,int maximumHealthPercent,int seconds,string step,int pendingLimit);
    }
    public sealed class CareerShieldClaim
    {
        public string Id {get;}public string Career {get;}public string Target {get;}public long DueUnixMilliseconds {get;}
        public ShieldClaimStatus Status {get;}public string Beneficiary {get;}public int ActualShield {get;}
        public CareerShieldClaim(string id,string career,string target,long dueUnixMilliseconds,ShieldClaimStatus status,string beneficiary,int actualShield)
        {Id=id;Career=career;Target=target;DueUnixMilliseconds=dueUnixMilliseconds;Status=status;Beneficiary=beneficiary;ActualShield=actualShield;}
    }
    public enum CareerOwnerBenefit { Power, Draw, AdventureHealth, Shield }
    /// <summary>按提供者的反应表执行一次命中。返回修正后的主伤害，次级效果不计入该值。</summary>
    public interface ICareerElementTurn
    {
        int ProjectedMaximumHealth {get;}
        int Element(Content.PublishedResourceRef program,CombatUnitRef target,string incoming,int damage,bool wholeSide,string step,
            Action<CombatUnitRef,string,bool,string> reacted);
    }

    public interface ICareerAuthorityTurn
    {
        CareerAuthorityMoment Moment {get;}
        string Definition {get;}
        string Action {get;}
        bool OriginalHandCondition {get;}
        CombatUnitSnapshot Actor {get;}
        bool HasCareer {get;}
        int Magic {get;}
        BattleFieldSnapshot Field {get;}
        IReadOnlyList<CombatUnitSnapshot> Enemies();
        CombatUnitSnapshot? Read(CombatUnitRef unit);
        void Damage(CombatUnitRef target,int amount,string type="Normal");
        void AddBuff(CombatUnitRef target,string buff,int amount);
        void RemoveBuff(CombatUnitRef target,string buff,int amount,bool all=false);
        int State(string name);
        int OwnerStatus(string id);
        void SetState(string name,int value);
        string Pick(string name,IReadOnlyList<string> options);
        void GiveOwner(CareerOwnerBenefit benefit,int amount,string step);
        void OpenShieldClaim(CombatUnitRef target,int maximumHealthPercent,int seconds,string step);
    }
}
