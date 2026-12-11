using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

public enum FamiliarOpeningBenefit { Status, Shield, Healing, Draw, Generate, GenerateTagged, RandomEnemyStatus, RandomPersonal }

public enum FamiliarPersonalBenefit { Status, PercentHealing, Energy }

/// <summary>One entry from this player's departure snapshot, including the original published parameters.</summary>
public sealed class FamiliarRunEffect
{
    public string Blessing {get;}
    public int Index {get;}
    public string Kind {get;}
    public string Value {get;}
    public int Amount {get;}
    public IReadOnlyDictionary<string,string> Parameters {get;}
    internal FamiliarRunEffect(string blessing,int index,string kind,string value,int amount,Dictionary<string,string> parameters)
    {Blessing=blessing;Index=index;Kind=kind;Value=value;Amount=amount;Parameters=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(parameters);}
}

/// <summary>One equally likely original outcome. PercentHealing uses a percentage of the recipient's current maximum health.</summary>
public sealed class FamiliarOpeningOption
{
    public FamiliarPersonalBenefit Benefit {get;}
    public int Amount {get;}
    public string Definition {get;}
    public FamiliarOpeningOption(FamiliarPersonalBenefit benefit,int amount,string definition="")
    {Benefit=benefit;Amount=amount;Definition=definition;}
}

/// <summary>Binds a named effect from the provider's training catalogue to the original recipient's opening battle operation.</summary>
public sealed class FamiliarTraitBinding
{
    public string Plan {get;}
    public string EffectKind {get;}
    public string Version {get;}
    public FamiliarOpeningBenefit Benefit {get;}
    public IReadOnlyList<FamiliarOpeningOption> Options {get;}
    public FamiliarTraitBinding(string plan,string effectKind,string version,FamiliarOpeningBenefit benefit)
        :this(plan,effectKind,version,benefit,Array.Empty<FamiliarOpeningOption>()){}
    public FamiliarTraitBinding(string plan,string effectKind,string version,FamiliarOpeningBenefit benefit,IEnumerable<FamiliarOpeningOption> options)
    {Plan=plan;EffectKind=effectKind;Version=version;Benefit=benefit;Options=Array.AsReadOnly(options.ToArray());}
}

/// <summary>The registry document defines species, blessing pools and effects. Original identity and immutable content are part of registration equivalence.</summary>
public sealed class FamiliarTrainingPlan
{
    public string Id {get;}
    public string Version {get;}
    public string RegistryJson {get;}
    public int VictoryExperience {get;}
    public int FirstLevelExperience {get;}
    public int ExperienceIncrease {get;}
    public FamiliarTrainingPlan(string id,string version,string registryJson,int victoryExperience=3,int firstLevelExperience=20,int experienceIncrease=15)
    {Id=id;Version=version;RegistryJson=registryJson;VictoryExperience=victoryExperience;FirstLevelExperience=firstLevelExperience;ExperienceIncrease=experienceIncrease;}
}

public sealed class FamiliarBlessingOption
{
    public string Id {get;}
    public string Name {get;}
    public string Description {get;}
    public string Icon {get;}
    internal FamiliarBlessingOption(string id,string name,string description,string icon){Id=id;Name=name;Description=description;Icon=icon;}
}

public sealed class FamiliarGrowthChoice
{
    public string Id {get;}
    public int AtLevel {get;}
    public bool IsFinal {get;}
    public IReadOnlyList<FamiliarBlessingOption> Options {get;}
    internal FamiliarGrowthChoice(string id,int level,bool final,IEnumerable<FamiliarBlessingOption> options)
    {Id=id;AtLevel=level;IsFinal=final;Options=Array.AsReadOnly(options.ToArray());}
}

