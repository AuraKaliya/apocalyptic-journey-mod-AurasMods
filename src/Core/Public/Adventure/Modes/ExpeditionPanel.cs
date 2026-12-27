using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Adventure.Modes;

/// <summary>Optional capability of the opening service for a provider's own repeating map.</summary>
public interface IExpeditionPanelRegistry
{
    Result<Unit> RegisterExpeditionPanel(string localMode,IExpeditionPanel panel);
}

public interface IExpeditionPanel
{
    ViewComponent RenderMap(ExpeditionPanelState state);
    ViewComponent Render(ExpeditionPanelState state);
    ExpeditionPanelChange Input(ViewAction action);
    void Reset();
}

public enum ExpeditionPage { Map, Opening, Shock, Milestone, Waiting, Departure }
public enum ExpeditionPanelCommand { Redraw, Collapse, Pick, Refresh, Confirm, Skip, Depart }

public sealed class ExpeditionPanelChange
{
    public ExpeditionPanelCommand Command {get;}
    public int Slot {get;}
    public string Target {get;}
    public ExpeditionPanelChange(ExpeditionPanelCommand command,int slot=0,string target="")
    {Command=command;Slot=slot;Target=target;}
}

public sealed class ExpeditionPanelState
{
    public ExpeditionPage Page {get;internal set;}
    public string Decision {get;internal set;}="";
    public int Floor {get;internal set;}
    public int SourceFloor {get;internal set;}
    public int Nodes {get;internal set;}
    public bool Endless {get;internal set;}
    public bool Victory {get;internal set;}
    public bool Host {get;internal set;}
    public int Ready {get;internal set;}
    public int Total {get;internal set;}
    public int Required {get;internal set;}
    public int Pressure {get;internal set;}
    public int Evolution {get;internal set;}
    public int NextPressure {get;internal set;}
    public int NextEvolution {get;internal set;}
    public int Passive {get;internal set;}
    public bool CanAct {get;internal set;}
    public bool CanSkip {get;internal set;}
    public string Notice {get;internal set;}="";
    public IReadOnlyList<ExpeditionPanelSlot> Slots {get;internal set;}=Array.Empty<ExpeditionPanelSlot>();
    public IReadOnlyList<ExpeditionTarget> Targets {get;internal set;}=Array.Empty<ExpeditionTarget>();
    internal ExpeditionPanelState(){}
}

public sealed class ExpeditionPanelSlot
{
    public string Option {get;}
    public bool Selected {get;}
    public bool Available {get;}
    public bool Refreshed {get;}
    public bool CanRefresh {get;}
    public bool Missing {get;}
    public bool Full {get;}
    internal ExpeditionPanelSlot(string option,bool selected,bool available,bool used,bool refresh,bool missing,bool full)
    {Option=option;Selected=selected;Available=available;Refreshed=used;CanRefresh=refresh;Missing=missing;Full=full;}
}

/// <summary>Instance is an opaque choice key. Only the local beneficiary receives these rows.</summary>
public sealed class ExpeditionTarget
{
    public OpeningCandidate Item {get;}
    public string Instance {get;}
    public int Position {get;}
    public string Cost {get;}
    public string Tags {get;}
    public string Enchantment {get;}
    internal ExpeditionTarget(OpeningCandidate item,string instance,int position,string cost,string tags,string enchantment)
    {Item=item;Instance=instance;Position=position;Cost=cost;Tags=tags;Enchantment=enchantment;}
}
