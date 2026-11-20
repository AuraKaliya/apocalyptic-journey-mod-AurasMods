using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsBattleProbe;

internal sealed class OrdinaryReleaseFixture
{
    internal const string BaselineLevel = "level_10007";
    internal const string EvergreenLevel = "level_10008";
    internal const string Evergreen = "buff_evergreen";
    internal const string EvergreenIntent = "enemycard_NeverDead";
    internal const string DrawCardVariant = "card-3";
    internal const string DrawCard = "card_3";

    internal static OrdinaryReleaseFixture Resolve(string level, string? variant = null) => (level, variant) switch
    {
        (BaselineLevel, null or DrawCardVariant) => new OrdinaryReleaseFixture(level, variant, "enemy_10054", "enemy_10054"),
        (EvergreenLevel, null) => new OrdinaryReleaseFixture(level, variant, "enemy_10004"),
        _ => throw new NotSupportedException("Unreviewed ordinary combat fixture: " + level + "/" + variant)
    };

    private OrdinaryReleaseFixture(string level, string? variant, params string[] enemies)
    {
        Level = level;
        Variant = variant;
        Enemies = enemies;
        var deck = Enumerable.Range(0, 12).Select(index => index % 2 == 0 ? "card_1" : "card_2").ToArray();
        if (HasDrawCard) deck[11] = DrawCard;
        PermanentDeck = Array.AsReadOnly(deck);
    }

    internal string Level { get; }
    internal string? Variant { get; }
    internal IReadOnlyList<string> Enemies { get; }
    internal IReadOnlyList<string> PermanentDeck { get; }
    internal bool HasEvergreen => Level == EvergreenLevel;
    internal bool HasDrawCard => Variant == DrawCardVariant;
}
