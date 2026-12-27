using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Careers.Tests;

// One original combatant. The fixture records what the registered career sends to its host.
// It does not calculate career rewards, select a debt bucket or choose a reaction.
internal class Turn : ICareerTradeTurn, ICardEffectFeedback
{
    internal const string Row="Terrias_terrias_";
    private readonly Registration rules;
    private readonly Dictionary<(string,string),int> levels=new();
    private readonly Dictionary<string,int> caps=new(),battle=new(),cooldown=new();
    private readonly Dictionary<(string?,string),int> cardValues=new();
    internal readonly Dictionary<string,int> Adventure;
    internal readonly List<CombatCardView> Hand=new();
    internal readonly List<(string,int)> Payments=new();
    internal readonly List<(string,int,string)> Hits=new();
    internal readonly List<(CareerTargets,string)> Triggers=new();
    internal readonly List<string> Notices=new(),Skipped=new(),HealthChanges=new();
    internal readonly Queue<int> Rolls=new();
    internal Action<string,string>? OnTrigger;
    internal string[] Enemies={"foe"};
    internal IReadOnlyList<string>? NegativeStatuses;
    internal CombatCardView? Offering;
    internal bool CanBurn=true;
    internal int OfferedCost,Drawn,Shield,Bonus,Preview,Capacity,Repeats;
    internal bool Usable;
    internal bool Projected;
    internal Turn(Registration registration,Dictionary<string,int>? adventure=null)
    {rules=registration;Adventure=adventure??new();}
    internal void Send(CareerMoment moment,string definition="",int debit=0)
    {
        Moment=moment;Definition=definition;Debit=debit;
        if(Projected)rules.Rule.AutomaticTurn!(this);else rules.Handle(this);
    }
    internal void AddCard(string instance,string id,CardZone zone=CardZone.Hand)=>
        Hand.Add(new CombatCardView(instance,id,Player,zone,null));
    public CareerMoment Moment {get;private set;}
    public string Definition {get;private set;}="";
    public int Debit {get;private set;}
    public bool HasCareer {get;set;}=true;
    public IReadOnlyCollection<string> CardTags {get;set;}=Array.Empty<string>();
    public int MaxHealth {get;set;}=100;
    public int Health {get;set;}=21;
    public int Energy {get;set;}
    public int AdventureGold {get;set;}
    public bool IsOriginalPlayerTurn {get;set;}=true;
    public OwnerRef Player {get;}=new(OwnerKind.Player,"holder");
    public ScopeRef Battle=>new(ScopeKind.Battle,"battle",1,Player);
    public string? OriginalCard {get;set;}="card";
    public string OriginalAction=>"action";
    public string? PlayId {get;set;}="play";
    public IReadOnlyList<string> GetUnits(CareerTargets group)=>group switch
    {
        CareerTargets.Self=>new[]{"self"},
        CareerTargets.Allies=>new[]{"self","ally"},
        CareerTargets.All=>new[]{"self","ally"}.Concat(Enemies).ToArray(),
        CareerTargets.Selected=>new[]{"foe"},
        CareerTargets.Enemies=>Enemies,
        _=>throw new NotSupportedException()
    };
    public int GetStacks(string unit,string buff)=>levels.GetValueOrDefault((unit,buff));
    public int Buff(string definition,CareerTargets targets=CareerTargets.Self)=>GetUnits(targets).Sum(u=>GetStacks(u,definition));
    public bool HasBuff(string definition)=>Buff(definition)>0;
    public void SetBuffLevel(string definition,int level,bool keepZero=false)=>levels[("self",definition)]=level;
    public void SetBuffCap(string definition,int maximum)=>caps[definition]=maximum;
    public void AddBuff(string definition,int amount,CareerTargets targets=CareerTargets.Self)
    {
        foreach(var unit in GetUnits(targets))ChangeUnitBuff(unit,definition,amount);
    }
    public bool ChangeUnitBuff(string unit,string definition,int amount)
    {
        int before=GetStacks(unit,definition);
        int after=(int)Math.Clamp((long)before+amount,0,caps.GetValueOrDefault(definition,int.MaxValue));
        levels[(unit,definition)]=after;
        return after!=before;
    }
    public void RemoveBuff(string definition,CareerTargets targets=CareerTargets.Self)
    {foreach(var unit in GetUnits(targets))RemoveUnitBuff(unit,definition);}
    public bool RemoveUnitBuff(string unit,string definition)=>levels.Remove((unit,definition));
    public int RemoveUnitBuffStacks(string unit,string definition)
    {int value=GetStacks(unit,definition);RemoveUnitBuff(unit,definition);return value;}
    public void TriggerBuff(string definition,string nativeEvent,CareerTargets targets)
    {
        Triggers.Add((targets,definition+"/"+nativeEvent));
        if(OnTrigger!=null)foreach(var unit in GetUnits(targets))OnTrigger(unit,definition);
    }
    public void Heal(int amount){HealthChanges.Add("heal "+amount);Health=Math.Min(MaxHealth,Health+amount);}
    public void ChangeMaxHealth(int amount){HealthChanges.Add("max "+amount);MaxHealth+=amount;}
    public void IncreaseAdventureHealth(int amount,string step)=>ChangeMaxHealth(amount);
    public void ChangeDamagePercent(int delta)=>Bonus+=delta;
    public void GainShield(int amount)=>Shield+=amount;
    public void Draw(int count)=>Drawn+=count;
    public void ChangeEnergy(int amount)=>Energy+=amount;
    public void ClearShield()=>Shield=0;
    public void AdjustBattleEnergyMaximum(int amount)=>Capacity+=amount;
    public void RepeatNextCard(int uses)=>Repeats+=uses;
    public int Cooldown(string skill)=>cooldown.GetValueOrDefault(skill);
    public void SetCooldown(string skill,int turns)=>cooldown[skill]=turns;
    public int ReadBattleValue(string key)=>battle.GetValueOrDefault(key);
    public void SetBattleValue(string key,int value)=>battle[key]=value;
    public int ReadAdventureValue(string key)=>Adventure.GetValueOrDefault(key);
    public void SetAdventureValue(string key,int value)=>Adventure[key]=value;
    public int ReadOriginalCardValue(string field)=>cardValues.GetValueOrDefault((OriginalCard,field));
    public void SetOriginalCardValue(string field,int value)=>cardValues[(OriginalCard,field)]=value;
    public bool OwnsRelic(string id)=>false;
    public bool OwnsBlessing(string id)=>false;
    public void Notice(string message)=>Notices.Add(message);
    public void ReportSkippedEffect(string reason)=>Skipped.Add(reason);
    public void SetValueDisplay(int value)=>Preview=value;
    public void SetUsable(bool usable)=>Usable=usable;
    public void RefreshTradePreviews(){}
    public void DamageUnit(string unit,int amount,string damageType)=>Hits.Add((unit,amount,damageType));
    public int RollCheckDie(string step)=>Rolls.Dequeue();
    public Result<Unit> SettleGold(string localId,Action<ICareerTradeTurn,CareerGoldChange> after)
    {
        var spec=(CareerGoldTrade)rules.Reactions[localId];
        int before=AdventureGold;
        int balance=spec.BalanceStatus==null?0:Buff(spec.BalanceStatus);
        int credit=spec.CreditStatus==null?0:Buff(spec.CreditStatus);
        int delta=spec.Quote(before,balance,credit);
        if((long)before+delta<0)return Result<Unit>.Failure(CoreErrorCode.Conflict,"Insufficient gold");
        Payments.Add((localId,delta));AdventureGold=checked(before+delta);
        after(this,new CareerGoldChange("tx-"+Payments.Count,delta,before,AdventureGold,balance,credit));
        return Result<Unit>.Success(Unit.Value);
    }
    public void DiscardEntireHand()=>Hand.RemoveAll(x=>x.Zone==CardZone.Hand);
    public bool DiscardHandCard(string instance)=>Hand.RemoveAll(x=>x.InstanceId==instance&&x.Zone==CardZone.Hand)>0;
    public IReadOnlyList<CombatCardView> Cards()=>Hand.ToArray();
    public void Give(string definition,CardZone zone,string? tag)=>AddCard("given"+Hand.Count,definition,zone);
    public void ChooseOneHand(string title,Action<ICareerWorldTurn,CombatCardView,CardCostQuote> selected)
    {
        if(Offering!=null)selected(this,Offering,GetPrice(Offering.InstanceId));
    }
    public CardCostQuote GetPrice(string instance)=>new(Battle,Player,instance,null,new Revision(1),1,1,OfferedCost,
        OfferedCost,Energy,Array.Empty<CardCostContribution>(),Array.Empty<string>());
    public bool Burn(string instance)=>CanBurn&&DiscardHandCard(instance);

