using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Registration;

// Only synchronous calls inherit the stack. A delayed native operation must explicitly capture its link.
// No write handle, Unity object or module delegate travels in a link.
internal sealed class RuleLink
{
    internal sealed class Chain
    {
        internal readonly OperationId Root;
        internal readonly HashSet<string> Once=new(StringComparer.Ordinal);
        internal int Steps;
        internal Chain(OperationId root){Root=root;}
    }
    [ThreadStatic] private static RuleLink? current;
    internal static RuleLink? Current=>current;
    internal readonly Chain Tree;
    internal readonly RuleLink? Parent;
    internal readonly string Rule;
    internal OperationId Operation;
    internal readonly int Depth;
    internal RuleLink(OperationId operation,RuleLink? parent,string rule="")
    {
        Tree=parent?.Tree??new Chain(operation);Parent=parent;Rule=rule;Operation=operation;
        Depth=(parent?.Depth??0)+(rule.Length==0?0:1);
    }
    internal IDisposable Enter()=>new Restore(this);
    private sealed class Restore : IDisposable
    {
        private readonly RuleLink? previous=current;
        internal Restore(RuleLink value){current=value;}
        public void Dispose(){current=previous;}
    }
}

// The existing transaction coordinator remains the sole writer. Only a waiting branch keeps its continuation.
internal sealed class RuleSchedule
{
    internal const int MaxDepth=32, MaxSteps=4096, MaxWaiting=256;
    internal sealed class Counter
    {
        internal int Limit,Used,Held;
    }
    internal sealed class Activation
    {
        internal readonly SessionAccess Owner;
        internal readonly ScopeRef Scope;
        internal readonly RuleCause Cause;
        internal readonly RuleLink Link;
        internal readonly RulePolicy Policy;
        internal readonly string Rule;
        internal Counter? Count;
        internal bool Reserved,Automatic;
        internal int EvidenceSources;
        internal RuleProgress Status=RuleProgress.Planned;
        internal string Reason="";
        internal Receipt? Receipt;
        internal RuleMilestone? Moment;
        internal string? Ticket;
        internal RuleDecision? EarlyResult;
        internal Action<RuleDecision,string?>? Continue;
        internal Activation(SessionAccess owner,ScopeRef scope,RuleCause cause,RuleLink link,string rule,RulePolicy policy)
        {Owner=owner;Scope=scope;Cause=cause;Link=link;Rule=rule;Policy=policy;}
        internal RuleStatus View()=>new(Cause,Rule,Status,Moment,Ticket,Receipt,Reason,Count?.Used??0,Count?.Held??0);
        internal void Finish(RuleProgress status,string reason="")
        {
            Status=status;Reason=reason;Continue=null;Moment=null;Ticket=null;
            if(Reserved && status!=RuleProgress.NeedsReconciliation)
            {
                Count!.Held--;Reserved=false;
                if(status==RuleProgress.Committed)Count.Used++;
            }
        }
    }
    private sealed class Ledger
    {
        internal readonly Dictionary<string,Counter> Pools=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,Activation> Acts=new(StringComparer.Ordinal);
        internal bool Closing;
    }
    private readonly Dictionary<ScopeRef,Ledger> ledgers=new();
    private readonly Dictionary<string,Activation> tickets=new(StringComparer.Ordinal);
    private long sequence;

    private sealed class Listener : IDisposable
    {
        internal SessionAccess Owner=null!;
        internal ScopeRef Scope;
        internal Action<RuleStatus>? Changed;
        internal List<Listener>? List;
        public void Dispose(){List?.Remove(this);List=null;Changed=null;}
    }
    private readonly List<Listener> listeners=new();
    internal Result<IDisposable> Observe(SessionAccess owner,ScopeRef scope,Action<RuleStatus> changed)
    {
        var ok=owner.CheckWrite(scope);
        if(!ok.IsSuccess)return Result<IDisposable>.Failure(ok.Error);
        if(changed==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"缺少规则观察者。");
        var item=new Listener{Owner=owner,Scope=scope,Changed=changed,List=listeners};
        listeners.Add(item);
        return Result<IDisposable>.Success(item);
    }
    internal void Publish(Activation a)
    {
        if(listeners.Count==0)return;
        var view=a.View();
        foreach(var item in listeners.ToArray())
        {
            if(item.Owner!=a.Owner || !item.Scope.Equals(a.Scope) || !a.Owner.CheckRead(a.Scope).IsSuccess)continue;
            try{using var restricted=ExecutionGuard.Restrict(a.Owner);item.Changed?.Invoke(view);}
            catch(Exception error){a.Owner.ReportCallback("rule.observe",error);}
        }
    }

