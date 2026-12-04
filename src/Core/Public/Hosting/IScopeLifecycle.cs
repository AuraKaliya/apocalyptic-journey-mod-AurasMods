using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Hosting
{
    public enum ScopeChangeKind { Opened, Closed }

    public sealed class ScopeChange
    {
        public ScopeRef Scope { get; }
        public ScopeRef? Parent { get; }
        public ScopeChangeKind Kind { get; }
        public string Source { get; }
        public IReadOnlyList<string> Tags { get; }
        public ScopeChange(ScopeRef scope, ScopeRef? parent, ScopeChangeKind kind)
            : this(scope, parent, kind, "", Array.Empty<string>()) { }
        public ScopeChange(ScopeRef scope, ScopeRef? parent, ScopeChangeKind kind, string source, IEnumerable<string> tags)
        {
            Scope = scope;
            Parent = parent;
            Kind = kind;
            Source = source;
            Tags = Array.AsReadOnly(tags.ToArray());
        }
    }

    /// <summary>Reads live host scopes. Initial notifications are ordered parent first, closures child first.</summary>
    public interface IScopeLifecycle
    {
        bool HasLocalPlayer { get; }
        OwnerRef LocalPlayer { get; }
        bool IsAuthority { get; }
        Result<IDisposable> Observe(Action<ScopeChange> listener);
        Result<IReadOnlyList<ScopeRef>> Find(ScopeKind kind, ScopeRef? parent, OwnerRef owner);
        Result<ScopeRef> OpenInteraction(ScopeRef parent, OwnerRef owner, string localId);
        Result<Unit> CloseInteraction(ScopeRef interaction);
    }
}