public sealed class TrainedFamiliar
{
    public string Partner {get;}
    public string Name {get;}
    public int Level {get;}
    public int Experience {get;}
    public int ExperienceNeeded {get;}
    public int Aptitude {get;}
    public int Rebirths {get;}
    public IReadOnlyList<FamiliarBlessingOption> Blessings {get;}
    public string? PendingUnavailable {get;internal set;}
    public FamiliarGrowthChoice? Pending {get;}
    internal TrainedFamiliar(string partner,string name,int level,int experience,int needed,int aptitude,int rebirths,IEnumerable<FamiliarBlessingOption> blessings,FamiliarGrowthChoice? pending)
    {Partner=partner;Name=name;Level=level;Experience=experience;ExperienceNeeded=needed;Aptitude=aptitude;Rebirths=rebirths;Blessings=Array.AsReadOnly(blessings.ToArray());Pending=pending;}
}

public sealed class FamiliarRosterSnapshot
{
    public Revision Revision {get;}
    public string Plan {get;}
    public IReadOnlyList<TrainedFamiliar> Members {get;}
    internal FamiliarRosterSnapshot(Revision revision,string plan,IEnumerable<TrainedFamiliar> members)
    {Revision=revision;Plan=plan;Members=Array.AsReadOnly(members.ToArray());}
}

/// <summary>Manages only the authenticated player's persistent roster. The adventure selection and traits are frozen for the original run.</summary>
/// <summary>Open the local management page with a previously displayed roster member selected.</summary>
public interface IFamiliarManagementApi
{
    Result<Unit> OpenManagement(ScopeRef scope,string plan,string partner);
}

public interface IFamiliarTrainingApi
{
    Result<Revision> RegisterHitBenefit(FamiliarHitRule rule);
    Result<Revision> UpdateHitBenefit(FamiliarHitRule rule,Revision expected);
    Result<Unit> WithdrawHitBenefit(string plan,string kind,Revision expected);
    Result<Revision> Register(FamiliarTrainingPlan plan);
    Result<Revision> Update(FamiliarTrainingPlan plan,Revision expected);
    Result<Unit> Withdraw(string localId,Revision expected);
    Result<IReadOnlyList<string>> ListPlans();
    Result<Unit> OpenManagement(ScopeRef scope,string plan);
    Result<Revision> RegisterOpeningBenefit(FamiliarTraitBinding binding);
    Result<Revision> UpdateOpeningBenefit(FamiliarTraitBinding binding,Revision expected);
    Result<Unit> WithdrawOpeningBenefit(string plan,string effectKind,Revision expected);
    Result<Revision> RegisterStatusReaction(FamiliarStatusReaction reaction);
    Result<Revision> UpdateStatusReaction(FamiliarStatusReaction reaction,Revision expected);
    Result<Unit> WithdrawStatusReaction(string plan,string effectKind,Revision expected);
    Result<Revision> RegisterRecovery(FamiliarRecoveryRule rule);
    Result<Revision> UpdateRecovery(FamiliarRecoveryRule rule,Revision expected);
    Result<Unit> WithdrawRecovery(string plan,string effectKind,Revision expected);
    Result<Revision> RegisterVictoryGold(FamiliarVictoryGoldRule rule);
    Result<Revision> UpdateVictoryGold(FamiliarVictoryGoldRule rule,Revision expected);
    Result<Unit> WithdrawVictoryGold(string plan,string effectKind,Revision expected);
    Result<FamiliarRosterSnapshot> GetOwnRoster(ScopeRef scope,string plan);
    Result<TrainedFamiliar> GetRunSnapshot(ScopeRef adventure,string plan);
    /// <summary>Returns the sum of one assigned effect in this original player's sealed departure, using its original catalogue.</summary>
    Result<int> GetRunEffectAmount(ScopeRef adventure,string plan,string effectKind);
    /// <summary>Reads the original local player's selected effects in the active adventure or its real battle. Unavailable proof returns a typed error.</summary>
    Result<IReadOnlyList<FamiliarRunEffect>> GetRunEffects(ScopeRef scope,string plan);
    Result<Unit> Rename(ScopeRef scope,string plan,string partner,string name,Revision expected,string intent);
    Result<Unit> ChooseBlessing(ScopeRef scope,string plan,string partner,string choiceId,string blessingId,Revision expected,string intent);
    Result<Unit> Rebirth(ScopeRef scope,string plan,string partner,Revision expected,string intent);
    Result<Unit> ImportOwnLegacy(ScopeRef scope,string plan,byte[] original,Revision expected,string intent);
}
