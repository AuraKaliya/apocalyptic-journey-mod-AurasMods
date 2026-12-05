using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>The holder's settled specimen and its ability choices at this collection revision.</summary>
public sealed class CompanionTrainingView
{
    public string Individual {get;}
    public Revision Revision {get;}
    public string Species {get;}
    public string Profile {get;}
    public string Element {get;}
    public string Passive {get;}
    public int Speed {get;}
    public int Level {get;}
    public string DisplayName {get;}
    public string ElementAssignment {get;}
    public IReadOnlyList<CompanionAbilityDescription> Abilities {get;}
    public IReadOnlyList<string> AvailableElements {get;}
    public IReadOnlyList<string> EquippedIntents {get;}
    public IReadOnlyList<string> LearnedIntents {get;}
    public IReadOnlyList<string> LearnedPassives {get;}
    public IReadOnlyList<CompanionAbilityNode> UnlockPlan {get;}
    public IReadOnlyList<string> NewAbilities {get;}
    internal CompanionTrainingView(string individual,long revision,string species,string profile,string displayName,int level,string element,string assignment,string passive,int speed,
        IEnumerable<CompanionAbilityDescription> abilities,IEnumerable<string> elements,
        IEnumerable<string> equipped,IEnumerable<string> actions,IEnumerable<string> passives,IEnumerable<CompanionAbilityNode> plan,IEnumerable<string> unseen)
    {
        Individual=individual;Revision=new Revision(revision);Species=species;Profile=profile;DisplayName=displayName;Level=level;
        Element=element;ElementAssignment=assignment;Passive=passive;Speed=speed;Abilities=Array.AsReadOnly(abilities.ToArray());
        AvailableElements=Array.AsReadOnly(elements.OrderBy(i=>i,StringComparer.Ordinal).ToArray());
        EquippedIntents=Array.AsReadOnly(equipped.ToArray());LearnedIntents=Array.AsReadOnly(actions.ToArray());LearnedPassives=Array.AsReadOnly(passives.ToArray());
        UnlockPlan=Array.AsReadOnly(plan.ToArray());NewAbilities=Array.AsReadOnly(unseen.ToArray());
    }
}
public sealed class CompanionAbilityDescription
{
    public string Id {get;}
    public string Name {get;}
    public string Description {get;}
    public int Cost {get;}
    public int Cooldown {get;}
    public bool Available {get;}
    internal CompanionAbilityDescription(string id,string name,string description,int cost,int cooldown,bool available)
    {Id=id;Name=name;Description=description;Cost=cost;Cooldown=cooldown;Available=available;}
}
public sealed class CompanionAbilityNode
{
    public int Stage {get;}
    public int RequiredLevel {get;}
    public bool IsPassive {get;}
    public string Ability {get;}
    public bool Unlocked {get;}
    internal CompanionAbilityNode(int stage,int level,bool passive,string ability,bool unlocked)
    {Stage=stage;RequiredLevel=level;IsPassive=passive;Ability=ability;Unlocked=unlocked;}
}
