using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Registration;
using Aura.Core.Api.GUI;

namespace Aura.Core.Api.Adventure.Modes
{
    public enum RouteNodeKind { Story, Encounter }
    public enum EncounterTarget { Actor, Selected, Opponents, Everyone }
    public enum EncounterEffectKind { AddBuff, Damage, Shield, TriggerStartRound, ShieldFromBuffTotal }

    /// <summary>A non-playable destination published in place of the hidden battle until the host admits it.</summary>
    public sealed class RouteSeal
    {
        public string Map { get; }
        public string Content { get; }
        public string Icon { get; }
        public RouteSeal(string map,string content,string icon){Map=map;Content=content;Icon=icon;}
    }

    /// <summary>A position is zero-based within one six-slot chapter of the Normal map.</summary>
    public sealed class FixedRouteNode
    {
        public int Chapter { get; }
        public int Position { get; }
        public RouteNodeKind Kind { get; }
        public string Map { get; }
        public string Content { get; }
        public string? MapArt { get; }
        public OpeningStory? BeforeDialogue { get; }
        public OpeningStory? AfterDialogue { get; }
        public RouteSeal? Seal { get; }
        public FixedRouteNode(int chapter,int position,RouteNodeKind kind,string map,string content,string? mapArt=null)
            :this(chapter,position,kind,map,content,mapArt,null,null,null){}
        [RegistrationConstructor]
        public FixedRouteNode(int chapter,int position,RouteNodeKind kind,string map,string content,string? mapArt,
            OpeningStory? beforeDialogue,OpeningStory? afterDialogue,RouteSeal? seal)
        {
            Chapter=chapter; Position=position; Kind=kind; Map=map; Content=content; MapArt=mapArt;
            BeforeDialogue=beforeDialogue; AfterDialogue=afterDialogue; Seal=seal;
        }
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
        public IReadOnlyList<GuiText> ChapterNames { get; }
        public ModeRoute(IEnumerable<FixedRouteNode> nodes,IEnumerable<ModeEncounter>? encounters=null)
            :this(nodes,encounters,null){}
        public ModeRoute(IEnumerable<FixedRouteNode> nodes,IEnumerable<ModeEncounter>? encounters,ModeFinale? finale)
            :this(nodes,encounters,finale,null){}
        [RegistrationConstructor]
        public ModeRoute(IEnumerable<FixedRouteNode> nodes,IEnumerable<ModeEncounter>? encounters,ModeFinale? finale,IEnumerable<GuiText>? chapterNames)
        {
            Nodes=Array.AsReadOnly(nodes.ToArray()); Encounters=Array.AsReadOnly((encounters??Array.Empty<ModeEncounter>()).ToArray());
            Finale=finale; ChapterNames=Array.AsReadOnly((chapterNames??Array.Empty<GuiText>()).ToArray());
        }
    }
}
