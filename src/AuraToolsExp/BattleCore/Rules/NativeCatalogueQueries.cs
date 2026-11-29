using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeCatalogueQueries
{
    public static IEnumerable<JObject> Cards(IEnumerable<JObject> definitions, IEnumerable<string> enabledPacks, IEnumerable<string> unlocks,
        bool onlinePackEnabled, CultureInfo culture, bool byRarity, string? minimum, string? maximum)
    {
        var packs = new HashSet<string>(enabledPacks, StringComparer.OrdinalIgnoreCase);
        var unlocked = new HashSet<string>(unlocks, StringComparer.Ordinal);
        if (!onlinePackEnabled) packs.Remove("cardpack_13");
        foreach (var row in definitions.Where(d => (string?)d["type"] == "Card").OrderBy(d => (int)d["ordinal"]!))
        {
            var fields = row["fields"]!;
            if (byRarity)
            {
                if (fields["Rarity"] == null) throw new KeyNotFoundException("Rarity");
                var rarity = NativeCombatNumbers.TextToInt((string?)fields["Rarity"], culture);
                if (rarity < NativeCombatNumbers.TextToInt(minimum, culture) || rarity > NativeCombatNumbers.TextToInt(maximum, culture) ||
                    (bool)row["locked"]! && !unlocked.Contains((string)row["id"]!)) continue;
            }
            var pack = (string?)fields["PackBelong"]; if (string.IsNullOrWhiteSpace(pack)) pack = "cardpack_1";
            if (packs.Contains(pack!.Trim())) yield return row;
        }
    }
}
