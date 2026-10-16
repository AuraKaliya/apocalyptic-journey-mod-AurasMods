using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace AuraToolsExp.Dll.Infrastructure;

/// <summary>Product-owned UI messages. IDs, paths, user input and saved content remain unchanged.</summary>
internal static class AuraToolsText
{
    private static readonly Regex ValuePlaceholder = new(@"\{(\d+)(?:,(-?\d+))?(?::([^{}]+))?\}", RegexOptions.CultureInvariant);
    private static IReadOnlyDictionary<string, Dictionary<string, string>> aliases =
        new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
    private static Func<string> currentLanguage = () => "zh-Hans";

    internal static string CurrentLocale => (currentLanguage() ?? "zh-Hans").Replace('_', '-');

    internal static void Load(string path, Func<string> language)
    {
        var document = JsonConvert.DeserializeObject<Catalog>(File.ReadAllText(path))
            ?? throw new InvalidDataException("AuraTools localization catalog is empty.");
        if (document.SchemaVersion != 1) throw new InvalidDataException("Unsupported AuraTools localization schema.");
        var index = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var pair in document.Entries.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            if (!pair.Value.TryGetValue("zh-Hans", out var source) || string.IsNullOrWhiteSpace(source)
                || !pair.Value.TryGetValue("en", out var english) || string.IsNullOrWhiteSpace(english))
                throw new InvalidDataException("Incomplete AuraTools translation: " + pair.Key);
            if (!index.ContainsKey(source)) index[source] = pair.Value;
        }
        foreach (var pair in document.Entries.OrderBy(item => item.Key, StringComparer.Ordinal))
            foreach (var value in pair.Value.Values)
                if (!string.IsNullOrWhiteSpace(value) && !index.ContainsKey(value)) index[value] = pair.Value;
        aliases = index;
        currentLanguage = language ?? throw new ArgumentNullException(nameof(language));
    }

    internal static string Text(string source, params object?[] values)
    {
        var template = source ?? "";
        if (aliases.TryGetValue(template, out var entry))
        {
            var locale = CurrentLocale;
            var key = locale.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en"
                : locale.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? "ja"
                : locale.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) || locale.Equals("zh-HK", StringComparison.OrdinalIgnoreCase)
                    || locale.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase) ? "zh-Hant" : "zh-Hans";
            template = entry.TryGetValue(key, out var localized) && !string.IsNullOrWhiteSpace(localized)
                ? localized : entry["zh-Hans"];
        }
        return ValuePlaceholder.Replace(template, match =>
        {
            var index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (index >= values.Length) return match.Value;
            var value = values[index];
            var text = value is IFormattable formatted
                ? formatted.ToString(match.Groups[3].Success ? match.Groups[3].Value : null, CultureInfo.InvariantCulture)
                : value?.ToString() ?? "";
            if (!match.Groups[2].Success) return text;
            var width = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            return width < 0 ? text.PadRight(-width) : text.PadLeft(width);
        });
    }

    private sealed class Catalog
    {
        [JsonProperty("schemaVersion")] public int SchemaVersion { get; set; }
        [JsonProperty("entries")] public Dictionary<string, Dictionary<string, string>> Entries { get; set; } = new();
    }
}
