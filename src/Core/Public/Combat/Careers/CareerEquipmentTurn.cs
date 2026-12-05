using System.Collections.Generic;
using Aura.Core.Api.Combat.Effects;
namespace Aura.Core.Api.Combat.Careers;

public enum EquipmentMoment { OwnerTurn, PaidAction }

/// <summary>Room host only. The holder's native equipment instances, actor generation, room and original turn or paid action are frozen on admission.</summary>
public interface ICareerEquipmentTurn
{
    EquipmentMoment Moment {get;}
    bool Holds(string definition);
    int ActorStacks(string buff);
    IReadOnlyList<CombatUnitSnapshot> Enemies();
    IReadOnlyList<CombatUnitSnapshot> LivingUnits();
    IReadOnlyList<string> PositiveBuffs(CombatUnitRef enemy);
    string Pick(string channel,IReadOnlyList<string> candidates);
    void Add(CombatUnitRef enemy,string buff,int count);
    int Remove(CombatUnitRef enemy,string buff);
    void Trigger(CombatUnitRef target,string buff,string nativeEvent,string? consumeAgainst=null);
    int Increment(string counter,int period);
    void GiveHolder(string buff,int count,string step);
    void GiveHolder(CareerOwnerBenefit benefit,int amount,string step);
    void IncreaseHolderMaximum(int amount,string step);
}
