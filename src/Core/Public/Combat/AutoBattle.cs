#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat;

public enum AutoActionKind { PlayCard, UseSkill, EndTurn, Target, CardChoice, Confirm, Cancel, FinishSelection, FormChoice, Option }
public enum AutoTargetUse { Unspecified, Offence, Healing, Support, Ordered }
public enum AutoOutcome { Rejected, Settled, PartialEffect, EffectSkipped, Interrupted }

/// <summary>One actor's last attempt. A skipped effect on a paid play is still a successful play.</summary>
public sealed class AutoFeedback
{
    public string Candidate { get; }
    public string Definition { get; }
    public string Target { get; }
    public AutoOutcome Outcome { get; }
    public string Reason { get; }
    public AutoFeedback(AutoCandidate choice,string target,AutoOutcome outcome,string reason)
    {
        Candidate=choice.Id;Definition=choice.Definition;Target=target;Outcome=outcome;Reason=reason;
    }
}

/// <summary>A candidate is valid only for the decision which returned it. Cost is the current debit.</summary>
public sealed class AutoCandidate
{
    public string Id { get; }
    public AutoActionKind Kind { get; }
    public string Definition { get; }
    public int Cost { get; }
    public int Health { get; }
    public int Threat { get; }
    public AutoTargetUse TargetUse { get; }
    public bool Friendly { get; }
    public int MaximumHealth { get; }
    public bool LastEffectSkipped { get; }
    public AutoCandidate(string id,AutoActionKind kind,string definition,int cost=0,int health=0,int threat=0)
    {Id=id;Kind=kind;Definition=definition;Cost=cost;Health=health;Threat=threat;}
    public AutoCandidate(string id,AutoTargetUse use,bool friendly,int health,int maximumHealth)
        :this(id,AutoActionKind.Target,id,health:health)
    {TargetUse=use;Friendly=friendly;MaximumHealth=maximumHealth;}
    public AutoCandidate(string id,AutoActionKind kind,string definition,int cost,bool lastEffectSkipped)
        :this(id,kind,definition,cost)
    {LastEffectSkipped=lastEffectSkipped;}
}

/// <summary>Read-only data for one decision. No host objects or callbacks are exposed.</summary>
public sealed class AutoDecision
{
    public string Actor { get; }
    public int Energy { get; }
    public int Health { get; }
    public int Round { get; }
    public IReadOnlyList<AutoCandidate> Candidates { get; }
    public AutoFeedback? Previous { get; }
    public AutoDecision(string actor,int energy,int health,int round,IEnumerable<AutoCandidate> candidates,AutoFeedback? previous)
        :this(actor,energy,health,round,candidates){Previous=previous;}
    public AutoDecision(string actor,int energy,int health,int round,IEnumerable<AutoCandidate> candidates)
    {
        Actor=actor;Energy=energy;Health=health;Round=round;
        Candidates=Array.AsReadOnly(new List<AutoCandidate>(candidates).ToArray());
    }
}

/// <summary>Core executes the action and owns all legality checks. A strategy only returns a candidate ID.</summary>
public interface IAutoBattleApi
{
    Result<Unit> Register(string localId,Func<AutoDecision,string> choose);
    Result<Unit> Unregister(string localId);
    IReadOnlyList<string> Strategies { get; }
    string Selected { get; }
    /// <summary>Host selects a provider-qualified ID. Changes take effect on the next independent action.</summary>
    Result<Unit> Select(string strategy);
}
