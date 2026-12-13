#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Content
{
    public enum ContentKind { Card, Role, CardPack, Buff, Relic, Blessing, Difficulty, Enemy, EnemyIntent, Map, Event, Keyword, Text, Career, Partner, Enchantment, BattlePartner=32 }
    public enum ContentSource { Game, Package, Registered, Unknown }
    public enum CatalogDeclarationKind { Definition, CardOverride, Resource }

    /// <summary>Native IDs and display names may change independently of this provider-owned identity.</summary>
    public readonly struct DefinitionId : IEquatable<DefinitionId>
    {
        public ProviderId Provider { get; }
        public ContentKind Kind { get; }
        public string LocalId { get; }
        public DefinitionId(ProviderId provider, ContentKind kind, string localId)
        { Provider = provider; Kind = kind; LocalId = localId; }
        public bool Equals(DefinitionId other) => Provider.Equals(other.Provider) && Kind == other.Kind && LocalId == other.LocalId;
        public override bool Equals(object? obj) => obj is DefinitionId other && Equals(other);
        public override int GetHashCode() => (Provider.GetHashCode() * 397 ^ (int)Kind) * 397 ^ (LocalId?.GetHashCode() ?? 0);
        public override string ToString() => Provider + "/" + Kind + "/" + LocalId;
    }

    public sealed class CatalogHandle
    {
        internal Guid Lease { get; }
        public ProviderId Provider { get; }
        public CatalogDeclarationKind Kind { get; }
        public string LocalId { get; }
        public Revision Revision { get; }
        internal CatalogHandle(Guid lease, ProviderId provider, CatalogDeclarationKind kind, string id, Revision revision)
        { Lease = lease; Provider = provider; Kind = kind; LocalId = id; Revision = revision; }
    }

    /// <summary>Names a row in the calling package's Data or Text folder, using the filename stem and original Id cell.</summary>
    public sealed class NativeTableRow
    {
        public string FileStem { get; }
        public string RowId { get; }
        public NativeTableRow(string fileStem, string rowId) { FileStem = fileStem; RowId = rowId; }
    }

    public sealed class ContentDefinition
    {
        public string LocalId { get; }
        public ContentKind Kind { get; }
        public NativeTableRow? PackageRow { get; }
        public IReadOnlyDictionary<string,string> Fields { get; }
        public IReadOnlyList<PublishedResourceRef> Requires { get; }
        /// <summary>Without a package row, cards receive a new provider-prefixed native ID. Other metadata stays in the content catalog.</summary>
        public ContentDefinition(string localId, ContentKind kind, IReadOnlyDictionary<string,string>? fields = null,
            NativeTableRow? packageRow = null, IEnumerable<PublishedResourceRef>? requires = null)
        {
            LocalId = localId; Kind = kind; PackageRow = packageRow;
            Fields = ContentValues.Fields(fields); Requires = ContentValues.References(requires);
        }
    }

    /// <summary>The last applied declaration for each field wins. A later update may remove fields by omitting them.</summary>
    public sealed class CardTableOverride
    {
        public string LocalId { get; }
        public string NativeId { get; }
        public IReadOnlyDictionary<string,string> Fields { get; }
        public CardTableOverride(string localId, string nativeId, IReadOnlyDictionary<string,string> fields)
        { LocalId = localId; NativeId = nativeId; Fields = ContentValues.Fields(fields); }
    }

    public sealed class ContentQuery
    {
        public ScopeRef Scope { get; }
        public ContentKind? Kind { get; }
        public ProviderId? Provider { get; }
        public string? Locale { get; }
        public string? NativeId { get; }
        public string? Pack { get; }
        public string? Type { get; }
        public string? Rarity { get; }
        public bool? Visible { get; }
        public ContentQuery(ScopeRef scope, ContentKind? kind = null, ProviderId? provider = null,
            string? locale = null, string? nativeId = null, string? pack = null, string? type = null, string? rarity = null,
            bool? visible = null)
        { Scope = scope; Kind = kind; Provider = provider; Locale = locale; NativeId = nativeId;
            Pack = pack; Type = type; Rarity = rarity; Visible = visible; }
    }

    public sealed class ContentSnapshot
    {
        public DefinitionId Id { get; }
        public string? NativeId { get; }
        public ContentSource Source { get; }
        public Version? PackageVersion { get; }
        public Revision Revision { get; }
        public string Locale { get; }
        public string Name { get; }
        public string Description { get; }
        public IReadOnlyDictionary<string,string> Baseline { get; }
        public IReadOnlyDictionary<string,string> Effective { get; }
        public IReadOnlyDictionary<string,string> FieldSources { get; }
        public bool IsAvailable { get; }
        public string? UnavailableReason { get; }
        /// <summary>Null when the player's profile or the corresponding native query is unavailable.</summary>
        public bool? IsVisible { get; }
        public bool? EligibleForShopPool { get; }
        /// <summary>For a CardPack row, the local player's active native selection. Null for other rows or before the profile is ready.</summary>
        public bool? IsLocalPackEnabled { get; }
        internal ContentSnapshot(DefinitionId id, string? nativeId, ContentSource source, Version? version, Revision revision,
            string locale, IReadOnlyDictionary<string,string> baseline, IReadOnlyDictionary<string,string> fields,
            IReadOnlyDictionary<string,string> owners, bool available, string? reason, bool? visible, bool? eligible,
            bool? localPackEnabled = null)
        {
            Id = id; NativeId = nativeId; Source = source; PackageVersion = version; Revision = revision; Locale = locale;
            Baseline = ContentValues.Fields(baseline); Effective = ContentValues.Fields(fields); FieldSources = ContentValues.Fields(owners);
            Name = Localize("Name"); Description = Localize("Description"); IsAvailable = available; UnavailableReason = reason;
            IsVisible = visible; EligibleForShopPool = eligible; IsLocalPackEnabled = localPackEnabled;
        }
        public string Localize(string field)
        {
            string value = Effective.TryGetValue(field + "_" + Locale,out var localized) ? localized :
                Effective.TryGetValue(field,out var fallback) ? fallback : string.Empty;
            return value.Replace("\r\n","\n").Replace("\r","\n").Replace("\\r\\n","\n").Replace("\\n","\n").Replace("\\r","\n");
        }
    }

    public sealed class ContentList
    {
        public Revision Revision { get; }
        public IReadOnlyList<ContentSnapshot> Rows { get; }
        internal ContentList(Revision revision, IEnumerable<ContentSnapshot> rows)
        { Revision = revision; Rows = Array.AsReadOnly(rows.ToArray()); }
    }

    /// <summary>Provider-owned legacy identities and fixed adventure grants, held for the registering session.</summary>
    public interface IAdventureContentApi
    {
        Result<Unit> RegisterAdventureContent(IEnumerable<string> retiredCards,IEnumerable<string> permanentBlessings);
    }

    public interface IContentApi
    {
        Result<CatalogHandle> RegisterContent(ContentDefinition definition);
        Result<CatalogHandle> UpdateContent(CatalogHandle handle, Revision expected, ContentDefinition definition);
        Result<CatalogHandle> SetCardTable(CardTableOverride declaration, Revision? expectedCatalog = null);
        Result<CatalogHandle> UpdateCardOverride(CatalogHandle handle, Revision expected, CardTableOverride replacement);
        Result<Unit> Unregister(CatalogHandle handle, Revision expected);
        Result<ContentSnapshot> ResolveContent(DefinitionId id, ScopeRef scope, string? locale = null);
        Result<ContentSnapshot> ResolveNative(ContentKind kind, string nativeId, ScopeRef scope, string? locale = null);
        Result<ContentList> GetCardTable(ContentQuery query);
        Result<ContentList> ListContributions(ContentQuery query);
        Result<IDisposable> Observe(ContentQuery query, Action<ContentList> onChange);
    }

    internal static class ContentValues
    {
        internal static IReadOnlyDictionary<string,string> Fields(IReadOnlyDictionary<string,string>? source) =>
            new ReadOnlyDictionary<string,string>(source?.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal)
                ?? new Dictionary<string,string>(StringComparer.Ordinal));
        internal static IReadOnlyList<PublishedResourceRef> References(IEnumerable<PublishedResourceRef>? source) =>
            Array.AsReadOnly((source ?? Array.Empty<PublishedResourceRef>()).Distinct().OrderBy(x => x.Id.ToString(), StringComparer.Ordinal)
                .ThenBy(x => x.Version).ThenBy(x => x.Sha256, StringComparer.Ordinal).ToArray());
    }
}
