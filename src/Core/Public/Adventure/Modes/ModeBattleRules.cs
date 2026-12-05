using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Adventure.Modes
{
    /// <summary>Optional additions to a normal victory chest. Each requested relic uses the receiver's native random reward and pending-item settlement.</summary>
    public sealed class ModeRelicReward
    {
        public int Count { get; }
        public IReadOnlyList<int> ExcludedRarities { get; }
        public IReadOnlyList<string> ExcludedDefinitions { get; }
        public ModeRelicReward(int count, IEnumerable<int>? excludedRarities=null, IEnumerable<string>? excludedDefinitions=null)
        {
            Count=count;
            ExcludedRarities=Array.AsReadOnly((excludedRarities??Array.Empty<int>()).Distinct().OrderBy(r=>r).ToArray());
            ExcludedDefinitions=Array.AsReadOnly((excludedDefinitions??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>Applies to newly initialized native enemies. 100 preserves native health; other percentages round to the nearest whole HP.</summary>
    public sealed class ModeBattleRules
    {
        public int EnemyInitialHealthPercent { get; }
        public ModeRelicReward? VictoryRelics { get; }
        public ModeBattleRules(int enemyInitialHealthPercent=100, ModeRelicReward? victoryRelics=null)
        {EnemyInitialHealthPercent=enemyInitialHealthPercent;VictoryRelics=victoryRelics;}
    }

    public sealed partial class ModeSpec
    {
        public ModeBattleRules? BattleRules { get; private set; }
        public ModeSpec WithBattleRules(ModeBattleRules rules)
        {
            var copy=(ModeSpec)MemberwiseClone();
            copy.BattleRules=rules??throw new ArgumentNullException(nameof(rules));
            return copy;
        }
    }

    public sealed partial class ModePlan
    {
        public ModeBattleRules? BattleRules=>Spec.BattleRules;
    }
}
