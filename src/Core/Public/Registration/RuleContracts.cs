using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Registration;

/// <summary>Timing is fixed by the mechanism. A continuation can wait only at a resumable boundary.</summary>
public enum WindowTiming { BeforeConsume, AfterStage, AfterOperation, AtMoment }
public enum RuleConsumption { OnMatch, OnCommit, OnConfirmation }
public enum RuleReentry { DenySelfReentry, AllowLimitedReentry, OncePerRoot, OncePerFact }
public enum RuleMilestone { Submitted, Committed, Applied, Resolved, Settled, Choice, Moment }
public enum RuleProgress { Planned, Waiting, Running, Committed, Skipped, Rejected, Cancelled, NeedsReconciliation }
public enum RuleDecision { Continue, Cancel, Uncertain }

public sealed class BusinessWindow
{
    public string Id { get; }
    public WindowTiming Timing { get; }
    public bool CanDeferChildren { get; }
    public string Evidence { get; }
    public string ConflictPolicy { get; }
    internal BusinessWindow(string id,WindowTiming timing,bool defer,string evidence,string conflict)
    { Id=id;Timing=timing;CanDeferChildren=defer;Evidence=evidence;ConflictPolicy=conflict; }
}

/// <summary>Limit zero is unlimited. A named pool shares a limit inside this provider and fact scope.
/// WaitBefore defers this step only. OnConfirmation holds the reservation after its write commits.</summary>
public sealed class RulePolicy
{
    public int Limit { get; }
    public string? Pool { get; }
    public RuleConsumption Consume { get; }
    public RuleReentry Reentry { get; }
    public int ExtraEntries { get; }
    public RuleMilestone? WaitBefore { get; }
    public RuleMilestone? ConfirmAt { get; }
    public int Priority { get; }
    public RulePolicy(int limit=0,string? pool=null,RuleConsumption consume=RuleConsumption.OnCommit,
        RuleReentry reentry=RuleReentry.DenySelfReentry,int extraEntries=0,
        RuleMilestone? waitBefore=null,RuleMilestone? confirmAt=null,int priority=0)
    {
        Limit=limit;Pool=pool;Consume=consume;Reentry=reentry;ExtraEntries=extraEntries;
        WaitBefore=waitBefore;ConfirmAt=confirmAt;Priority=priority;
    }
}

/// <summary>Immutable identifiers only. The fact parent and the causal root can differ.</summary>
public sealed class RuleCause
{
    public OperationId Root { get; }
    public OperationId Parent { get; }
    public OperationId? CausedBy { get; }
    public string Point { get; }
    public string Activation { get; }
    public long Sequence { get; }
    public int Depth { get; }
    internal RuleCause(OperationId root,OperationId parent,OperationId? causedBy,string point,string activation,long sequence,int depth)
    {Root=root;Parent=parent;CausedBy=causedBy;Point=point;Activation=activation;Sequence=sequence;Depth=depth;}
}

public sealed class RuleExecution<T>
{
    public FactContext<T> Event { get; }
    public RuleCause Cause { get; }
    public IStagingContext Staging { get; }
    public string? DecisionValue { get; }
    internal RuleExecution(FactContext<T> fact,RuleCause cause,IStagingContext staging,string? value)
    {Event=fact;Cause=cause;Staging=staging;DecisionValue=value;}
}

public sealed class RuleStatus
{
    public RuleCause Cause { get; }
    public string Rule { get; }
    public RuleProgress Progress { get; }
    public RuleMilestone? WaitingFor { get; }
    public string? Ticket { get; }
    public Receipt? Submission { get; }
    public string Reason { get; }
    public int Consumed { get; }
    public int Reserved { get; }
    internal RuleStatus(RuleCause cause,string rule,RuleProgress progress,RuleMilestone? waiting,string? ticket,
        Receipt? submission,string reason,int consumed,int reserved)
    {Cause=cause;Rule=rule;Progress=progress;WaitingFor=waiting;Ticket=ticket;Submission=submission;
     Reason=reason;Consumed=consumed;Reserved=reserved;}
}

/// <summary>Match sees the immutable fact. CheckLive runs immediately before staging.
/// Only Execute receives write authority. After names step identities in the same window.</summary>
public sealed class BusinessRule<T>
{
    public HookDeclaration Declaration { get; }
    public AppendPoint<T> Point { get; }
    public RulePolicy Policy { get; }
    public IReadOnlyList<StepRef> After { get; }
    internal Func<FactContext<T>,bool>? Match { get; }
    internal Func<FactContext<T>,bool>? CheckLive { get; }
    internal Func<RuleExecution<T>,Result<Unit>> Execute { get; }
    internal string Parameters { get; }
    internal Func<FactContext<T>,Func<bool>,Action<RuleDecision,string?>,Result<Unit>>? Open {get;set;}
    public BusinessRule(HookDeclaration declaration,AppendPoint<T> point,Func<RuleExecution<T>,Result<Unit>> execute,
        RulePolicy? policy=null,Func<FactContext<T>,bool>? match=null,Func<FactContext<T>,bool>? checkLive=null,
        IEnumerable<StepRef>? after=null,string parameters="")
    {
        Declaration=declaration??throw new ArgumentNullException(nameof(declaration));
        Point=point??throw new ArgumentNullException(nameof(point));
        Execute=execute??throw new ArgumentNullException(nameof(execute));
        Policy=policy??new RulePolicy();Match=match;CheckLive=checkLive;Parameters=parameters??"";
        After=Array.AsReadOnly((after??Array.Empty<StepRef>()).ToArray());
    }
}

public interface IRuleApi
{
    IReadOnlyList<BusinessWindow> Windows { get; }
    Result<RegistrationHandle> Register<T>(BusinessRule<T> rule);
    Result<RegistrationHandle> Update<T>(RegistrationHandle handle,Revision expected,BusinessRule<T> rule);
    Result<Unit> Unregister(RegistrationHandle handle,Revision expected);
    /// <summary>Read-only changes for this module in this scope. Read returns current history.
    /// Dispose on the host thread. Closing the owner or scope removes the subscription.</summary>
    Result<IDisposable> Observe(ScopeRef scope,Action<RuleStatus> changed);
    Result<IReadOnlyList<RuleStatus>> Read(ScopeRef scope,OperationId? parent=null);
    /// <summary>Only the issuing module may answer a live one-shot ticket. Validate any selected object in Execute.</summary>
    Result<RuleStatus> Resume(ScopeRef scope,string ticket,RuleMilestone milestone,RuleDecision decision,string? value=null);
}
