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
        internal sealed class PublishedPoint
        {
            internal readonly ContributionPoint Point;
            internal readonly SessionAccess[] Holders;
            internal bool IsLive => Holders.Any(h => h.IsActive);
            internal bool Holds(SessionAccess access) => Holders.Contains(access);
            internal readonly RegistrationHandle Handle;
            internal readonly string Version;
            internal PublishedPoint(ContributionPoint point, IEnumerable<SessionAccess> holders, RegistrationHandle handle, string version)
            { Point = point; Holders = holders.OrderBy(h => h.Module.Value, StringComparer.Ordinal).ToArray(); Handle = handle; Version = version; }
        }

        private readonly Dictionary<string, PublishedPoint> published = new Dictionary<string, PublishedPoint>(StringComparer.Ordinal);
        private readonly HashSet<string> resolving = new HashSet<string>(StringComparer.Ordinal);
        private long nextQuery;

        private Result<RegistrationHandle> Publish(SessionAccess access, ContributionPoint point, string version)
        {
            var guard = access.CheckControl();
            if (!guard.IsSuccess) return Result<RegistrationHandle>.Failure(guard.Error);
            if (point == null || !RegistrationData.IsName(point.LocalId) || !RegistrationData.IsName(version))
                return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput, "Missing contribution point identity or semantic version.");
            if (!point.Publisher.HasValue || !point.Publisher.Value.Equals(access.Provider))
                return Result<RegistrationHandle>.Failure(CoreErrorCode.NotAuthorized, "A mechanism can only publish points under its own provider ID.");
            if (published.TryGetValue(point.Id, out var current))
            {
                if (current.Point.GetType() != point.GetType() || current.Version != version)
                    return Result<RegistrationHandle>.Failure(CoreErrorCode.Conflict, "The published point has a different type, rule or semantic version.");
                if (!current.Holds(access))
                {
                    published[point.Id] = new PublishedPoint(point, current.Holders.Concat(new[] { access }), current.Handle, version);
                    InvalidateCatalog();
                }
                return Result<RegistrationHandle>.Success(current.Handle);
            }
            var handle = new RegistrationHandle(access.Provider, access.Module, RegistrationKind.ContributionPoint,
                point.LocalId, access.Runtime, new Revision(1), new object());
            published.Add(point.Id, new PublishedPoint(point, new[] { access }, handle, version));
            InvalidateCatalog();
            Diag.For(log, "registration.point-published")?.Write(("provider", access.Provider), ("point", point.Id), ("version", version));
            return Result<RegistrationHandle>.Success(handle);
        }

        private Result<PublishedPoint> CheckPointHandle(SessionAccess access, RegistrationHandle handle, Revision expected)
        {
            if (handle == null || handle.Kind != RegistrationKind.ContributionPoint)
                return Result<PublishedPoint>.Failure(CoreErrorCode.InvalidInput, "A published-point handle is required.");
            if (!handle.Provider.Equals(access.Provider))
                return Result<PublishedPoint>.Failure(CoreErrorCode.NotAuthorized, "The point belongs to another provider.");
            if (!published.TryGetValue(access.Provider.Value + "/" + handle.LocalId, out var prior) ||
                !ReferenceEquals(prior.Handle.Lease, handle.Lease))
                return Result<PublishedPoint>.Failure(CoreErrorCode.SourceUnavailable, "The contribution point was withdrawn.");
            if (!prior.Holds(access)) return Result<PublishedPoint>.Failure(CoreErrorCode.NotAuthorized, "This module does not hold the point.");
            if (!expected.Equals(prior.Handle.Revision))
                return Result<PublishedPoint>.Failure(new CoreError(CoreErrorCode.StaleRevision, "The point revision changed.",
                    "expected", prior.Handle.Revision.Value, new[] { prior.Point.Id }));
            return Result<PublishedPoint>.Success(prior);
        }

        private Result<RegistrationHandle> RevisePoint(SessionAccess access, RegistrationHandle handle, Revision expected, string version)
        {
            var guard = access.CheckControl();
            if (!guard.IsSuccess) return Result<RegistrationHandle>.Failure(guard.Error);
            if (!RegistrationData.IsName(version)) return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput, "Missing semantic version.");
            var check = CheckPointHandle(access, handle, expected);
            if (!check.IsSuccess) return Result<RegistrationHandle>.Failure(check.Error);
            var prior = check.Value;
            if (prior.Version == version) return Result<RegistrationHandle>.Success(prior.Handle);
            var next = new RegistrationHandle(access.Provider, access.Module, handle.Kind, handle.LocalId, handle.Scope,
                new Revision(expected.Value + 1), handle.Lease);
            published[prior.Point.Id] = new PublishedPoint(prior.Point, prior.Holders, next, version);
            InvalidateCatalog();
            Diag.For(log, "registration.point-updated")?.Write(("provider", access.Provider), ("point", prior.Point.Id), ("version", version));
            return Result<RegistrationHandle>.Success(next);
        }

        private void ReleasePointHolder(PublishedPoint point, SessionAccess access)
        {
            var remaining = point.Holders.Where(h => !ReferenceEquals(h, access)).ToArray();
            if (remaining.Length == 0) { Withdraw(point); return; }
            published[point.Point.Id] = new PublishedPoint(point.Point, remaining, point.Handle, point.Version);
            InvalidateCatalog();
        }

        private void Withdraw(PublishedPoint point)
        {
            published.Remove(point.Point.Id);
            InvalidateCatalog();
            // A newly published symbol receives a new lease and may have a different schema.
            // Captured operations retain the old declarations as long as the owner remains live.
            RemoveWhere(entry => entry.Point?.Id == point.Point.Id);
            foreach (var key in exclusive.Keys.Where(k => k.Point == point.Point.Id).ToArray()) exclusive.Remove(key);
            Diag.For(log, "registration.point-withdrawn")?.Write(("provider", point.Handle.Provider), ("point", point.Point.Id));
        }

        private Result<T> Query<T>(SessionAccess access, ContributionPoint point, ScopeRef scope, string source,
            Func<RegistrationFrame, Result<T>> evaluate)
        {
            var guard = access.CheckRead(scope);
            if (!guard.IsSuccess) return Result<T>.Failure(guard.Error);
            if (point == null || string.IsNullOrWhiteSpace(source)) return Result<T>.Failure(CoreErrorCode.InvalidInput, "A named contribution point and source are required.");
            if (!point.Publisher.HasValue || !point.Publisher.Value.Equals(access.Provider))
                return Result<T>.Failure(CoreErrorCode.NotAuthorized, "Only the publishing mechanism resolves its point and supplies the baseline.");
            var current = RegistrationFrame.Current;
            RegistrationFrame frame;
            if (current != null)
            {
                if (!ReferenceEquals(RegistrationFrame.CurrentOwner, access) || !current.Matches(this, scope, source))
                    return Result<T>.Failure(CoreErrorCode.NotAuthorized, "A callback can only resolve contributions from its own operation snapshot.");
                frame = current;
            }
            else frame = Capture(scope, new OperationId("contribution-query/" + ++nextQuery), new Revision(catalogRevision), source);
            var definition = frame.Publication(point);
            if (definition == null) return Result<T>.Failure(CoreErrorCode.SourceUnavailable, "Contribution point is unavailable: " + point.Id);
            if (!definition.Holds(access)) return Result<T>.Failure(CoreErrorCode.NotAuthorized, "This module does not hold the point definition.");
            if (!resolving.Add(point.Id))
                return Result<T>.Failure(CoreErrorCode.Conflict, "Recursive contribution resolution: " + point.Id);
            try { return evaluate(frame); }
            finally { resolving.Remove(point.Id); }
        }

        private sealed partial class BoundApi
        {
            public Result<RegistrationHandle> RegisterContributionPoint(ContributionPoint point, string semanticVersion) =>
                registry.Publish(owner, point, semanticVersion);
            public Result<RegistrationHandle> UpdateContributionPoint(RegistrationHandle handle, Revision expected, string semanticVersion) =>
                registry.RevisePoint(owner, handle, expected, semanticVersion);
            public Result<IReadOnlyList<T>> ResolveList<T>(ListPoint<T> point, ScopeRef scope, string source) =>
                registry.Query(owner, point, scope, source, frame => frame.ResolveList(point));
            public Result<decimal> ResolveNumeric(NumericPoint point, ScopeRef scope, string source, decimal baseline) =>
                registry.Query(owner, point, scope, source, frame => frame.ResolveNumeric(point, baseline));
            public Result<ExclusiveValue<T>> ResolveExclusive<T>(ExclusivePoint<T> point, ScopeRef scope, string source, T baseline) =>
                registry.Query(owner, point, scope, source, frame => frame.ResolveExclusive(point, baseline));
        }
    }
}
