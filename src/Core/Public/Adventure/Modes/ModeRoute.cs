using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Adventure.Modes
{
    public enum RouteNodeKind { Story, Encounter }
    public enum EncounterTarget { Actor, Selected, Opponents, Everyone }
    public enum EncounterEffectKind { AddBuff, Damage, Shield, TriggerStartRound, ShieldFromBuffTotal }

    /// <summary>A position is zero-based within one six-slot chapter of the Normal map.</summary>
    public sealed class FixedRouteNode
    {
        public int Chapter { get; }
        public int Position { get; }
        public RouteNodeKind Kind { get; }
        public string Map { get; }
        public string Content { get; }
        public string? MapArt { get; }
        public FixedRouteNode(int chapter,int position,RouteNodeKind kind,string map,string content,string? mapArt=null)
        { Chapter=chapter; Position=position; Kind=kind; Map=map; Content=content; MapArt=mapArt; }
    }

    /// <summary>RequiredStartingBuff is read before any effects in the original native action.
    /// ShieldFromBuffTotal reads the target group's current stacks and grants the actor that percentage of its maximum HP per point of Amount.</summary>
    public sealed class EncounterEffect
    {
        public EncounterEffectKind Kind { get; }
        public EncounterTarget Target { get; }
        public int Amount { get; }
        public string? Buff { get; }
        public string? RequiredStartingBuff { get; }
        public EncounterEffect(EncounterEffectKind kind,EncounterTarget target,int amount=0,string? buff=null,string? requiredStartingBuff=null)
        { Kind=kind; Target=target; Amount=amount; Buff=buff; RequiredStartingBuff=requiredStartingBuff; }
    }

    public sealed class EncounterAction
    {
        public string Card { get; }
        public EncounterTarget Target { get; }
        public int Cooldown { get; }
        public int Priority { get; }
        public string DescriptionType { get; }
        public int DescriptionValue { get; }
        public IReadOnlyList<EncounterEffect> Effects { get; }
        public EncounterAction(string card,EncounterTarget target,int cooldown,int priority,string descriptionType,int descriptionValue,
            IEnumerable<EncounterEffect> effects)
        { Card=card; Target=target; Cooldown=cooldown; Priority=priority; DescriptionType=descriptionType;
          DescriptionValue=descriptionValue; Effects=Array.AsReadOnly(effects.ToArray()); }
    }

    public sealed class ModeEncounter
    {
        public string Enemy { get; }
        public string Trait { get; }
        public IReadOnlyList<EncounterEffect> StartRound { get; }
        public IReadOnlyList<EncounterAction> Actions { get; }
        public ModeEncounter(string enemy,string trait,IEnumerable<EncounterEffect> startRound,IEnumerable<EncounterAction> actions)
        { Enemy=enemy; Trait=trait; StartRound=Array.AsReadOnly(startRound.ToArray()); Actions=Array.AsReadOnly(actions.ToArray()); }
    }

    /// <summary>Fixed chapter positions and native enemy actions belong only to the mode that owns this route.</summary>
    public sealed class ModeRoute
    {
        public IReadOnlyList<FixedRouteNode> Nodes { get; }
        public IReadOnlyList<ModeEncounter> Encounters { get; }
        public ModeFinale? Finale { get; }
        public ModeRoute(IEnumerable<FixedRouteNode> nodes,IEnumerable<ModeEncounter>? encounters=null)
            :this(nodes,encounters,null){}
        [RegistrationConstructor]
        public ModeRoute(IEnumerable<FixedRouteNode> nodes,IEnumerable<ModeEncounter>? encounters,ModeFinale? finale)
        { Nodes=Array.AsReadOnly(nodes.ToArray()); Encounters=Array.AsReadOnly((encounters??Array.Empty<ModeEncounter>()).ToArray()); Finale=finale; }
    }
}
