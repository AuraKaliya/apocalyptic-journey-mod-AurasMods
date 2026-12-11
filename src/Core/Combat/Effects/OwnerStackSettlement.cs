using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Effects;

// Sent by the player who owns the real combat body. Null while its original order is outstanding.
internal sealed class OwnerStackReceipt
{
    internal readonly int Before,After,Amount;
    internal readonly string? Failure;
    internal OwnerStackReceipt(int before,int after,int amount)
    {Before=before;After=after;Amount=amount;}
    internal OwnerStackReceipt(string failure){Failure=failure;}
}

internal sealed partial class CombatEffectsService
{
    private sealed class WaitingStack
    {
        internal CombatCapture Capture=null!;
        internal Action<bool>? Return;
        internal long Deadline;
        internal bool LastStep;
    }
    private readonly Dictionary<(ScopeRef Scope,OperationId Op,StepId Step),WaitingStack> waitingStacks=new();
    private readonly Dictionary<(ScopeRef Scope,OperationId Op),bool> nativeReturns=new();
    private readonly Dictionary<(ScopeRef Scope,OperationId Op,StepId Step),WaitingStack> lateStacks=new();
    internal Func<long> StackClock=Stopwatch.GetTimestamp;

    private void WaitForOwner(CombatCapture capture,Action<bool>? continuation,bool lastStep=false)
    {
        var fact=capture.Result;
        var key=(fact.Target.Battle,fact.Operation,fact.Step);
        if(waitingStacks.TryAdd(key,new WaitingStack{Capture=capture,Return=continuation,LastStep=lastStep,Deadline=StackClock()+30*Stopwatch.Frequency}))
            ReadOwnerStack(key,waitingStacks[key]);
    }
    private void ReadOwnerStack((ScopeRef Scope,OperationId Op,StepId Step) key,WaitingStack work)
    {
        var cap=work.Capture;
        OwnerStackReceipt? receipt;
        try{receipt=cap.OwnerStack!();}
        catch(Exception e){receipt=new OwnerStackReceipt(e.GetBaseException().Message);}
        if(receipt==null)
        {
            if(StackClock()<work.Deadline)return;
            lateStacks[key]=work;
            work.Deadline=StackClock()+Stopwatch.Frequency;
            receipt=new OwnerStackReceipt("Original owner did not confirm this step within 30 seconds.");
        }
        if(!waitingStacks.Remove(key))return;
        if(!scopes.IsLive(key.Scope))return;
        var actual=host.Units().FirstOrDefault(u=>ReferenceEquals(u.Identity,cap.Before.Identity));
        if(actual==null)receipt=new OwnerStackReceipt("Original owner body retired.");
        cap.StackReceipt=receipt;cap.Failed=receipt.Failure!=null;
        if(!cap.Failed)
        {
            cap.LastBuffLevel=cap.Result.BuffBefore=receipt.Before;
            cap.Result.Applied=receipt.Amount;
            var body=actual!;
            var buffs=new Dictionary<string,int>(body.Buffs,StringComparer.Ordinal){[cap.Result.ActualType]=receipt.After};
            actual=new CombatHostUnit(body.Identity,body.Id,body.Name,body.Owner,body.Team,body.Hp,body.Max,body.Shield,body.Dead,buffs);
        }
        cap.Result.Evidence=receipt.Failure??"Authenticated original owner stack write and cycle callback";
        Record(cap,actual??cap.Before);
        var finish=work.Return;
        work.Return=null;
        finish?.Invoke(!cap.Failed);
        if(nativeReturns.TryGetValue((key.Scope,key.Op),out bool complete))
        {
            nativeReturns.Remove((key.Scope,key.Op));
            NativeComplete(key.Scope,key.Op,complete&&!cap.Failed);
        }
    }
    internal void NativeOwnerStack(CombatCapture capture)=>WaitForOwner(capture,null);
    private void PollOwnerStacks()
    {
        if(waitingStacks.Count==0&&lateStacks.Count==0)return;
        foreach(var entry in waitingStacks.ToArray())
            if(waitingStacks.ContainsKey(entry.Key))ReadOwnerStack(entry.Key,entry.Value);
        if(lateStacks.Count==0)return;
        long now=StackClock();
        foreach(var entry in lateStacks.ToArray())
        {
            var work=entry.Value;
            if(now<work.Deadline)continue;
            work.Deadline=now+Stopwatch.Frequency;
            OwnerStackReceipt? reply;
            try{reply=work.Capture.OwnerStack!();}catch{continue;}
            if(reply==null)continue;
            lateStacks.Remove(entry.Key);
            if(reply.Failure!=null||!battles.TryGetValue(entry.Key.Scope,out var state)||
                !state.Results.TryGetValue(entry.Key.Op,out var segments))continue;
            var original=work.Capture.Result;
            var verified=original.ConfirmOwnerStack(reply.Before,reply.After,reply.Amount);
            int i=segments.IndexOf(original),j=state.Timeline.IndexOf(original);
            if(i<0||j<0)continue;
            // Reconcile the original receipt only. The native effect, its continuation and published hooks already returned.
            segments[i]=verified;state.Timeline[j]=verified;state.Revision++;
            if(actionResults.TryGetValue(entry.Key.Op,out var action))
            {
                var rows=action.Segments.Select(s=>ReferenceEquals(s,original)?verified:s).ToArray();
                actionResults[entry.Key.Op]=new CombatActionReceipt(entry.Key.Op,rows,work.LastStep&&rows.All(s=>s.Outcome!=CombatOutcome.Uncertain));
            }
            Diag.For(log,"combat.owner-grant-reconciled")?.Write(("operation",entry.Key.Op),("step",entry.Key.Step));
        }
    }
    private void ReleaseOwnerStacks(ScopeRef scope)
    {
        foreach(var key in waitingStacks.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())waitingStacks.Remove(key);
        foreach(var key in lateStacks.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())lateStacks.Remove(key);
        foreach(var key in nativeReturns.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())nativeReturns.Remove(key);
    }
}
