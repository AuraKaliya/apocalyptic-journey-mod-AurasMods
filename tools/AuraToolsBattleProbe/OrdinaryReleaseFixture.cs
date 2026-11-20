using System;
using System.Collections.Generic;

namespace AuraToolsBattleProbe;

internal sealed class OrdinaryReleaseFixture
{
    internal const string BaselineLevel = "level_10007";
    internal const string EvergreenLevel = "level_10008";
    internal const string Evergreen = "buff_evergreen";
    internal const string EvergreenIntent = "enemycard_NeverDead";

    internal static OrdinaryReleaseFixture ForLevel(string level) => level switch
    {
        BaselineLevel => new OrdinaryReleaseFixture(level, "enemy_10054", "enemy_10054"),
        EvergreenLevel => new OrdinaryReleaseFixture(level, "enemy_10004"),
        _ => throw new NotSupportedException("Unreviewed ordinary combat fixture: " + level)
    };

    private OrdinaryReleaseFixture(string level, params string[] enemies)
    {
        Level = level;
        Enemies = enemies;
    }

    internal string Level { get; }
    internal IReadOnlyList<string> Enemies { get; }
    internal bool HasEvergreen => Level == EvergreenLevel;
}