    public IReadOnlyList<string> NegativeBuffs()=>NegativeStatuses??throw new NotSupportedException();
    // Unused host calls fail immediately so an unexpected side effect is visible.
    public void Damage(int amount,CareerTargets targets,string type)=>throw new NotSupportedException();
    internal readonly List<(string Definition,bool PartyTags)> Grants=new();
    internal Action<ICareerTurn>? PendingParty;
    public void GrantCard(string definition,bool applyPartyTags)=>Grants.Add((definition,applyPartyTags));
    public Result<Unit> MarkPartyHands(Action<ICareerTurn> committed)
    {
        if(PendingParty!=null)return Result<Unit>.Failure(CoreErrorCode.Conflict,"仍在等待原回执");
        PendingParty=committed;
        return Result<Unit>.Success(Unit.Value);
    }
    public string ReadText(string key)=>throw new NotSupportedException();
    public void WriteText(string key,string value)=>throw new NotSupportedException();
    public IReadOnlyList<CareerCardDefinition> Definitions(string? tag)=>throw new NotSupportedException();
    public CareerCardDefinition? CardInfo(string definition)=>throw new NotSupportedException();
    public void GivePrepared(string definition,IReadOnlyList<string> tags,int? fixedBattleCost)=>throw new NotSupportedException();
    public void MarkCard(string instance,string tag)=>throw new NotSupportedException();
    public void DrawMarked(int count,string tag,Action<ICareerBoardTurn> settled)=>throw new NotSupportedException();
    public void ModifyCost(CostModifierSpec spec)=>throw new NotSupportedException();
    public void ForgetCost(string localId)=>throw new NotSupportedException();
    public void SetPricing(Func<CareerPriceQuery,IReadOnlyList<CostModifierSpec>> evaluate)=>throw new NotSupportedException();
    public IReadOnlyList<CostModifierSpec> AppliedPrices=>throw new NotSupportedException();
    public string DrawRandom(string pool,IReadOnlyList<RandomCandidate> candidates)=>throw new NotSupportedException();
    public void Choose(string title,IReadOnlyList<ChoiceOption> options,bool canCancel,Action<ICareerBoardTurn,string?> finish,bool requireOriginalTarget)=>throw new NotSupportedException();
    public void ChangeHealth(int delta)=>throw new NotSupportedException();
    public int BuffKinds(CareerTargets targets,CareerBuffPolarity polarity)=>throw new NotSupportedException();
    public void AdjustBuffs(CareerTargets targets,CareerBuffPolarity polarity,int add,bool doubleCurrent)=>throw new NotSupportedException();
    public void DoubleShields(CareerTargets targets)=>throw new NotSupportedException();
    public bool GiveBlessing(string id)=>throw new NotSupportedException();
    public virtual void SetDamageDisplay(int amount)=>throw new NotSupportedException();
    public void GrantRandomPositiveBuff(int count)=>throw new NotSupportedException();
    public bool SettledOnEnemy=>throw new NotSupportedException();
    public int SettledBuffDelta=>throw new NotSupportedException();
    public CareerBuffPolarity SettledPolarity=>throw new NotSupportedException();
    public void SetBuffBonus(string counter,int cost,int add,IReadOnlyList<string> excluded)=>throw new NotSupportedException();
    public IReadOnlyList<CombatUnitSnapshot> Units(CareerTargets side)=>throw new NotSupportedException();
    public void At(CombatUnitRef target,Action<ICareerWorldTurn> effect)=>throw new NotSupportedException();
    public void AsCard(string ownDefinition,Action<ICareerWorldTurn> effect)=>throw new NotSupportedException();
    public BattleFieldSnapshot SharedField=>throw new NotSupportedException();
    public FieldApplication? FieldApplication=>throw new NotSupportedException();
    public IReadOnlyDictionary<string,int> GetUnitBuffs(string unit,CareerBuffPolarity polarity)=>throw new NotSupportedException();
    public void SetShieldDisplay(int amount)=>throw new NotSupportedException();
    public void DamageUnit(string unit,int amount)=>throw new NotSupportedException();
    public string HandArrival(string instance)=>throw new NotSupportedException();
    public Result<Unit> UseTargetedSkill(string localId)=>throw new NotSupportedException();
}