    internal bool PoolConflict(ProviderId provider,string pool,int limit,ScopeRef scope,Func<ScopeRef,ScopeRef,bool> contains)
    {
        string id="pool/"+RegistrationData.StepKey(provider,pool);
        return ledgers.Any(pair=>contains(scope,pair.Key) && pair.Value.Pools.TryGetValue(id,out var counter) && counter.Limit!=limit);
    }

    internal Activation Start(SessionAccess owner,ScopeRef scope,OperationId parent,string point,string id,
        string registration,RulePolicy policy,RuleLink root,out bool fresh)
    {
        if(!ledgers.TryGetValue(scope,out var ledger))ledgers.Add(scope,ledger=new Ledger());
        var key=RegistrationData.Freeze(new[]{parent.Value,point,id});
        if(ledger.Acts.TryGetValue(key,out var previous)){fresh=false;return previous;}
        fresh=true;
        var link=new RuleLink(parent,root,registration);
        var cause=new RuleCause(root.Tree.Root,parent,root.Parent?.Operation,point,key,++sequence,link.Depth);
        var a=new Activation(owner,scope,cause,link,id,policy);
        ledger.Acts.Add(key,a);
        int ancestors=0;
        for(var p=root;p!=null;p=p.Parent)if(p.Rule==registration)ancestors++;
        if(ledger.Closing || link.Depth>MaxDepth || ++link.Tree.Steps>MaxSteps)
            a.Finish(RuleProgress.Rejected,"作用域关闭或因果链超出执行预算。");
        else if(policy.Reentry==RuleReentry.OncePerRoot && !link.Tree.Once.Add(registration) ||
                policy.Reentry==RuleReentry.DenySelfReentry && ancestors!=0 ||
                policy.Reentry==RuleReentry.AllowLimitedReentry && ancestors>policy.ExtraEntries)
            a.Finish(RuleProgress.Skipped,"达到该规则的重入限制。");
        else if(policy.Limit>0)
        {
            var pool=policy.Pool==null?"instance/"+registration:"pool/"+RegistrationData.StepKey(owner.Provider,policy.Pool);
            if(!ledger.Pools.TryGetValue(pool,out var counter))
                ledger.Pools.Add(pool,counter=new Counter{Limit=policy.Limit});
            a.Count=counter;
            if(policy.Pool!=null && counter.Limit!=policy.Limit)a.Finish(RuleProgress.Rejected,"共享次数上限冲突。");
            else if(counter.Used+counter.Held>=policy.Limit)a.Finish(RuleProgress.Skipped,"次数已耗尽或正在使用。");
            else if(policy.Consume==RuleConsumption.OnMatch)counter.Used++;
            else {counter.Held++;a.Reserved=true;}
        }
        return a;
    }

    // The native result can arrive inside Commit, before the child receipt is returned.
    private readonly Dictionary<(ScopeRef,OperationId),Activation> confirming=new();
    internal void Track(Activation a,OperationId operation)
    {
        if(a.Policy.ConfirmAt.HasValue)confirming[(a.Scope,operation)]=a;
    }
    // A confirmation belongs to one native action in the staged operation. Reject ambiguity before any writes.
    internal void Supplies(IStagingContext stage,bool settles)
    {
        if(confirming.TryGetValue((stage.Scope,stage.Operation),out var a) &&
            (a.Policy.ConfirmAt is RuleMilestone.Applied or RuleMilestone.Resolved ||
             settles && a.Policy.ConfirmAt==RuleMilestone.Settled))a.EvidenceSources++;
    }
    internal static Result<Unit> Validate(Activation a,Result<Unit> staged)
    {
        if(staged!=null && staged.IsSuccess && a.Policy.ConfirmAt is (RuleMilestone.Applied or RuleMilestone.Resolved or RuleMilestone.Settled)
            && a.EvidenceSources!=1)
            return Result<Unit>.Failure(CoreErrorCode.UnsupportedBoundary,"当前确认时点需要且只允许一个可提供对应证据的动作。");
        return staged??Result<Unit>.Failure(CoreErrorCode.InvalidInput,"规则没有返回暂存结果。");
    }
    internal void Forget(Activation a)
    {
        var key=(a.Scope,a.Link.Operation);
        if(confirming.TryGetValue(key,out var tracked) && ReferenceEquals(tracked,a))confirming.Remove(key);
    }
    internal void Open(Activation a,Func<Func<bool>,Action<RuleDecision,string?>,Result<Unit>> open)
    {
        a.Automatic=true;
        string? ticket=a.Ticket;
        bool Live()=>ticket!=null && a.Ticket==ticket && a.Owner.IsActive;
        void Complete(RuleDecision decision,string? value){if(Live())Answer(a,decision,value);}
        try
        {
            var result=open(Live,Complete);
            if(!result.IsSuccess && Live()){a.Reason=result.Error.Message;Complete(RuleDecision.Cancel,null);}
        }
        catch(Exception error){if(Live()){a.Reason=error.GetBaseException().Message;Complete(RuleDecision.Cancel,null);}}
    }
    internal void Report(ScopeRef scope,OperationId operation,RuleMilestone moment,RuleDecision decision)
    {
        if(!confirming.TryGetValue((scope,operation),out var a)||a.Policy.ConfirmAt!=moment)return;
        if(a.Ticket!=null)Answer(a,decision,null);
        else a.EarlyResult??=decision;
    }

