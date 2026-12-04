using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.State;

namespace Aura.Core.Api.Operations
{
    /// <summary>Stable keys for the ExpectedRevisions dictionary. Names and owners are encoded without delimiter ambiguity.</summary>
    public static class OperationTargets
    {
        public static string File(ProviderId provider, SystemFileId file) =>
            Key("file", provider.Value, file.Kind, file.Document, file.Owner.Kind.ToString(), file.Owner.Id);

        public static string Table<TRow>(TableTarget<TRow> target) =>
            Scoped("table", target.Key.Provider, target.Key.LocalId, target.Scope, target.Owner);

        public static string RandomPool(RandomStreamRef stream) =>
            Scoped("pool", stream.Provider, stream.Id, stream.Scope, stream.Owner);

        private static string Scoped(string kind, ProviderId provider, string id, ScopeRef scope, OwnerRef owner) =>
            Key(kind, provider.Value, id, scope.Kind.ToString(), scope.InstanceId, scope.Generation.ToString(CultureInfo.InvariantCulture),
                scope.Owner.Kind.ToString(), scope.Owner.Id, owner.Kind.ToString(), owner.Id);
        private static string Key(string kind, params string[] parts) => kind + "/" +
            string.Concat(parts.Select(s => s.Length.ToString(CultureInfo.InvariantCulture) + ":" + s));
    }

    public sealed class LocalActionSpec
    {
        public string LocalId { get; }
        public int Version { get; }
        public ScopeKind ScopeKind { get; }
        public string HandlerId { get; }
        public string? Target { get; }
        public LocalActionSpec(string localId, int version, ScopeKind scopeKind, string handlerId, string? target = null)
        { LocalId = localId; Version = version; ScopeKind = scopeKind; HandlerId = handlerId; Target = target; }
    }

    public sealed class LocalActionRegistration
    {
        public string Kind { get; }
        public int Version { get; }
        internal LocalActionRegistration(string kind, int version) { Kind = kind; Version = version; }
    }
}
