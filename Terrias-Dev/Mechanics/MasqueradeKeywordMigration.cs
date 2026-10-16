using System;
using System.Collections.Generic;
using System.Linq;
using Terrias.Dll.Infrastructure;

namespace Terrias.Dll.Mechanics;

/// <summary>Upgrades saved v1 cards once, preserving other tags and later deliberate edits.</summary>
public static class MasqueradeKeywordMigration
{
    public const string Marker = "TerriasMasqueradeKeywordsV2";

    public static void Apply(IDictionary<string, string> vars, string baseTags, Action<string[]> addTags)
    {
        if (DictionaryUtil.Get(vars, Marker) == "1") return;
        var missing = new[] { MasqueradeIds.FacesTag, MasqueradeIds.SelvesTag }
            .Where(tag => DictionaryUtil.ContainsToken(baseTags, tag)
                && !DictionaryUtil.ContainsToken(DictionaryUtil.Get(vars, "Tag"), tag)).ToArray();
        if (missing.Length > 0) addTags(missing);
        vars[Marker] = "1";
    }
}
