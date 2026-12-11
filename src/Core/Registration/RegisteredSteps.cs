using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Registration
{
    internal sealed partial class RegistrationFrame
    {
        private readonly Dictionary<string, Result<IReadOnlyList<Receipt>>> completedFacts =
            new Dictionary<string, Result<IReadOnlyList<Receipt>>>(StringComparer.Ordinal);
        private readonly HashSet<string> dispatching = new HashSet<string>(StringComparer.Ordinal);

        internal Result<IReadOnlyList<Receipt>> Append<TFact>(AppendPoint<TFact> point, Func<TFact> fact,
            Receipt committedParent, RunRegisteredStep run)
        {
            if (fact == null || run == null || committedParent == null || !committedParent.Operation.Equals(Operation) ||
                committedParent.Status != OperationStatus.Committed)
                return Result<IReadOnlyList<Receipt>>.Failure(CoreErrorCode.InvalidInput, "AppendStep requires this operation's committed fact.");
            var pointError = registry.CheckPoint(point);
            if (pointError != null) return Result<IReadOnlyList<Receipt>>.Failure(pointError);
            if (completedFacts.TryGetValue(point.Id, out var previous)) return previous;
            if (!dispatching.Add(point.Id))
                return Result<IReadOnlyList<Receipt>>.Failure(CoreErrorCode.Conflict, "The same parent fact is already dispatching.");
            try
            {
                // Freeze the entire plan, including payloads and handlers, before executing
                // its first child. Then route each stable identity through the durable coordinator.
                CoreError? unavailable=null;
                var selected = Ordered(point,error=>unavailable??=error);
                if (!selected.IsSuccess) return Result<IReadOnlyList<Receipt>>.Failure(selected.Error);
                var planned = Plan(point, fact, selected.Value,out var failure);
                Diag.For(registry.Diagnostics,"hook.append")?.Write(("operation",Operation),("point",point.Id),
                    ("count",planned.Length),("revision",Revision));
                var result = ExecuteSteps(point.Id,planned,run,failure??unavailable);
                completedFacts[point.Id] = result;
                return result;
            }
            finally { dispatching.Remove(point.Id); }
        }

        private FrozenStep[] Plan<TFact>(AppendPoint<TFact> point,Func<TFact> fact,RegistrationEntry[] selected,out CoreError? failure)
        {
            var steps=new Dictionary<string,FrozenStep>(StringComparer.Ordinal);
            var invalid=new HashSet<string>(StringComparer.Ordinal);
            CoreError? first=null;
            foreach(var entry in selected)
            {
                try
                {
                    using var restricted=new CallbackScope(this,entry.Owner);
                    var append=(Func<FactContext<TFact>,Result<StepPlan>>)entry.Callback!;
                    var plan=append(new FactContext<TFact>(fact(),Source,Scope,Operation,Revision));
                    if(plan==null || !plan.IsSuccess || plan.Value==null)
                    {
                        first??=plan!=null&&!plan.IsSuccess?plan.Error:new CoreError(CoreErrorCode.InvalidInput,"Missing plan.");
                        continue;
                    }
                    foreach(var step in plan.Value.Steps)
                    {
                        var bound=BindStep(entry,point.Id,step);
                        if(!bound.IsSuccess)
                        {
                            first??=bound.Error;
                            if(step!=null && RegistrationData.IsName(step.LocalId))
                                invalid.Add(RegistrationData.StepKey(entry.Owner.Provider,step.LocalId));
                            continue;
                        }
                        var item=bound.Value;
                        if(steps.TryGetValue(item.Order.Id,out var prior))
                        {
                            if(!ReferenceEquals(prior.Handler,item.Handler)||prior.Payload!=item.Payload)
                            {
                                invalid.Add(item.Order.Id);
                                first??=new CoreError(CoreErrorCode.Conflict,"Different declarations for child step "+item.Order.Id);
                            }
                        }
                        else steps.Add(item.Order.Id,item);
                    }
                }
                catch(Exception ex){first??=InvalidCallback<FrozenStep[]>(entry,ex.GetBaseException().Message).Error;}
            }
            // Discard only the invalid branch. Nothing runs until dependencies and all payloads are frozen.
            while(true)
            {
                foreach(var id in invalid)steps.Remove(id);
                invalid.Clear();
                foreach(var item in steps.Values)
                    if(item.Order.After.Any(id=>!steps.ContainsKey(id)))
                    {
                        invalid.Add(item.Order.Id);
                        first??=new CoreError(CoreErrorCode.SourceUnavailable,"Missing prerequisite for "+item.Order.Id);
                    }
                if(invalid.Count!=0)continue;
                var order=RegistrationOrder.Sort(steps.Values.Select(s=>s.Order),true,
                    id=>steps[id].Inline?.Policy?.Priority??0);
                if(order.IsSuccess)
                {
                    failure=first;
                    return order.Value.Select(id=>steps[id]).ToArray();
                }
                first??=order.Error;
                foreach(var id in order.Error.RelatedIds.Where(steps.ContainsKey))invalid.Add(id);
                if(invalid.Count==0){failure=first;return Array.Empty<FrozenStep>();}
            }
        }

        private Result<FrozenStep> BindStep(RegistrationEntry contributor, string point, PlannedStep step)
        {
            if (step == null || !RegistrationData.IsName(step.LocalId) || !RegistrationData.IsName(step.Handler.LocalId) ||
                !RegistrationData.IsName(step.Handler.SemanticVersion) ||
                step.After.Any(d => !RegistrationData.IsName(d.Provider.Value) || !RegistrationData.IsName(d.LocalId)))
                return InvalidCallback<FrozenStep>(contributor, "Missing or invalid step, handler or dependency identity.");
            var provider = contributor.Owner.Provider;
            if(step.Inline!=null)
            {
                var stepId=RegistrationData.StepKey(provider,step.LocalId);
                var edges=new OrderNode(stepId,step.After.Select(d=>RegistrationData.StepKey(d.Provider,d.LocalId)));
                var payloadText=RegistrationData.Freeze(new{Version=contributor.Spec.SemanticVersion,Policy=step.Arguments});
                return Result<FrozenStep>.Success(new FrozenStep(edges,point+"/"+stepId,entries[contributor.Order.Id],"",payloadText){Inline=step,Issuer=contributor});
            }
            string handlerKey = RegistrationData.Key(provider, RegistrationKind.Handler, step.Handler.LocalId,
                step.Handler.Scope ?? contributor.Handle.Scope);
            if (!entries.TryGetValue(handlerKey, out var group))
                return Result<FrozenStep>.Failure(CoreErrorCode.SourceUnavailable, "Missing the contributing provider's handler: " + handlerKey);
            var available = group.Select(Scope);
            if (!available.IsSuccess) return Result<FrozenStep>.Failure(available.Error);
            var handler = available.Value;
            if (!string.Equals(handler.Spec.SemanticVersion, step.Handler.SemanticVersion, StringComparison.Ordinal))
                return Result<FrozenStep>.Failure(CoreErrorCode.UnsupportedVersion, "Handler version changed: " + handlerKey);
            if (handler.PayloadType != step.ArgumentType || (step.Arguments == null && handler.PayloadType.IsValueType &&
                Nullable.GetUnderlyingType(handler.PayloadType) == null))
                return Result<FrozenStep>.Failure(CoreErrorCode.InvalidInput, "Incompatible child arguments for " + handlerKey);
            string id = RegistrationData.StepKey(provider, step.LocalId);
            var order = new OrderNode(id, step.After.Select(d => RegistrationData.StepKey(d.Provider, d.LocalId)));
            string args = RegistrationData.Freeze(step.Arguments);
            // Validate that this handler's actual payload type can be reconstructed before
            // committing any siblings. Execution receives a separate detached instance.
            RegistrationData.Thaw(args, handler.PayloadType);
            var payload = new JObject
            {
                ["provider"] = handler.Owner.Provider.Value, ["handler"] = handler.Spec.LocalId,
                ["version"] = handler.Spec.SemanticVersion, ["args"] = args, ["after"] = new JArray(order.After)
            }.ToString(Formatting.None);
            return Result<FrozenStep>.Success(new FrozenStep(order, point + "/" + id, group, args, payload));
        }

        private Result<IReadOnlyList<Receipt>> ExecuteSteps(string point,FrozenStep[] ordered,RunRegisteredStep run,CoreError? failure)
        {
            var receipts=new List<Receipt>();
            var finished=new Dictionary<string,bool>(StringComparer.Ordinal);
            var started=new HashSet<string>(StringComparer.Ordinal);
            var root=new RuleLink(Operation,RuleLink.Current??capturedCause);
            bool draining=false,dirty=false;
            void Drain()
            {
                if(draining){dirty=true;return;}
                draining=true;
                try
                {
                    do
                    {
                        dirty=false;
                        foreach(var item in ordered)
                        {
                            if(started.Contains(item.Order.Id) || item.Order.After.Any(id=>!finished.ContainsKey(id)))continue;
                            started.Add(item.Order.Id);
                            var failed=item.Order.After.FirstOrDefault(id=>!finished[id]);
                            Start(item,failed);
                        }
                    }while(dirty && started.Count<ordered.Length);
                }
                finally{draining=false;}
            }
            void Start(FrozenStep item,string? failed)
            {
                var binding=item.Issuer!=null?Result<RegistrationEntry>.Success(item.Issuer):item.Handler.Select(Scope);
                if(!binding.IsSuccess){failure??=binding.Error;finished[item.Order.Id]=false;return;}
                var handler=binding.Value;
                if(!registry.IsLive(Scope)||!handler.Check(Scope).IsSuccess)
                {
                    failure??=new CoreError(CoreErrorCode.ScopeClosed,"原作用域或处理器已关闭。");
                    finished[item.Order.Id]=false;return;
                }
                var policy=item.Inline?.Policy;
                RuleSchedule.Activation? activation=null;
                var link=new RuleLink(Operation,root,item.Key);
                if(policy!=null)
                {
                    if(failed!=null){finished[item.Order.Id]=false;return;}
                    activation=registry.Schedule.Start(handler.Owner,Scope,Operation,point,item.Order.Id,
                        handler.Order.Id,policy,root,out bool fresh);
                    if(!fresh || activation.Status!=RuleProgress.Planned)
                    {
                        if(fresh)registry.Schedule.Publish(activation);
                        finished[item.Order.Id]=activation.Status==RuleProgress.Committed;
                        if(activation.Status==RuleProgress.Rejected)
                            failure??=new CoreError(CoreErrorCode.Conflict,activation.Reason);
                        return;
                    }
                    link=activation.Link;
                }
                else if(link.Depth>RuleSchedule.MaxDepth || ++link.Tree.Steps>RuleSchedule.MaxSteps)
                {
                    failure??=new CoreError(CoreErrorCode.Conflict,"Continuation budget exceeded at "+item.Key);
                    finished[item.Order.Id]=false;return;
                }
                void End(RuleProgress status,string reason="")
                {
                    if(activation!=null){registry.Schedule.Forget(activation);activation.Finish(status,reason);registry.Schedule.Publish(activation);}
                    finished[item.Order.Id]=status==RuleProgress.Committed;
                    Diag.For(registry.Diagnostics,"hook.step")?.Write(("root",link.Tree.Root),("parent",Operation),
                        ("operation",link.Operation),("scope",Scope.InstanceId),("step",item.Key),("provider",handler.Owner.Provider),
                        ("module",handler.Owner.Module),("status",status),("reason",reason));
                    Drain();
                }
                void Confirm(RuleDecision decision,string? _)
                {
                    End(decision==RuleDecision.Continue?RuleProgress.Committed:
                        decision==RuleDecision.Cancel?RuleProgress.Cancelled:RuleProgress.NeedsReconciliation,activation?.Reason??"");
                }
                void Run(RuleDecision decision,string? value)
                {
                    if(decision!=RuleDecision.Continue){Confirm(decision,null);return;}
                    if(!registry.IsLive(Scope)||!handler.Check(Scope).IsSuccess){End(RuleProgress.Cancelled,"原作用域或处理器已关闭。");return;}
                    using var cause=link.Enter();
                    if(activation!=null){activation.Status=RuleProgress.Running;registry.Schedule.Publish(activation);}
                    try
                    {
                        if(item.Inline?.Live!=null)
                        {
                            bool eligible;
                            using(new CallbackScope(this,handler.Owner))eligible=item.Inline.Live();
                            if(!eligible){End(RuleProgress.Skipped,"执行条件已变化。");return;}
                        }
                    }
                    catch(Exception ex){End(RuleProgress.Rejected,ex.GetBaseException().Message);return;}
                    Result<Receipt> result;
                    try
                    {
                        result=run(handler.Owner,Operation,Scope,item.Key,item.Payload,stage=>
                        {
                            link.Operation=stage.Operation;
                            if(activation!=null)registry.Schedule.Track(activation,stage.Operation);
                            if(failed!=null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Prerequisite did not commit: "+failed);
                            var health=handler.Check(Scope);
                            if(!health.IsSuccess)return health;
                            using var restricted=new CallbackScope(this,handler.Owner,stage);
                            if(item.Inline!=null)return RuleSchedule.Validate(activation!,item.Inline.Inline!(activation!.Cause,stage,value));
                            object? args=RegistrationData.Thaw(item.Args,handler.PayloadType);
                            return handler.StepHandler!(args,Operation,new StepId(item.Key),stage)??
                                Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Child handler returned no result.");
                        });
                    }
                    catch(Exception ex){result=Result<Receipt>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
                    if(!result.IsSuccess)
                    {
                        failure??=result.Error;
                        End(result.Error.Code==CoreErrorCode.NeedsReconciliation?RuleProgress.NeedsReconciliation:RuleProgress.Rejected,result.Error.Message);
                        return;
                    }
                    var receipt=result.Value;
                    receipts.Add(receipt);
                    if(activation!=null)activation.Receipt=receipt;
                    if(receipt.Status==OperationStatus.Committed && policy?.ConfirmAt is RuleMilestone confirmation)
                    {
                        if(confirmation is RuleMilestone.Submitted or RuleMilestone.Committed){End(RuleProgress.Committed);return;}
                        if(!registry.Schedule.Wait(activation!,confirmation,Confirm))End(activation!.Status,activation.Reason);
                        return;
                    }
                    End(receipt.Status switch {
                        OperationStatus.Committed=>RuleProgress.Committed,
                        OperationStatus.Rejected=>RuleProgress.Rejected,
                        OperationStatus.Cancelled=>RuleProgress.Cancelled,
                        _=>RuleProgress.NeedsReconciliation
                    },receipt.Reason);
                }
                if(policy?.WaitBefore is RuleMilestone moment)
                {
                    if(!registry.Schedule.Wait(activation!,moment,Run))End(activation!.Status,activation.Reason);
                    else if(activation!.Ticket!=null && item.Inline!.Open!=null)registry.Schedule.Open(activation!,item.Inline.Open);
                }
                else Run(RuleDecision.Continue,null);
            }
            Drain();
            return failure==null?Result<IReadOnlyList<Receipt>>.Success(Array.AsReadOnly(receipts.ToArray())):
                Result<IReadOnlyList<Receipt>>.Failure(failure);
        }

        private readonly RuleLink? capturedCause=RuleLink.Current;

        private sealed class FrozenStep
        {
            internal PlannedStep? Inline;
            internal RegistrationEntry? Issuer;
            internal readonly OrderNode Order;
            internal readonly string Key;
            internal readonly FrozenRegistration Handler;
            internal readonly string Args;
            internal readonly string Payload;
            internal FrozenStep(OrderNode order, string key, FrozenRegistration handler, string args, string payload)
            { Order = order; Key = key; Handler = handler; Args = args; Payload = payload; }
        }
    }
}
