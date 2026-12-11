using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Registration
{
    public enum RegistrationKind { Transform, AppendStep, Handler, List, Numeric, Exclusive, ContributionPoint }

    /// <summary>References a hook of the same kind and point. An omitted scope means the declaring hook's registration scope.</summary>
    public readonly struct RegistrationRef
    {
        public ProviderId Provider { get; }
        public string LocalId { get; }
        public ScopeRef? Scope { get; }

        public RegistrationRef(ProviderId provider, string localId, ScopeRef? scope = null)
        {
            Provider = provider;
            LocalId = localId;
            Scope = scope;
        }
    }

    /// <summary>References a named step in this parent fact. A step may depend on a step supplied by another provider.</summary>
    public readonly struct StepRef
    {
        public ProviderId Provider { get; }
        public string LocalId { get; }
        public StepRef(ProviderId provider, string localId) { Provider = provider; LocalId = localId; }
    }

    public abstract class RegistrationSpec
    {
        public string LocalId { get; }
        public ScopeRef Scope { get; }
        public string HandlerId { get; }
        public string SemanticVersion { get; }
        public IReadOnlyList<string> Sources { get; }
        public IReadOnlyList<RegistrationRef> After { get; }
        public IReadOnlyList<RegistrationRef> Before { get; }

        internal RegistrationSpec(string localId, ScopeRef scope, string handlerId, string semanticVersion,
            IEnumerable<string>? sources, IEnumerable<RegistrationRef>? after, IEnumerable<RegistrationRef>? before)
        {
            LocalId = localId;
            Scope = scope;
            HandlerId = handlerId;
            SemanticVersion = semanticVersion;
            Sources = Array.AsReadOnly((sources ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal)
                .OrderBy(source => source, StringComparer.Ordinal).ToArray());
            After = Array.AsReadOnly((after ?? Array.Empty<RegistrationRef>()).ToArray());
            Before = Array.AsReadOnly((before ?? Array.Empty<RegistrationRef>()).ToArray());
        }
    }

    public sealed class HookDeclaration : RegistrationSpec
    {
        public HookDeclaration(string localId, ScopeRef scope, string handlerId, string semanticVersion,
            IEnumerable<string>? sources = null, IEnumerable<RegistrationRef>? after = null, IEnumerable<RegistrationRef>? before = null)
            : base(localId, scope, handlerId, semanticVersion, sources, after, before) { }
    }

    public sealed class HandlerSpec<TArgs> : RegistrationSpec
    {
        public HandlerSpec(string localId, ScopeRef scope, string semanticVersion)
            : base(localId, scope, localId, semanticVersion, null, null, null) { }
    }

    public sealed class ContributionSpec : RegistrationSpec
    {
        public ContributionSpec(string localId, ScopeRef scope, string handlerId, string semanticVersion,
            IEnumerable<string>? sources = null, IEnumerable<RegistrationRef>? after = null, IEnumerable<RegistrationRef>? before = null)
            : base(localId, scope, handlerId, semanticVersion, sources, after, before) { }
    }

    public abstract class RegistrationPoint
    {
        public string Id { get; }
        internal BusinessWindow? Window { get; set; }
        internal RegistrationPoint(string id) => Id = id;
    }

    public sealed class TransformPoint<TSnapshot, TChange> : RegistrationPoint
    {
        public TransformPoint(string id) : base(id) { }
    }

    public sealed class AppendPoint<TFact> : RegistrationPoint
    {
        public AppendPoint(string id) : base(id) { }
    }

    /// <summary>Core publishes its own built-in points. A provider publishes additional contribution points under its verified provider ID.</summary>
    public abstract class ContributionPoint : RegistrationPoint
    {
        public ProviderId? Publisher { get; }
        public string LocalId { get; }
        internal ContributionPoint(string id) : base(id) => LocalId = id;
        internal ContributionPoint(ProviderId publisher, string localId) : base(publisher.Value + "/" + localId)
        { Publisher = publisher; LocalId = localId; }
    }

    public sealed class ListPoint<T> : ContributionPoint
    {
        public ListPoint(string id) : base(id) { }
        public ListPoint(ProviderId publisher, string localId) : base(publisher, localId) { }
    }

    /// <summary>Each provider returns the replacement for the current value in this mechanism's declared order.</summary>
    public sealed class NumericPoint : ContributionPoint
    {
        public NumericPoint(string id) : base(id) { }
        public NumericPoint(ProviderId publisher, string localId) : base(publisher, localId) { }
    }

    /// <summary>A unique highest priority wins. A tied maximum retains the last resolved value for this scope and source.</summary>
    public sealed class ExclusivePoint<T> : ContributionPoint
    {
        public ExclusivePoint(string id) : base(id) { }
        public ExclusivePoint(ProviderId publisher, string localId) : base(publisher, localId) { }
    }

    public sealed class ExclusiveValue<T>
    {
        public T Value { get; }
        public CoreError? Conflict { get; }
        internal ExclusiveValue(T value, CoreError? conflict = null) { Value = value; Conflict = conflict; }
    }

    public sealed class RegistrationHandle
    {
        public ProviderId Provider { get; }
        /// <summary>Module that authored this revision. Equivalent declarations from sibling modules share its handle.</summary>
        public ModuleId Module { get; }
        public RegistrationKind Kind { get; }
        public string LocalId { get; }
        public ScopeRef Scope { get; }
        public Revision Revision { get; }
        internal object Lease { get; }

        internal RegistrationHandle(ProviderId provider, ModuleId module, RegistrationKind kind,
            string localId, ScopeRef scope, Revision revision, object lease)
        {
            Provider = provider; Module = module; Kind = kind; LocalId = localId;
            Scope = scope; Revision = revision; Lease = lease;
        }
    }

    public interface IRegistrationApi
    {
        // A point definition lives for the publishing module's runtime. Contributions themselves are scoped.
        Result<RegistrationHandle> RegisterContributionPoint(ContributionPoint point, string semanticVersion);
        Result<RegistrationHandle> UpdateContributionPoint(RegistrationHandle handle, Revision expected, string semanticVersion);
        // Only the mechanism owner supplies its baseline and decides when to resolve a published point.
        Result<IReadOnlyList<T>> ResolveList<T>(ListPoint<T> point, ScopeRef scope, string source);
        Result<decimal> ResolveNumeric(NumericPoint point, ScopeRef scope, string source, decimal baseline);
        Result<ExclusiveValue<T>> ResolveExclusive<T>(ExclusivePoint<T> point, ScopeRef scope, string source, T baseline);
        Result<RegistrationHandle> RegisterHook<TSnapshot, TChange>(HookDeclaration declaration,
            TransformPoint<TSnapshot, TChange> point, Func<TransformContext<TSnapshot>, Result<TChange>> transform);
        Result<RegistrationHandle> RegisterHook<TFact>(HookDeclaration declaration,
            AppendPoint<TFact> point, Func<FactContext<TFact>, Result<StepPlan>> append);
        Result<RegistrationHandle> RegisterHandler<TArgs>(HandlerSpec<TArgs> declaration,
            Func<StepContext<TArgs>, Result<Unit>> execute);
        Result<RegistrationHandle> RegisterList<T>(ContributionSpec declaration, ListPoint<T> point, T value);
        Result<RegistrationHandle> RegisterNumeric(ContributionSpec declaration, NumericPoint point,
            Func<decimal, Result<decimal>> replace);
        Result<RegistrationHandle> RegisterExclusive<T>(ContributionSpec declaration, ExclusivePoint<T> point, int priority, T value);
        Result<RegistrationHandle> UpdateRegistration(RegistrationHandle handle, Revision expected, RegistrationDefinition replacement);
        Result<Unit> Unregister(RegistrationHandle handle, Revision expected);
    }
}
