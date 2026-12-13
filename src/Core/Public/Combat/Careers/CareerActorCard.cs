using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Combat.Careers;

public sealed partial class CareerRule
{
    /// <summary>Bind standard battle moments on an isolated combat seat. The callback
    /// must operate on the supplied combatant only and cannot issue adventure rewards.</summary>
    internal Action<ICareerBoardTurn>? AutomaticTurn {get;private set;}
    public bool HandlesSeatEntry {get;private set;}
    /// <summary>Opt in to HandEntered on a restored teammate's subsequent acquisitions only.</summary>
    public CareerRule WithSeatHandEntry()
    {
        var copy=(CareerRule)MemberwiseClone();copy.HandlesSeatEntry=true;return copy;
    }
    public bool SupportsAutomaticTurns=>AutomaticTurn!=null;
    public IReadOnlyList<CareerSkillCondition> SkillConditions {get;private set;}=Array.Empty<CareerSkillCondition>();
    public IReadOnlyList<string> RequiresOtherHandCard {get;private set;}=Array.Empty<string>();
    /// <summary>Check the actor's actual status before offering and before submitting a skill.</summary>
    public CareerRule WithSkillCondition(string skill,string buff,int minimum)
    {
        if(!Skills.Contains(skill)||!Buffs.Contains(buff)||minimum<=0||SkillConditions.Any(c=>c.Skill==skill&&c.Buff==buff))
            throw new ArgumentException("Expected a declared skill and a positive status threshold.");
        var copy=(CareerRule)MemberwiseClone();
        copy.SkillConditions=Array.AsReadOnly(SkillConditions.Append(new CareerSkillCondition(skill,buff,minimum)).ToArray());
        return copy;
    }
    /// <summary>The other physical card needs to be selectable, not necessarily playable.</summary>
    public CareerRule WithOtherHandCard(string card)
    {
        if(!Cards.Contains(card))throw new ArgumentException("Expected a declared card.",nameof(card));
        var copy=(CareerRule)MemberwiseClone();
        copy.RequiresOtherHandCard=Freeze(RequiresOtherHandCard.Append(card).Distinct(StringComparer.Ordinal));
        return copy;
    }
    public CareerRule WithAutomaticTurns(Action<ICareerBoardTurn> handle)
    {
        var copy=(CareerRule)MemberwiseClone();
        copy.AutomaticTurn=handle??throw new ArgumentNullException(nameof(handle));
        return copy;
    }
    public IReadOnlyList<string> ProjectionCards {get;private set;} = Array.Empty<string>();
    public IReadOnlyList<CareerTargets> ProjectionResultTargets {get;private set;}=Array.AsReadOnly(new[]{CareerTargets.All});
    public bool ShouldSerializeProjectionResultTargets()=>ProjectionCards.Count>0;
    internal Action<CareerActorCard>? ProjectionAction {get;private set;}
    public bool ShouldSerializeProjectionCards() => ProjectionCards.Count != 0;
    /// <summary>Opt package cards into the actor-local callbacks for the frozen revision.</summary>
    public CareerRule WithProjectionCards(IEnumerable<string> cards, Action<CareerActorCard> action)=>
        WithProjectionCards(cards,action,CareerTargets.All);
    /// <summary>List groups whose exact state or synchronous mutation results the handler consumes.</summary>
    public CareerRule WithProjectionCards(IEnumerable<string> cards,Action<CareerActorCard> action,params CareerTargets[] resultTargets)
    {
        var copy = (CareerRule)MemberwiseClone();
        copy.ProjectionCards = Freeze(cards);
        if(resultTargets==null||resultTargets.Any(t=>!Enum.IsDefined(typeof(CareerTargets),t)))throw new ArgumentOutOfRangeException(nameof(resultTargets));
        copy.ProjectionResultTargets=Array.AsReadOnly(resultTargets.Distinct().OrderBy(t=>t).ToArray());
        copy.ProjectionAction = action ?? throw new ArgumentNullException(nameof(action));
        return copy;
    }
}

public sealed class CareerSkillCondition
{
    public string Skill {get;}
    public string Buff {get;}
    public int Minimum {get;}
    internal CareerSkillCondition(string skill,string buff,int minimum){Skill=skill;Buff=buff;Minimum=minimum;}
}

