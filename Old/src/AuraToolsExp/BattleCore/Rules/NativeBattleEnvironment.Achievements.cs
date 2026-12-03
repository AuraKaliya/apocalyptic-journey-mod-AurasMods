using System;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private void UpdateNativeAchievement(string id, int value, int target) => UpdateNativeAchievement(state, adventure, id, value, target);

    internal static void UpdateNativeAchievement(SnapshotBuilder state, long role, string id, int value, int target)
    {
        var key = "account/gain/achievement_" + id;
        var account = state.Entities[role].Fields;
        var current = account.TryGetValue(key, out var progress) ? progress.AsInt32() : 0;
        if (account.TryGetValue("account/gain/" + id, out var legacy))
        {
            var oldProgress = legacy.AsInt32();
            if (progress == null || current != -999 && oldProgress == -999 || oldProgress > current)
                current = oldProgress;
        }
        var next = current == -999 ? current : Math.Max(current, Math.Min(target, Math.Max(0, value)));
        state.Entities[role] = state.Entities[role].WithField(key, StateValue.Int32(next));
    }

    private void RecordNativeFightWon()
    {
        if (!state.Entities[battle].Fields.ContainsKey("achievement/noCardUsedThisFight")) return;
        var cards = Cards(CardZoneKind.PermanentDeck).Count;
        if (cards < 6) UpdateNativeAchievement("small_deck", 1, 1);
        if (cards > 40) UpdateNativeAchievement("large_deck", 1, 1);
        if (Bool(battle, "achievement/noCardUsedThisFight")) UpdateNativeAchievement("win_without_card", 1, 1);

        var level = Field(battle, "fight/level").AsText();
        if (!level.StartsWith("level_", StringComparison.OrdinalIgnoreCase)) level = "level_" + level.TrimStart('*');
        var boss = level switch
        {
            "level_*0" or "level_0" => "boss_night_avatar",
            "level_10048" => "boss_holy_judgement",
            "level_10051" => "boss_hero_phase3",
            "level_10046" => "boss_demon_king",
            _ => null
        };
        if (boss != null) UpdateNativeAchievement(boss, 1, 1);
        Write(battle, "achievement/burnedCardsThisBattle", StateValue.Int32(0));
        Write(battle, "achievement/currentTurnPlayedCards", StateValue.Int32(0));
        Write(battle, "achievement/noCardUsedThisFight", StateValue.Boolean(true));
    }
}
