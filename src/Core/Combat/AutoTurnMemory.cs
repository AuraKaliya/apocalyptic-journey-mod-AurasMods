#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat;

namespace Aura.Core.Combat;

// Records main effect steps, independent of payment and of other successful-use listeners.
internal struct AutoEffectResult
{
    private int steps,skipped;
    internal string? Reason {get;private set;}
    internal AutoOutcome Outcome=>skipped==0?AutoOutcome.Settled:
        skipped==steps?AutoOutcome.EffectSkipped:AutoOutcome.PartialEffect;
    internal void FinishStep(string? reason)
    {
        steps++;
        if(string.IsNullOrEmpty(reason))return;
        skipped++;Reason??=reason;
    }
}

/// <summary>Per acting unit and turn. Rejections are scoped to a position, never to an entire card type.</summary>
internal sealed class AutoTurnMemory
{
    private readonly HashSet<string> played=new(StringComparer.Ordinal);
    private readonly HashSet<(string candidate,string target)> rejected=new();
    private readonly Dictionary<string,string> ineffective=new(StringComparer.Ordinal);
    private string position="";
    internal AutoFeedback? Previous { get; private set; }

    internal void Reset()
    {
        played.Clear();rejected.Clear();ineffective.Clear();position="";Previous=null;
    }

    // The same position may be retried after a preflight rejection. Returning to an
    // already played position instead indicates a cycle.
    internal bool Observe(string current)
    {
        if(position!=current){rejected.Clear();position=current;}
        return !played.Contains(position);
    }
    internal bool Allows(string action,string target="")=>
        !rejected.Contains((action,""))&&!rejected.Contains((action,target));

    internal void Reject(AutoCandidate choice,string target,string reason)
    {
        Previous=new AutoFeedback(choice,target,AutoOutcome.Rejected,reason);
        rejected.Add((choice.Id,target));
    }
    internal bool Skipped(string definition,string condition)=>ineffective.TryGetValue(definition,out var old)&&old==condition;

    internal void Complete(AutoCandidate choice,string target,AutoOutcome outcome,string condition,string reason="")
    {
        Previous=new AutoFeedback(choice,target,outcome,reason);
        if(outcome==AutoOutcome.EffectSkipped)
        {
            // Allow another action in an otherwise unchanged position, never replay this instance.
            ineffective[choice.Definition]=condition;
            rejected.Add((choice.Id,""));
        }
        else
        {
            played.Add(position);
            ineffective.Remove(choice.Definition);
        }
    }
}
