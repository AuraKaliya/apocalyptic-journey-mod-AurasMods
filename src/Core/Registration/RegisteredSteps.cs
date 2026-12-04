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
                var selected = Ordered(point);
                if (!selected.IsSuccess) return Result<IReadOnlyList<Receipt>>.Failure(selected.Error);
                var planned = Plan(point, fact, selected.Value);
                if (!planned.IsSuccess) return Result<IReadOnlyList<Receipt>>.Failure(planned.Error);
                var result = ExecuteSteps(planned.Value, run);
                completedFacts[point.Id] = result;
                return result;
            }
            finally { dispatching.Remove(point.Id); }
        }

        private Result<FrozenStep[]> Plan<TFact>(AppendPoint<TFact> point, Func<TFact> fact, RegistrationEntry[] selected)
        {
            var steps = new Dictionary<string, FrozenStep>(StringComparer.Ordinal);
            foreach (var entry in selected)
            {
                try
                {
                    using var restricted = new CallbackScope(this, entry.Owner);
                    var append = (Func<FactContext<TFact>, Result<StepPlan>>)entry.Callback!;
                    var plan = append(new FactContext<TFact>(fact(), Source, Scope, Operation, Revision));
                    if (plan == null) return InvalidCallback<FrozenStep[]>(entry, "No plan result.");
                    if (!plan.IsSuccess) return Result<FrozenStep[]>.Failure(plan.Error);
                    if (plan.Value == null) return InvalidCallback<FrozenStep[]>(entry, "Use StepPlan.Empty when no steps are required.");
                    foreach (var step in plan.Value.Steps)
                    {
                        var bind = BindStep(entry, point.Id, step);
                        if (!bind.IsSuccess) return Result<FrozenStep[]>.Failure(bind.Error);
                        var item = bind.Value;
                        if (steps.TryGetValue(item.Order.Id, out var existing))
                        {
                            if (!ReferenceEquals(existing.Handler, item.Handler) || existing.Payload != item.Payload)
                                return Result<FrozenStep[]>.Failure(CoreErrorCode.Conflict, "Different declarations for child step " + item.Order.Id);
                        }
                        else steps.Add(item.Order.Id, item);
                    }
                }
                catch (Exception ex) { return InvalidCallback<FrozenStep[]>(entry, ex.GetBaseException().Message); }
            }
            var order = RegistrationOrder.Sort(steps.Values.Select(s => s.Order), true);
            return order.IsSuccess ? Result<FrozenStep[]>.Success(order.Value.Select(id => steps[id]).ToArray()) :
                Result<FrozenStep[]>.Failure(order.Error);
        }

        private Result<FrozenStep> BindStep(RegistrationEntry contributor, string point, PlannedStep step)
        {
            if (step == null || !RegistrationData.IsName(step.LocalId) || !RegistrationData.IsName(step.Handler.LocalId) ||
                !RegistrationData.IsName(step.Handler.SemanticVersion) ||
                step.After.Any(d => !RegistrationData.IsName(d.Provider.Value) || !RegistrationData.IsName(d.LocalId)))
                return InvalidCallback<FrozenStep>(contributor, "Missing or invalid step, handler or dependency identity.");
            var provider = contributor.Owner.Provider;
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

        private Result<IReadOnlyList<Receipt>> ExecuteSteps(FrozenStep[] ordered, RunRegisteredStep run)
        {
            var receipts = new List<Receipt>();
            var committed = new HashSet<string>(StringComparer.Ordinal);
            CoreError? unavailable = null;
            foreach (var item in ordered)
            {
                var binding = item.Handler.Select(Scope);
                if (!binding.IsSuccess) { unavailable ??= binding.Error; continue; }
                var handler = binding.Value;
                string? failedDependency = item.Order.After.FirstOrDefault(key => !committed.Contains(key));
                Result<Receipt> result;
                try
                {
                    result = run(handler.Owner, Operation, Scope, item.Key, item.Payload, stage =>
                    {
                        if (failedDependency != null)
                            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "Prerequisite did not commit: " + failedDependency);
                        var health = handler.Check(Scope);
                        if (!health.IsSuccess) return health;
                        using var restricted = new CallbackScope(this, handler.Owner, stage);
                        object? args = RegistrationData.Thaw(item.Args, handler.PayloadType);
                        return handler.StepHandler!(args, Operation, new StepId(item.Key), stage) ??
                            Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Child handler returned no result.");
                    });
                }
                catch (Exception ex)
                {
                    result = Result<Receipt>.Failure(CoreErrorCode.NeedsReconciliation, item.Key + ": " + ex.GetBaseException().Message);
                }
                if (!result.IsSuccess)
                {
                    unavailable ??= result.Error;
                    continue;
                }
                receipts.Add(result.Value);
                if (result.Value.Status == OperationStatus.Committed) committed.Add(item.Order.Id);
            }
            return unavailable == null ? Result<IReadOnlyList<Receipt>>.Success(receipts.AsReadOnly()) :
                Result<IReadOnlyList<Receipt>>.Failure(unavailable);
        }

        private sealed class FrozenStep
        {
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