/// <summary>Card effects on the original combatant, targets and hand during this callback.</summary>
public sealed class CareerActorCard : ICareerUnitTargets
{
    private readonly ICareerTurn turn;
    private ICareerCardOperations Ops => turn as ICareerCardOperations ?? throw new InvalidOperationException("The original card operations are unavailable.");
    private ICareerUnitTargets Targets => turn as ICareerUnitTargets ?? throw new InvalidOperationException("The original targets are unavailable.");
    public CareerActorCard(ICareerTurn turn) { this.turn = turn ?? throw new ArgumentNullException(nameof(turn)); }
    public CareerMoment Moment => turn.Moment;
    public string Definition => turn.Definition;
    public FieldApplication? FieldApplication => (turn as ICareerWorldTurn)?.FieldApplication;
    public bool OwnsBlessing(string id)=>((ICareerBoardTurn)turn).OwnsBlessing(id);
    public bool GiveBlessing(string id)=>((ICareerBoardTurn)turn).GiveBlessing(id);
    public int Buff(string id, CareerTargets group = CareerTargets.Self) => turn.Buff(id, group);
    public void AddBuff(string id, int amount, CareerTargets group = CareerTargets.Self) => turn.AddBuff(id, amount, group);
    public void RemoveBuff(string id, CareerTargets group = CareerTargets.Self) => turn.RemoveBuff(id, group);
    public void TriggerBuff(string id, string nativeEvent, CareerTargets group) => turn.TriggerBuff(id, nativeEvent, group);
    public void Damage(int amount, CareerTargets group = CareerTargets.Selected) => turn.Damage(amount, group);
    public void GainShield(int amount) => turn.GainShield(amount);
    public void Draw(int count) => turn.Draw(count);
    public void ChangeEnergy(int amount) => turn.ChangeEnergy(amount);
    public IReadOnlyList<string> GetUnits(CareerTargets group) => Targets.GetUnits(group);
    public int GetStacks(string unit, string id) => Targets.GetStacks(unit, id);
    public void DamageUnit(string unit, int amount) => Targets.DamageUnit(unit, amount);
    public int BuffKinds(CareerTargets group, CareerBuffPolarity polarity) => Ops.BuffKinds(group, polarity);
    public IReadOnlyDictionary<string,int> GetUnitBuffs(string unit, CareerBuffPolarity polarity) => Ops.GetUnitBuffs(unit, polarity);
    public bool ChangeUnitBuff(string unit, string id, int amount) => Ops.ChangeUnitBuff(unit, id, amount);
    public bool RemoveUnitBuff(string unit, string id) => Ops.RemoveUnitBuff(unit, id);
    public int RemoveUnitBuffStacks(string unit, string id) => Ops.RemoveUnitBuffStacks(unit, id);
    public string DrawRandom(string pool, IReadOnlyList<RandomCandidate> candidates) => Ops.DrawRandom(pool, candidates);
    public IReadOnlyList<CombatCardView> Cards()=>Ops.Cards();
    public void SetUsable(bool usable)=>Ops.SetUsable(usable);
    public void ChooseCards(CardSelectionRequest request,Func<CombatCardView,bool> eligible,
        Action<CareerActorCard,CardSelectionResult> complete,bool requireOriginalTarget=false,
        Func<IReadOnlyList<CombatCardView>,IEnumerable<string>>? automatic=null)
        =>((ICardSelectionTurn)turn).ChooseCards(request,eligible,(next,result)=>complete(new CareerActorCard(next),result),requireOriginalTarget,automatic);
    public IReadOnlyList<string> Hand() => Ops.Cards().Where(card => card.Zone == CardZone.Hand).Select(card => card.InstanceId).ToArray();
    public bool DiscardHandCard(string instance) => Ops.DiscardHandCard(instance);
    public bool BurnHandCard(string instance) => Hand().Contains(instance) && Ops.Burn(instance);
    public void SetDamageDisplay(int amount) => Ops.SetDamageDisplay(amount);
    public void SetShieldDisplay(int amount) => Ops.SetShieldDisplay(amount);
}
