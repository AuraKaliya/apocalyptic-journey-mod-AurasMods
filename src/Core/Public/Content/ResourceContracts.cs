#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Content
{
    public enum ResourceSyncPolicy { SyncFromHost, SyncFromAllMembers }
    public enum ResourceKind { Image, Skin, Audio, Video, Text, CardDefinition, CardEffect, AuthoredCard, Other, PixelEmoji }

    public readonly struct ResourceId : IEquatable<ResourceId>
    {
        public ProviderId Provider { get; }
        public string LocalId { get; }
        public ResourceId(ProviderId provider, string localId) { Provider = provider; LocalId = localId; }
        public bool Equals(ResourceId other) => Provider.Equals(other.Provider) && LocalId == other.LocalId;
        public override bool Equals(object? obj) => obj is ResourceId other && Equals(other);
        public override int GetHashCode() => Provider.GetHashCode() * 397 ^ (LocalId?.GetHashCode() ?? 0);
        public override string ToString() => Provider + "/" + LocalId;
        public static bool TryParse(string text, out ResourceId id)
        {
            id = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Split('/');
            if (parts.Length != 2 || parts.Any(p => string.IsNullOrWhiteSpace(p) || p != p.Trim())) return false;
            id = new ResourceId(new ProviderId(parts[0]), parts[1]);
            return true;
        }
    }

    public readonly struct PublishedResourceRef : IEquatable<PublishedResourceRef>
    {
        public ResourceId Id { get; }
        public Version Version { get; }
        public string Sha256 { get; }
        public PublishedResourceRef(ResourceId id, Version version, string sha256)
        { Id = id; Version = version; Sha256 = sha256?.ToLowerInvariant() ?? string.Empty; }
        public bool Equals(PublishedResourceRef other) => Id.Equals(other.Id) && Equals(Version, other.Version) && Sha256 == other.Sha256;
        public override bool Equals(object? obj) => obj is PublishedResourceRef other && Equals(other);
        public override int GetHashCode() => (Id.GetHashCode() * 397 ^ (Version?.GetHashCode() ?? 0)) * 397 ^ (Sha256?.GetHashCode() ?? 0);
        public override string ToString() => Id + "@" + Version + "#" + Sha256;
    }

    /// <summary>PackagePath must identify an immutable resource entry of the calling provider's verified package.</summary>
    public sealed class ResourceDescriptor
    {
        public string LocalId { get; }
        public ResourceKind Kind { get; }
        public Version Version { get; }
        public string PackagePath { get; }
        public string Sha256 { get; }
        public ResourceSyncPolicy Policy { get; }
        public IReadOnlyList<PublishedResourceRef> Dependencies { get; }
        public ResourceDescriptor(string localId, ResourceKind kind, Version version, string packagePath, string sha256,
            ResourceSyncPolicy policy, IEnumerable<PublishedResourceRef>? dependencies = null)
        { LocalId = localId; Kind = kind; Version = version; PackagePath = packagePath; Sha256 = sha256?.ToLowerInvariant() ?? string.Empty;
            Policy = policy; Dependencies = ContentValues.References(dependencies); }
    }

    public sealed class PublishedResource
    {
        public PublishedResourceRef Identity { get; }
        public ResourceDescriptor Descriptor { get; }
        public long ByteLength { get; }
        /// <summary>Installed MOD version that first published these immutable release bytes and metadata.</summary>
        public Version ProviderVersion { get; }
        internal PublishedResource(PublishedResourceRef identity, ResourceDescriptor descriptor, long size, Version providerVersion)
        { Identity = identity; Descriptor = descriptor; ByteLength = size; ProviderVersion = providerVersion; }
    }

    public sealed class PublishedResourceManifest
    {
        public Revision Revision { get; }
        public IReadOnlyList<PublishedResource> Entries { get; }
        public IReadOnlyDictionary<ResourceId,CoreError> Unavailable { get; }
        internal PublishedResourceManifest(Revision revision, IEnumerable<PublishedResource> entries, IDictionary<ResourceId,CoreError> unavailable)
        { Revision = revision; Entries = Array.AsReadOnly(entries.ToArray());
            Unavailable = new System.Collections.ObjectModel.ReadOnlyDictionary<ResourceId,CoreError>(new Dictionary<ResourceId,CoreError>(unavailable)); }
    }

    public interface IResourceApi
    {
        Result<CatalogHandle> RegisterResource(ResourceDescriptor descriptor);
        Result<CatalogHandle> UpdateResource(CatalogHandle handle, Revision expected, ResourceDescriptor descriptor);
        Result<Unit> Unregister(CatalogHandle handle, Revision expected);
        Result<PublishedResource> ResolveResource(ResourceId id, ScopeRef scope);
        Result<PublishedResource> ResolveResource(PublishedResourceRef reference, ScopeRef scope);
        Result<byte[]> ReadPublished(PublishedResourceRef reference, ScopeRef scope);
        Result<PublishedResourceManifest> GetPublishedManifest(ScopeRef scope);
    }
}
