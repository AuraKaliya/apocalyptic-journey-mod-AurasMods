using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.Dll.Features.CustomCards;

internal enum CardArtworkAvailability { Unverified, Available, Unavailable }

internal sealed class CustomCardArtworkEntry
{
    internal string Key = "", Name = "";
    internal bool NativeIndexed, CurrentReference;
    internal readonly HashSet<string> CardIds = new(StringComparer.Ordinal);
    internal readonly HashSet<string> Aliases = new(StringComparer.OrdinalIgnoreCase);
    internal readonly HashSet<string> ReferencingSources = new(StringComparer.Ordinal);
    internal CardArtworkAvailability Availability;
    internal string Failure = "";
    internal string SourceLabel => NativeIndexed ? TextCatalog.Text("原生目录") : ReferencingSources.Count > 0 ? string.Join("、", ReferencingSources.OrderBy(s => s, StringComparer.Ordinal)) : CurrentReference ? TextCatalog.Text("当前作品引用") : TextCatalog.Text("来源待确认");
    internal bool Matches(string query) => string.IsNullOrWhiteSpace(query)
        || Key.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
        || Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
        || Aliases.Any(a => a.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
        || CardIds.Any(a => a.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
}

internal sealed class CustomCardArtworkSnapshot
{
    internal bool Ready;
    internal long Epoch;
    internal int NativeKeys, CardReferences;
    internal IReadOnlyList<CustomCardArtworkEntry> Entries = Array.Empty<CustomCardArtworkEntry>();
}
