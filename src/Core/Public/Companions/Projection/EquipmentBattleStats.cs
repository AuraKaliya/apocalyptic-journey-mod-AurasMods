using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Companions;

public enum EquipmentAttribute
{ Health,Armor,OriginMagic,OriginSpirit,OriginLuck,OriginPerception,AllOrigins,Initiative,IntentEnergy,OpeningStatus }

public sealed class EquipmentAttributeBinding
{
    public string Stat {get;}
    public EquipmentAttribute Attribute {get;}
    public string? NativeStatus {get;}
    public EquipmentAttributeBinding(string stat,EquipmentAttribute attribute,string? nativeStatus=null)
    {Stat=stat;Attribute=attribute;NativeStatus=nativeStatus;}
}

public sealed class EquipmentSetAttribute
{
    public string Set {get;}
    public string Id {get;}
    public int Pieces {get;}
    public int Amount {get;}
    public EquipmentAttribute Attribute {get;}
    public string? NativeStatus {get;}
    public EquipmentSetAttribute(string set,string id,int pieces,int amount,EquipmentAttribute attribute,string? nativeStatus=null)
    {Set=set;Id=id;Pieces=pieces;Amount=amount;Attribute=attribute;NativeStatus=nativeStatus;}
}

/// <summary>Rolled stats and set thresholds are evaluated once for a particular legitimate battle entry.</summary>
public sealed class EquipmentBattlePlan
{
    public IReadOnlyList<EquipmentAttributeBinding> Stats {get;}
    public IReadOnlyList<EquipmentSetAttribute> Sets {get;}
    public bool ReadIntentEffects {get;private set;}
    /// <summary>Use threshold effects from this published table's sets[].bonuses[].effects, validated at registration.</summary>
    public EquipmentBattlePlan WithIntentEffects()=>new EquipmentBattlePlan(Stats,Sets){ReadIntentEffects=true};
    public EquipmentBattlePlan(IEnumerable<EquipmentAttributeBinding> stats,IEnumerable<EquipmentSetAttribute> sets)
    {Stats=Array.AsReadOnly(stats.ToArray());Sets=Array.AsReadOnly(sets.ToArray());}
}

public sealed class EquipmentSetStatus
{
    public string Effect {get;}
    public int Current {get;}
    public int Maximum {get;}
    internal EquipmentSetStatus(string effect,int current,int maximum){Effect=effect;Current=current;Maximum=maximum;}
}

public sealed class EquippedBattleStats
{
    public CompanionOrigins AdditionalOrigins {get;}
    public int Health {get;}
    public int Armor {get;}
    public int Initiative {get;}
    public int IntentEnergy {get;}
    public IReadOnlyDictionary<string,int> OpeningStatuses {get;}
    public IReadOnlyList<string> AppliedSets {get;}
    internal EquippedBattleStats(CompanionOrigins origins,int health,int armor,int initiative,int energy,Dictionary<string,int> openings,IEnumerable<string> sets)
    {AdditionalOrigins=origins;Health=health;Armor=armor;Initiative=initiative;IntentEnergy=energy;
     OpeningStatuses=new System.Collections.ObjectModel.ReadOnlyDictionary<string,int>(openings);AppliedSets=Array.AsReadOnly(sets.ToArray());}
}
