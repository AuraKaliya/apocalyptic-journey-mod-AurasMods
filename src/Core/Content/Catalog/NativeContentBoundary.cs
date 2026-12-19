#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Content.Catalog
{
    internal sealed class NativeDefinition
    {
        internal readonly ContentKind Kind;
        internal readonly string Id;
        internal readonly ContentSource Source;
        internal readonly string Provider;
        internal readonly IReadOnlyDictionary<string,string> Fields;
        internal NativeDefinition(ContentKind kind, string id, ContentSource source, string provider, IReadOnlyDictionary<string,string> fields)
        { Kind = kind; Id = id; Source = source; Provider = provider; Fields = ContentValues.Fields(fields); }
    }

    // Offline authors can query and dispose a catalog without resolving the game's tables.
    internal interface IGameContentBoundary : INativeContentBoundary
    {
        IReadOnlyList<Api.Hosting.ViewInspection> Inspect(Api.Hosting.ScopeKind scope,long revision);
        HashSet<string> EligibleCards(IEnumerable<string> ids);
        (bool?,bool?) Admission(ContentKind kind,string id,IReadOnlyDictionary<string,string> fields,HashSet<string>? eligible);
        void SetHistorical(string id,bool historical);
        void RefreshWorkListing(string id,bool admitted);
    }

    internal interface INativeContentBoundary
    {
        string Locale { get; }
        IEnumerable<NativeDefinition> Read(IEnumerable<ContentPackage> packages);
        bool Cached(ContentKind kind, string id);
        (bool? Visible,bool? ShopEligible) Admission(ContentKind kind, string id, IReadOnlyDictionary<string,string> fields);
        Result<Unit> Apply(ContentKind kind, string id, IReadOnlyDictionary<string,string>? original,
            IReadOnlyDictionary<string,string>? before, IReadOnlyDictionary<string,string>? after);
        void Close();
    }
}
