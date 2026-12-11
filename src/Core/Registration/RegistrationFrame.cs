using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Registration
{
    internal delegate Result<Receipt> RunRegisteredStep(SessionAccess contributor, OperationId parent,
        ScopeRef scope, string stepKey, string payloadJson, Func<IStagingContext, Result<Unit>> execute);

    /// <summary>The mechanism holds this frame from operation acceptance through the committed fact.</summary>
    internal sealed partial class RegistrationFrame
    {
        private static readonly AsyncLocal<EditToken?> CurrentEdit = new AsyncLocal<EditToken?>();
        private static readonly AsyncLocal<CallbackScope?> Callback = new AsyncLocal<CallbackScope?>();
        private readonly RegistrationRegistry registry;
        private readonly long sequence;
        private readonly Dictionary<string, FrozenRegistration> entries;
        private readonly Dictionary<string, string> previousExclusive;
        private readonly Dictionary<string, RegistrationRegistry.PublishedPoint> published;
        internal ScopeRef Scope { get; }
        internal OperationId Operation { get; }
        internal Revision Revision { get; }
        internal string Source { get; }
        internal static RegistrationFrame? Current => Callback.Value?.Frame;
        internal static SessionAccess? CurrentOwner => Callback.Value?.Frame == null ? null : Callback.Value.Access;
        internal bool Matches(RegistrationRegistry owner, ScopeRef scope, string source) =>
            ReferenceEquals(owner, registry) && Scope.Equals(scope) && Source == source;
        internal RegistrationRegistry.PublishedPoint? Publication(ContributionPoint point) =>
            published.TryGetValue(point.Id, out var value) && value.IsLive ? value : null;

        private sealed class CallbackScope : IDisposable
        {
            internal RegistrationFrame? Frame { get; private set; }
            internal SessionAccess Access { get; }
            private readonly CallbackScope? previous;
            private readonly IDisposable guard;
            internal CallbackScope(RegistrationFrame frame, SessionAccess access, IStagingContext? stage = null)
            {
                Frame = frame;
                Access = access;
                previous = Callback.Value;
                guard = ExecutionGuard.Restrict(access, stage);
                Callback.Value = this;
            }
            public void Dispose()
            {
                Frame = null;
                if (ReferenceEquals(Callback.Value, this)) Callback.Value = previous;
                guard.Dispose();
            }
        }

        internal RegistrationFrame(RegistrationRegistry registry, ScopeRef scope, OperationId operation, Revision revision,
            string source, long sequence, Dictionary<string, FrozenRegistration> visible, Dictionary<string, string> previousExclusive,
            Dictionary<string, RegistrationRegistry.PublishedPoint> published)
        {
            this.registry = registry;
            this.sequence = sequence;
            this.previousExclusive = previousExclusive;
            this.published = published;
            Scope = scope;
            Operation = operation;
            Revision = revision;
            Source = source;
            entries = visible;
        }

        // Each committed occurrence has its own receipt and dispatch cache, with the accepted bindings.
        internal RegistrationFrame ForFact(OperationId operation,Revision revision)=>
            new RegistrationFrame(registry,Scope,operation,revision,Source,sequence,entries,previousExclusive,published);

        internal static Result<Unit> CheckEdit(EditToken? edit, SessionAccess access, ScopeRef scope, OperationId operation, string point)
        {
            var health = access.CheckRead(scope);
            if (!health.IsSuccess) return health;
            if (edit == null || !edit.IsActive || !ReferenceEquals(edit, CurrentEdit.Value) ||
                !ReferenceEquals(edit.Issuer, access) || !edit.Scope.Equals(scope) || !edit.Operation.Equals(operation) || edit.PointId != point)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "This edit token was not issued for this active mechanism callback.");
            return Result<Unit>.Success(Unit.Value);
        }

        private Result<RegistrationEntry[]> Ordered(RegistrationPoint point,Action<CoreError>? isolate=null)
        {
            if (!registry.IsLive(Scope)) return Result<RegistrationEntry[]>.Failure(CoreErrorCode.ScopeClosed, "This operation scope has closed.");
            var error = registry.CheckPoint(point, published);
            if (error != null) return Result<RegistrationEntry[]>.Failure(error);
            var order = RegistrationOrder.Sort(entries.Values.Select(e => e.Declaration).Where(entry => entry.Point?.Id == point.Id)
                .Select(e => e.Order), true);
            if (!order.IsSuccess) return Result<RegistrationEntry[]>.Failure(order.Error);
            var selected = new List<RegistrationEntry>();
            foreach (string key in order.Value)
            {
                var available = entries[key].Select(Scope);
                if (!available.IsSuccess)
                {
                    if(isolate==null)return Result<RegistrationEntry[]>.Failure(available.Error);
                    isolate(available.Error);
                    continue;
                }
                selected.Add(available.Value);
            }
            return Result<RegistrationEntry[]>.Success(selected.ToArray());
        }

        internal Result<IReadOnlyList<TChange>> Transform<TSnapshot, TChange>(TransformPoint<TSnapshot, TChange> point, Func<TSnapshot> snapshot)
            => Transform(point,snapshot,null);

        // Mechanisms with independent provider contributions can explicitly isolate failed callbacks.
        // Dependency-order and scope failures remain failures of the whole frozen frame.
        internal Result<IReadOnlyList<TChange>> Transform<TSnapshot,TChange>(TransformPoint<TSnapshot,TChange> point,Func<TSnapshot> snapshot,
            Action<ProviderId,CoreError>? onRejected,Action<ProviderId,TChange>? onAccepted = null)
        {
            if (snapshot == null) return Result<IReadOnlyList<TChange>>.Failure(CoreErrorCode.InvalidInput, "Missing immutable snapshot factory.");
            var selected = Ordered(point);
            if (!selected.IsSuccess) return Result<IReadOnlyList<TChange>>.Failure(selected.Error);
            var changes = new List<TChange>();
            foreach (var entry in selected.Value)
            {
                var edit = new EditToken(entry.Owner, entry.Owner.Provider, Scope, Operation, point.Id);
                var previous = CurrentEdit.Value;
                try
                {
                    using var restricted = new CallbackScope(this, entry.Owner);
                    CurrentEdit.Value = edit;
                    var context = new TransformContext<TSnapshot>(snapshot(), Source, Revision, edit);
                    var transform = (Func<TransformContext<TSnapshot>, Result<TChange>>)entry.Callback!;
                    var change = transform(context);
                    Diag.For(registry.Diagnostics,"hook.transform")?.Write(("provider",entry.Owner.Provider),
                        ("module",entry.Owner.Module),("operation",Operation),("point",point.Id),
                        ("revision",Revision),("accepted",change?.IsSuccess==true));
                    if (change == null || !change.IsSuccess)
                    {
                        var error = change?.Error ?? InvalidCallback<IReadOnlyList<TChange>>(entry,"The transform returned no result.").Error;
                        if (onRejected == null) return Result<IReadOnlyList<TChange>>.Failure(error);
                        onRejected(entry.Owner.Provider,error); continue;
                    }
                    changes.Add(change.Value);
                    onAccepted?.Invoke(entry.Owner.Provider,change.Value);
                }
                catch (Exception ex)
                {
                    var failure = InvalidCallback<IReadOnlyList<TChange>>(entry,ex.GetBaseException().Message);
                    if (onRejected == null) return failure;
                    onRejected(entry.Owner.Provider,failure.Error);
                }
                finally { edit.Close(); CurrentEdit.Value = previous; }
            }
            return Result<IReadOnlyList<TChange>>.Success(changes.AsReadOnly());
        }

        internal Result<IReadOnlyList<T>> ResolveList<T>(ListPoint<T> point)
        {
            var selected = Ordered(point);
            if (!selected.IsSuccess) return Result<IReadOnlyList<T>>.Failure(selected.Error);
            var values = new List<T>();
            foreach (var entry in selected.Value)
            {
                try
                {
                    using var restricted = new CallbackScope(this, entry.Owner);
                    values.Add((T)RegistrationData.Thaw(entry.Content!, typeof(T))!);
                }
                catch (Exception ex) { return InvalidCallback<IReadOnlyList<T>>(entry, ex.GetBaseException().Message); }
            }
            return Result<IReadOnlyList<T>>.Success(values.AsReadOnly());
        }

        internal Result<decimal> ResolveNumeric(NumericPoint point, decimal baseline)
        {
            var selected = Ordered(point);
            if (!selected.IsSuccess) return Result<decimal>.Failure(selected.Error);
            decimal current = baseline;
            foreach (var entry in selected.Value)
            {
                try
                {
                    using var restricted = new CallbackScope(this, entry.Owner);
                    var replace = (Func<decimal, Result<decimal>>)entry.Callback!;
                    var next = replace(current);
                    if (next == null) return InvalidCallback<decimal>(entry, "Numeric provider returned no result.");
                    if (!next.IsSuccess) return next;
                    current = next.Value;
                }
                catch (Exception ex) { return InvalidCallback<decimal>(entry, ex.GetBaseException().Message); }
            }
            return Result<decimal>.Success(current);
        }

        internal Result<ExclusiveValue<T>> ResolveExclusive<T>(ExclusivePoint<T> point, T baseline)
        {
            var selected = Ordered(point);
            if (!selected.IsSuccess) return Result<ExclusiveValue<T>>.Failure(selected.Error);
            object? lease = published.TryGetValue(point.Id, out var definition) ? definition.Handle.Lease : null;
            if (selected.Value.Length == 0)
            {
                registry.Remember(sequence, Scope, Source, point.Id, lease, null);
                return Result<ExclusiveValue<T>>.Success(new ExclusiveValue<T>(baseline));
            }
            int maximum = selected.Value.Max(e => e.Priority);
            var highest = selected.Value.Where(e => e.Priority == maximum).ToArray();
            try
            {
                using var restricted = new CallbackScope(this, highest[0].Owner);
                if (highest.Length > 1)
                {
                    var conflict = new CoreError(CoreErrorCode.Conflict, "Tied priority at exclusive point " + point.Id,
                        "priority", null, highest.Select(e => e.Order.Id));
                    previousExclusive.TryGetValue(point.Id, out var captured);
                    string? last = registry.LastExclusive(sequence, Scope, Source, point.Id, lease, captured);
                    var previous = last == null ? baseline : (T)RegistrationData.Thaw(last, typeof(T))!;
                    if (last == null) previousExclusive.Remove(point.Id);
                    else previousExclusive[point.Id] = last;
                    registry.Remember(sequence, Scope, Source, point.Id, lease, last);
                    return Result<ExclusiveValue<T>>.Success(new ExclusiveValue<T>(previous, conflict));
                }
                string content = highest[0].Content!;
                var winner = (T)RegistrationData.Thaw(content, typeof(T))!;
                registry.Remember(sequence, Scope, Source, point.Id, lease, content);
                return Result<ExclusiveValue<T>>.Success(new ExclusiveValue<T>(winner));
            }
            catch (Exception ex) { return InvalidCallback<ExclusiveValue<T>>(highest[0], ex.GetBaseException().Message); }
        }

        private static Result<T> InvalidCallback<T>(RegistrationEntry entry, string reason) =>
            Result<T>.Failure(new CoreError(CoreErrorCode.InvalidInput, entry.Order.Id + ": " + reason,
                "registration", entry.Handle.Revision.Value, new[] { entry.Order.Id }));
    }
}
