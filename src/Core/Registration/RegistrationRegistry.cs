using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Registration
{
    internal sealed partial class RegistrationRegistry
    {
        private readonly Dictionary<string, RegistrationGroup> entries = new Dictionary<string, RegistrationGroup>(StringComparer.Ordinal);
        private readonly Dictionary<string, Type> points = new Dictionary<string, Type>(StringComparer.Ordinal);
        private readonly Dictionary<(ScopeRef Scope, string Source, string Point), (long Frame, string? Value)> exclusive =
            new Dictionary<(ScopeRef, string, string), (long, string?)>();
        private readonly Func<ScopeRef, ScopeRef, bool> contains;
        private readonly Action<string> log;
        private long catalogRevision;
        internal long CatalogRevision=>catalogRevision;
        private long nextFrame;

        internal RegistrationRegistry(Func<ScopeRef, ScopeRef, bool> contains, params RegistrationPoint[] points)
            : this(contains, _ => { }, points) { }

        internal RegistrationRegistry(Func<ScopeRef, ScopeRef, bool> contains, Action<string> log, params RegistrationPoint[] points)
        {
            this.contains = contains ?? throw new ArgumentNullException(nameof(contains));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            foreach (var point in points)
            {
                if (point == null || !RegistrationData.IsName(point.Id)) throw new ArgumentException("Invalid mechanism point.", nameof(points));
                this.points.Add(point.Id, point.GetType());
                DescribeWindow(point);
            }
        }

        internal IRegistrationApi Bind(SessionAccess access)
        {
            access.OnClose(() =>
            {
                foreach (var group in entries.Values.Where(g => g.Holds(access)).ToArray()) ReleaseHolder(group, access);
                foreach (var point in published.Values.Where(p => p.Holds(access)).ToArray()) ReleasePointHolder(point, access);
            });
            return new BoundApi(this, access);
        }

        internal void CloseScope(ScopeRef scope)
        {
            Schedule.Close(scope);
            RemoveWhere(e => e.Handle.Scope.Equals(scope));
            foreach (var definition in published.Values.Where(p => p.Handle.Scope.Equals(scope)).ToArray()) Withdraw(definition);
            foreach (var key in exclusive.Keys.Where(k => k.Scope.Equals(scope)).ToArray()) exclusive.Remove(key);
        }

        private void RemoveWhere(Func<RegistrationEntry, bool> matches)
        {
            foreach (var entry in entries.Values.Select(g => g.Declaration).Where(matches).ToArray())
            {
                entries.Remove(entry.Order.Id);
                InvalidateCatalog();
                Record("registration.released", entry);
            }
        }

        private void ReleaseHolder(RegistrationGroup group, SessionAccess session)
        {
            group.Leave(session);
            InvalidateCatalog();
            if (group.Count == 0)
            {
                entries.Remove(group.Declaration.Order.Id);
                Record("registration.removed", group.Declaration);
            }
            else Diag.For(log, "registration.holder-released")?.Write(
                ("provider", session.Provider), ("module", session.Module), ("registration", group.Declaration.Handle.LocalId));
        }

        private void InvalidateCatalog(){catalogRevision++;hookIndex=null;}
        private long hookIndexRevision=-1;
        private ILookup<string,RegistrationEntry>? hookIndex;
        internal bool HasHook(ScopeRef scope, params RegistrationPoint[] candidates)
        {
            if(hookIndexRevision!=catalogRevision)
            {
                hookIndex=entries.Values.Select(g=>g.Declaration).Where(e=>e.Point!=null).ToLookup(e=>e.Point!.Id,StringComparer.Ordinal);
                hookIndexRevision=catalogRevision;
            }
            foreach(var point in candidates)
                foreach(var entry in hookIndex![point.Id])
                    if(contains(entry.Handle.Scope,scope))return true;
            return false;
        }

        internal RegistrationFrame Capture(ScopeRef scope, OperationId operation, Revision revision, string source)
        {
            if (string.IsNullOrWhiteSpace(operation.Value) || string.IsNullOrWhiteSpace(source))
                throw new ArgumentException("A named source and operation are required for dispatch.");
            var visible = new Dictionary<string, FrozenRegistration>(StringComparer.Ordinal);
            foreach (var group in entries.Values)
            {
                var entry = group.Declaration;
                if (!contains(entry.Handle.Scope, scope) ||
                    (entry.Spec.Sources.Count != 0 && !entry.Spec.Sources.Contains(source, StringComparer.Ordinal))) continue;
                var bindings = group.Snapshot();
                if (bindings.Any(b => b.Owner.CanRead(scope.Owner)) || (bindings.Length == 0 && entry.Owner.CanRead(scope.Owner)))
                    visible.Add(entry.Order.Id, new FrozenRegistration(entry, bindings));
            }
            var previous = exclusive.Where(p => p.Key.Scope.Equals(scope) && p.Key.Source == source && p.Value.Value != null)
                .ToDictionary(p => p.Key.Point, p => p.Value.Value!, StringComparer.Ordinal);
            return new RegistrationFrame(this, scope, operation, revision, source, ++nextFrame, visible, previous,
                new Dictionary<string, PublishedPoint>(published, StringComparer.Ordinal));
        }

        private bool SamePointLease(string id, object? lease) => lease == null ||
            (published.TryGetValue(id, out var point) && ReferenceEquals(lease, point.Handle.Lease));

        internal string? LastExclusive(long frame, ScopeRef scope, string source, string point, object? lease, string? captured)
        {
            var key = (scope, source, point);
            return SamePointLease(point, lease) && exclusive.TryGetValue(key, out var last) && last.Frame <= frame
                ? last.Value : captured;
        }

        internal void Remember(long frame, ScopeRef scope, string source, string point, object? lease, string? value)
        {
            if (!contains(scope, scope) || !SamePointLease(point, lease)) return;
            var key = (scope, source, point);
            if (!exclusive.TryGetValue(key, out var last) || last.Frame <= frame) exclusive[key] = (frame, value);
        }

        internal CoreError? CheckPoint(RegistrationPoint? point, Dictionary<string, PublishedPoint>? frozen = null)
        {
            if (point is ContributionPoint contribution && contribution.Publisher.HasValue)
            {
                if (!RegistrationData.IsName(contribution.LocalId) || !RegistrationData.IsName(contribution.Publisher.Value.Value))
                    return new CoreError(CoreErrorCode.InvalidInput, "Invalid provider-qualified contribution point.");
                if (!(frozen ?? published).TryGetValue(point.Id, out var definition) || !definition.IsLive)
                    return new CoreError(CoreErrorCode.SourceUnavailable, "Unpublished contribution point: " + point.Id);
                return definition.Point.GetType() == point.GetType() ? null :
                    new CoreError(CoreErrorCode.InvalidInput, "Wrong contribution kind or payload: " + point.Id);
            }
            if (point == null || !RegistrationData.IsName(point.Id)) return new CoreError(CoreErrorCode.InvalidInput, "Missing mechanism point.");
            if (!points.TryGetValue(point.Id, out var shape)) return new CoreError(CoreErrorCode.SourceUnavailable, "Unknown mechanism point: " + point.Id);
            return shape == point.GetType() ? null : new CoreError(CoreErrorCode.InvalidInput, "Wrong payload or point kind for " + point.Id);
        }

        internal bool IsLive(ScopeRef scope) => contains(scope, scope);

        private Result<RegistrationHandle> Save(SessionAccess owner, RegistrationDefinition definition,
            RegistrationHandle? oldHandle = null, Revision expected = default)
        {
            var guard = owner.CheckControl();
            if (!guard.IsSuccess) return Result<RegistrationHandle>.Failure(guard.Error);
            var spec = definition?.Spec;
            if (definition == null || spec == null || !RegistrationData.IsName(spec.LocalId) || !RegistrationData.IsName(spec.HandlerId) ||
                !RegistrationData.IsName(spec.SemanticVersion) || spec.Sources.Any(string.IsNullOrWhiteSpace) ||
                spec.After.Concat(spec.Before).Any(r => !RegistrationData.IsName(r.Provider.Value) || !RegistrationData.IsName(r.LocalId)))
                return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput, "A registration requires valid IDs, sources, ordering references and a semantic version.");
            guard = owner.CheckWrite(spec.Scope);
            if (!guard.IsSuccess) return Result<RegistrationHandle>.Failure(guard.Error);
            if (definition.Kind != RegistrationKind.Handler)
            {
                var error = CheckPoint(definition.Point);
                if (error != null) return Result<RegistrationHandle>.Failure(error);
            }
            if (definition.Callback == null && definition.Kind != RegistrationKind.List && definition.Kind != RegistrationKind.Exclusive)
                return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput, "Missing registration callback.");
            string key = RegistrationData.Key(owner.Provider, definition.Kind, spec.LocalId, spec.Scope);
            entries.TryGetValue(key, out var group);
            var existing = group?.Declaration;
            if (oldHandle != null)
            {
                var ownership = CheckHandle(owner, oldHandle, expected, out var previous);
                if (!ownership.IsSuccess) return Result<RegistrationHandle>.Failure(ownership.Error);
                if (!ReferenceEquals(group, previous))
                    return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput, "Updating cannot change the registration identity, kind or scope.");
            }
            var handle = new RegistrationHandle(owner.Provider, owner.Module, definition.Kind, spec.LocalId, spec.Scope,
                new Revision((existing?.Handle.Revision.Value ?? 0) + 1), existing?.Handle.Lease ?? new object());
            RegistrationEntry candidate;
            try { candidate = new RegistrationEntry(owner, definition, handle); }
            catch (Exception ex) { return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput, "Invalid registration data: " + ex.GetBaseException().Message); }
            if (existing != null)
            {
                if (existing.Equivalent(candidate))
                {
                    if (group!.Implementation(owner) == null)
                    {
                        group.Join(candidate);
                        InvalidateCatalog();
                        Diag.For(log, "registration.holder-added")?.Write(
                            ("provider", owner.Provider), ("module", owner.Module), ("registration", spec.LocalId),
                            ("revision", existing.Handle.Revision));
                    }
                    Record("registration.reused",existing);
                    return Result<RegistrationHandle>.Success(existing.Handle);
                }
                if (oldHandle == null) Record("registration.conflict",candidate);
                if (oldHandle == null) return Result<RegistrationHandle>.Failure(new CoreError(CoreErrorCode.Conflict,
                    "The registered declaration differs.", "registration", existing.Handle.Revision.Value, new[] { key }));
                var local = group!.Implementation(owner);
                if (local?.Callback != null && local.SameExecutableContract(candidate) && !Equals(local.Callback, candidate.Callback))
                    return Result<RegistrationHandle>.Failure(CoreErrorCode.Conflict, "Changing executable behavior requires a different handler identity or semantic version.");
            }
            var graphError = CheckDeclarationOrder(candidate);
            if (graphError != null) return Result<RegistrationHandle>.Failure(graphError);
            if (group == null) entries.Add(key, new RegistrationGroup(candidate));
            else group.Update(candidate);
            InvalidateCatalog();
            Record(existing == null ? "registration.created" : "registration.updated", candidate);
            return Result<RegistrationHandle>.Success(handle);
        }

        private CoreError? CheckDeclarationOrder(RegistrationEntry candidate)
        {
            if (candidate.Point == null) return null;
            if(candidate.RulePolicy?.Pool is string pool)
            {
                foreach(var group in entries.Values)
                {
                    var prior=group.Declaration;
                    if(prior.Owner.Provider.Value==candidate.Owner.Provider.Value && prior.RulePolicy?.Pool==pool &&
                        prior.RulePolicy.Limit!=candidate.RulePolicy.Limit &&
                        (contains(prior.Handle.Scope,candidate.Handle.Scope)||contains(candidate.Handle.Scope,prior.Handle.Scope)))
                        return new CoreError(CoreErrorCode.Conflict,"同一提供者在重叠作用域内共享的次数上限须一致。");
                }
                if(Schedule.PoolConflict(candidate.Owner.Provider,pool,candidate.RulePolicy.Limit,candidate.Handle.Scope,contains))
                    return new CoreError(CoreErrorCode.Conflict,"本作用域已有不同上限的共享次数记录。");
            }
            var proposed = entries.ToDictionary(e => e.Key, e => e.Value.Declaration, StringComparer.Ordinal);
            proposed[candidate.Order.Id] = candidate;
            foreach (var entry in proposed.Values)
                foreach (var other in entry.Order.After.Concat(entry.Order.Before))
                    if (proposed.TryGetValue(other, out var dep) && entry.Point?.Id != dep.Point?.Id)
                        return new CoreError(CoreErrorCode.InvalidInput, "Ordering spans incompatible points: " + entry.Order.Id + " -> " + other);
            var order = RegistrationOrder.Sort(proposed.Values.Where(e => e.Point?.Id == candidate.Point.Id).Select(e => e.Order), false);
            return order.IsSuccess ? null : order.Error;
        }

        private Result<Unit> CheckHandle(SessionAccess access, RegistrationHandle handle, Revision expected, out RegistrationGroup? group)
        {
            group = null;
            if (handle == null) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Missing registration handle.");
            if (!handle.Provider.Equals(access.Provider))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "The registration belongs to another provider.");
            var guard = access.CheckWrite(handle.Scope);
            if (!guard.IsSuccess) return guard;
            string key = RegistrationData.Key(handle.Provider, handle.Kind, handle.LocalId, handle.Scope);
            if (!entries.TryGetValue(key, out group) || !ReferenceEquals(handle.Lease, group.Declaration.Handle.Lease))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "This registration is no longer active.");
            if (!group.Holds(access)) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "This module does not hold the registration.");
            var entry = group.Declaration;
            if (!entry.Handle.Revision.Equals(expected)) return Result<Unit>.Failure(new CoreError(CoreErrorCode.StaleRevision,
                "The registration revision changed.", "expected", entry.Handle.Revision.Value, new[] { key }));
            return Result<Unit>.Success(Unit.Value);
        }

        private Result<Unit> Remove(SessionAccess access, RegistrationHandle handle, Revision expected)
        {
            var guard = access.CheckControl();
            if (!guard.IsSuccess) return guard;
            if (handle?.Kind == RegistrationKind.ContributionPoint)
            {
                var checkPoint = CheckPointHandle(access, handle, expected);
                if (!checkPoint.IsSuccess) return Result<Unit>.Failure(checkPoint.Error);
                ReleasePointHolder(checkPoint.Value, access);
                return Result<Unit>.Success(Unit.Value);
            }
            var check = CheckHandle(access, handle!, expected, out var group);
            if (!check.IsSuccess) return check;
            ReleaseHolder(group!, access);
            return Result<Unit>.Success(Unit.Value);
        }

        private void Record(string name, RegistrationEntry entry) =>
            Diag.For(log, name)?.Write(
                ("provider", entry.Owner.Provider), ("module", entry.Owner.Module), ("registration", entry.Handle.LocalId),
                ("kind", entry.Handle.Kind), ("scope", entry.Handle.Scope.InstanceId), ("revision", entry.Handle.Revision));

        internal Action<string> Diagnostics => log;

        private sealed partial class BoundApi : IRegistrationApi
        {
            private readonly RegistrationRegistry registry;
            private readonly SessionAccess owner;
            internal BoundApi(RegistrationRegistry registry, SessionAccess owner) { this.registry = registry; this.owner = owner; }
            public Result<RegistrationHandle> RegisterHook<TSnapshot, TChange>(HookDeclaration declaration,
                TransformPoint<TSnapshot, TChange> point, Func<TransformContext<TSnapshot>, Result<TChange>> transform) =>
                registry.Save(owner, RegistrationDefinition.Transform(declaration, point, transform));
            public Result<RegistrationHandle> RegisterHook<TFact>(HookDeclaration declaration, AppendPoint<TFact> point,
                Func<FactContext<TFact>, Result<StepPlan>> append) => registry.Save(owner, RegistrationDefinition.Append(declaration, point, append));
            public Result<RegistrationHandle> RegisterHandler<TArgs>(HandlerSpec<TArgs> declaration, Func<StepContext<TArgs>, Result<Unit>> execute) =>
                registry.Save(owner, RegistrationDefinition.Handler(declaration, execute));
            public Result<RegistrationHandle> RegisterList<T>(ContributionSpec declaration, ListPoint<T> point, T value) =>
                registry.Save(owner, RegistrationDefinition.List(declaration, point, value));
            public Result<RegistrationHandle> RegisterNumeric(ContributionSpec declaration, NumericPoint point, Func<decimal, Result<decimal>> replace) =>
                registry.Save(owner, RegistrationDefinition.Numeric(declaration, point, replace));
            public Result<RegistrationHandle> RegisterExclusive<T>(ContributionSpec declaration, ExclusivePoint<T> point, int priority, T value) =>
                registry.Save(owner, RegistrationDefinition.Exclusive(declaration, point, priority, value));
            public Result<RegistrationHandle> UpdateRegistration(RegistrationHandle handle, Revision expected, RegistrationDefinition replacement) =>
                handle == null ? Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput, "Missing registration handle.") :
                    registry.Save(owner, replacement, handle, expected);
            public Result<Unit> Unregister(RegistrationHandle handle, Revision expected) => registry.Remove(owner, handle, expected);
        }
    }
}
