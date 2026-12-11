using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Combat.Careers
{
    /// <summary>Claims one response for this career and this recipient's original round while receiving an actual positive buff increase.</summary>
    public interface ICareerReceivedBuff
    {
        bool TryClaimRound(string localId);
    }
    public enum CareerBuffPolarity { Any, Positive, Negative }
    public sealed class CareerPriceQuery
    {
        public string Definition { get; }
        public IReadOnlyCollection<string> Tags { get; }
        public CardCostQuote Cost { get; }
        public IReadOnlyDictionary<string,int> Buffs { get; }
        public CareerPriceQuery(string definition,IReadOnlyCollection<string> tags,CardCostQuote cost,IReadOnlyDictionary<string,int> buffs)
        {Definition=definition;Tags=tags;Cost=cost;Buffs=buffs;}
    }
    public sealed class CareerCardDefinition
    {
        public string Id { get; }
        public string Name { get; }
        public int Rarity { get; }
        public IReadOnlyList<string> Tags { get; }
        public IReadOnlyList<string> Names { get; }
        public bool EnabledPack { get; }
        public CareerCardDefinition(string id,string name,int rarity,IReadOnlyList<string> tags,IReadOnlyList<string> names,bool enabledPack)
        {Id=id;Name=name;Rarity=rarity;Tags=tags;Names=names;EnabledPack=enabledPack;}
    }
    /// <summary>Bound to the original local combatant. A started choice retains its declaration and rechecks its module, player, battle and any required physical target.</summary>
    public interface ICareerBoardTurn : ICareerTurn
    {
        ScopeRef Battle { get; }
        OwnerRef Player { get; }
        int Health { get; }
        string ReadText(string key);
        void WriteText(string key,string value);
        IReadOnlyList<CombatCardView> Cards();
        IReadOnlyList<CareerCardDefinition> Definitions(string? tag=null);
        CareerCardDefinition? CardInfo(string definition);
        void Give(string definition,CardZone zone=CardZone.Hand,string? tag=null);
        void GivePrepared(string definition,IReadOnlyList<string> tags,int? fixedBattleCost=null);
        bool Burn(string instance);
        void MarkCard(string instance,string tag);
        void DrawMarked(int count,string tag,Action<ICareerBoardTurn> settled);
        CardCostQuote GetPrice(string instance);
        void ModifyCost(CostModifierSpec spec);
        void ForgetCost(string localId);
        /// <summary>Register pure, battle-local quote contributions. A payment callback exposes only the contributions that survived arbitration.</summary>
        void SetPricing(Func<CareerPriceQuery,IReadOnlyList<CostModifierSpec>> evaluate);
        IReadOnlyList<CostModifierSpec> AppliedPrices { get; }
        string? PlayId { get; }
        string DrawRandom(string pool,IReadOnlyList<RandomCandidate> candidates);
        void Choose(string title,IReadOnlyList<ChoiceOption> options,bool canCancel,Action<ICareerBoardTurn,string?> finish,bool requireOriginalTarget=false);
        void ChangeHealth(int delta);
        int BuffKinds(CareerTargets targets,CareerBuffPolarity polarity=CareerBuffPolarity.Any);
        void AdjustBuffs(CareerTargets targets,CareerBuffPolarity polarity,int add,bool doubleCurrent=false);
        void DoubleShields(CareerTargets targets);
        bool OwnsBlessing(string id);
        bool OwnsRelic(string id);
        bool GiveBlessing(string id);
        void SetUsable(bool usable);
        void SetDamageDisplay(int amount);
        void GrantRandomPositiveBuff(int count);
        bool SettledOnEnemy { get; }
        /// <summary>Actual positive layer change on the original unit during AppliedBuff or ReceivedBuff.</summary>
        int SettledBuffDelta { get; }
        CareerBuffPolarity SettledPolarity { get; }
        void SetBuffLevel(string definition,int level,bool keepZero=false);
        /// <summary>During the owner's paid card effect, spend the named counter once to add levels to an eligible incoming native buff.</summary>
        void SetBuffBonus(string counter,int cost,int add,IReadOnlyList<string> excluded);
        bool HasBuff(string definition);
    }
    public sealed class CareerPartyCard
    {
        public string Definition { get; }
        public string PlayId { get; }
        public int EffectNumber { get; }
        public string Previous { get; }
        internal CareerPartyCard(string definition,string play,int effect,string previous)
        {Definition=definition;PlayId=play;EffectNumber=effect;Previous=previous;}
    }
    public sealed class CareerPartyResult
    {
        public string State { get; }
        public int DrawEach { get; }
        /// <summary>Optional public state after the registered buff disappears. A null value preserves the original full reset.</summary>
        public string? StateAfterBuffRemoved { get; }
        /// <summary>One draw count per ordered effect. A zero is a local effect without a draw. Null denotes an ordinary immediate party rule.</summary>
        public IReadOnlyList<int>? OrderedDraws { get; }
        /// <summary>Set when an older public state cannot establish the original order. The owner stops before the first effect.</summary>
        public string? SequenceFailure { get; }
        public CareerPartyResult(string state,int drawEach=0):this(state,drawEach,null,null){}
        public CareerPartyResult(string state,int drawEach,string? stateAfterBuffRemoved,IReadOnlyList<int>? orderedDraws,string? sequenceFailure=null)
        {
            State=state;DrawEach=drawEach;StateAfterBuffRemoved=stateAfterBuffRemoved;SequenceFailure=sequenceFailure;
            OrderedDraws=orderedDraws==null?null:new List<int>(orderedDraws).AsReadOnly();
        }
    }
    /// <summary>During a paid card effect, freeze one private step per public draw count. After each step Core
    /// waits for the original recipients' checked hand dispositions and returned on-draw scripts before proceeding.
    /// A changed owner, battle or membership ends the sequence. The same card-effect identity starts it once.</summary>
    public interface ICareerPartySequenceTurn
    {
        void RunPartySequence(IReadOnlyList<int> draws,Action<ICareerBoardTurn,int> effect,Action<ICareerBoardTurn>? completed=null);
    }
    public enum CareerDrawStatus { Pending, Completed, Rejected, NeedsReconciliation }
    public sealed class CareerDrawReceipt
    {
        public string Id {get;}
        public string Play {get;}
        public int Requested {get;}
        public int Accounted {get;}
        public CareerDrawStatus Status {get;}
        public string Reason {get;}
        public IReadOnlyList<OperationId> Batches {get;}
        internal CareerDrawReceipt(string id,string play,int requested,int accounted,CareerDrawStatus status,string reason,IEnumerable<OperationId> batches)
        {Id=id;Play=play;Requested=requested;Accounted=accounted;Status=status;Reason=reason;Batches=new List<OperationId>(batches).AsReadOnly();}
    }
    /// <summary>Optional local ownership query. An active card pack alone does not imply this career.</summary>
    public interface ILocalCareerApi
    {
        Result<bool> HasCareer(ScopeRef battle,string career);
    }
    public interface ICareerBoardApi
    {
        Result<IReadOnlyDictionary<string,string>> GetBoard(ScopeRef battle,OwnerRef player,string career);
        Result<IDisposable> ObserveBoards(Action<ScopeRef> changed);
        /// <summary>Only the recipient may inspect these original battle batches and query each physical ICombatCardApi hand-entry receipt.</summary>
        Result<IReadOnlyList<CareerDrawReceipt>> GetPartyDraws(ScopeRef battle,OwnerRef player);
        /// <summary>The host evaluates owned card definitions from authenticated original payments, once per actual effect and payer. Recipients receive their own draw order.</summary>
        Result<Unit> RegisterPartyCards(string career,string version,IReadOnlyList<string> definitions,Func<CareerPartyCard,CareerPartyResult> resolve,
            string? resetOnBuffRemoved=null);
    }
}