    internal bool Wait(Activation a,RuleMilestone moment,Action<RuleDecision,string?> next)
    {
        if(a.Receipt!=null && a.EarlyResult.HasValue){next(a.EarlyResult.Value,null);return true;}
        if(tickets.Count>=MaxWaiting || !a.Owner.CheckRead(a.Scope).IsSuccess ||
            !ledgers.TryGetValue(a.Scope,out var ledger) || ledger.Closing)
        {
            a.Finish(a.Receipt==null?RuleProgress.Cancelled:RuleProgress.NeedsReconciliation,"等待容量耗尽或作用域已关闭。");
            return false;
        }
        a.Ticket=Guid.NewGuid().ToString("N");a.Moment=moment;a.Status=RuleProgress.Waiting;
        a.Continue=next;tickets.Add(a.Ticket,a);Publish(a);return true;
    }

    internal Result<IReadOnlyList<RuleStatus>> Read(SessionAccess owner,ScopeRef scope,OperationId? parent)
    {
        var ok=owner.CheckRead(scope);
        if(!ok.IsSuccess)return Result<IReadOnlyList<RuleStatus>>.Failure(ok.Error);
        var rows=ledgers.TryGetValue(scope,out var ledger)
            ?ledger.Acts.Values.Where(a=>a.Owner==owner && (!parent.HasValue || parent.Value.Equals(a.Cause.Parent)))
                .OrderBy(a=>a.Cause.Sequence).Select(a=>a.View()).ToArray():Array.Empty<RuleStatus>();
        return Result<IReadOnlyList<RuleStatus>>.Success(rows);
    }

    internal Result<RuleStatus> Resume(SessionAccess owner,ScopeRef scope,string ticket,RuleMilestone milestone,
        RuleDecision decision,string? value)
    {
        var ok=owner.CheckWrite(scope);
        if(!ok.IsSuccess)return Result<RuleStatus>.Failure(ok.Error);
        if(!Enum.IsDefined(typeof(RuleDecision),decision)||string.IsNullOrEmpty(ticket)||
            !tickets.TryGetValue(ticket,out var a)||a.Owner!=owner||!a.Scope.Equals(scope)||a.Moment!=milestone)
            return Result<RuleStatus>.Failure(CoreErrorCode.SourceUnavailable,"当前模块没有匹配的有效等待。");
        if(a.Automatic || milestone is not (RuleMilestone.Choice or RuleMilestone.Moment))
            return Result<RuleStatus>.Failure(CoreErrorCode.NotAuthorized,"实际入手、支付与结算以及受管选择只能由所属业务确认。");
        Answer(a,decision,value);
        return Result<RuleStatus>.Success(a.View());
    }

    private void Answer(Activation a,RuleDecision decision,string? value)
    {
        if(a.Ticket==null || !tickets.Remove(a.Ticket))return;
        var resume=a.Continue!;
        a.Ticket=null;a.Moment=null;a.Continue=null;a.Automatic=false;
        using(a.Link.Enter())resume(decision,value);
    }
    internal void Release(SessionAccess owner)
    {
        foreach(var item in listeners.Where(l=>l.Owner==owner).ToArray())item.Dispose();
        foreach(var a in tickets.Values.Where(a=>a.Owner==owner).ToArray())
            Answer(a,a.Receipt==null?RuleDecision.Cancel:RuleDecision.Uncertain,null);
        foreach(var ledger in ledgers.Values)
            foreach(var key in ledger.Acts.Where(p=>p.Value.Owner==owner).Select(p=>p.Key).ToArray())
                ledger.Acts.Remove(key);
    }
    internal void Close(ScopeRef scope)
    {
        foreach(var item in listeners.Where(l=>l.Scope.Equals(scope)).ToArray())item.Dispose();
        if(!ledgers.TryGetValue(scope,out var ledger))return;
        ledger.Closing=true;
        foreach(var a in tickets.Values.Where(a=>a.Scope.Equals(scope)).ToArray())
            Answer(a,a.Receipt==null?RuleDecision.Cancel:RuleDecision.Uncertain,null);
        foreach(var key in confirming.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())confirming.Remove(key);
        ledgers.Remove(scope);
    }
}
