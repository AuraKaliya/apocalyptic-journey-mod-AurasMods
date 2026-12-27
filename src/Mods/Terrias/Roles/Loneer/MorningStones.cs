using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private const int InitialBlackCapacity = 9;
    private const int InitialClockCapacity = 12;
    private const int MinimumClockCapacity = 6;
    private const string PrayerPouchCap = "PrayerPouchCap";
    private const string ReducedClockCap = "ReducedClockCap";
    private const string ClockLevel = "ObservedClockLevel";
    private const string ClockTickInProgress = "ClockTickInProgress";

    private static void OpenMorningPassives(ICareerBoardTurn turn)
    {
        if (!turn.HasCareer || turn.ReadBattleValue("MorningPassivesOpened") != 0) return;
        turn.SetBattleValue("MorningPassivesOpened", 1);
        GrantOpeningBuff(turn, Clock, InitialClockCapacity, ReducedClockCap);
        ClockGranted(turn);
        GrantOpeningBuff(turn, Pouch, InitialBlackCapacity, PrayerPouchCap);
        QueueOpeningGuidance(turn);
    }

    private static void GrantOpeningBuff(ICareerBoardTurn turn, string buff, int amount, string retainedCap)
    {
        if (!turn.HasBuff(buff))
        {
            int retained = turn.ReadBattleValue(retainedCap);
            turn.SetBuffLevel(buff, retained > 0 ? Math.Min(amount, retained) : amount, true);
        }
        RestoreMorningCap(turn, buff, retainedCap);
        int capacity = ((ICareerBuffLimits)turn).BuffCap(buff);
        if (capacity > 0) turn.SetBuffLevel(buff, Math.Min(amount, capacity), true);
    }

    private static IReadOnlyList<RandomCandidate> StoneWeights(int black, int white)
    {
        var stones = new List<RandomCandidate>(2);
        if (black > 0) stones.Add(new RandomCandidate("black", (uint)black));
        if (white > 0) stones.Add(new RandomCandidate("white", (uint)white));
        return stones;
    }

    private void DrawCareerStone(ICareerBoardTurn turn)
    {
        // A completed draw always leaves one white stone in the career pouch. Its black count
        // is the live buff level, including changes made by other effects on this player.
        int black = turn.Buff(Pouch);
        bool white = turn.DrawRandom("CareerStone", StoneWeights(black, 1)) == "white";
        if (!white)
        {
            turn.SetBuffLevel(Pouch, black - 1, true);
            Starlight(turn, 1);
            if (turn.HasCareer) TickClock(turn);
            return;
        }

        Starlight(turn, black);
        int capacity = ((ICareerBuffLimits)turn).BuffCap(Pouch);
        if (capacity > 0) turn.SetBuffLevel(Pouch, capacity, true);
        if (turn.HasCareer) QueueNaturalMorning(turn);
    }

    private static void ReducePrayerPouch(ICareerBoardTurn turn)
    {
        int capacity = ((ICareerBuffLimits)turn).ReduceBuffCap(Pouch, 2);
        if (capacity == 0)
        {
            int prior = turn.ReadBattleValue(PrayerPouchCap);
            capacity = Math.Max(1, (prior > 0 ? prior : InitialBlackCapacity) - 2);
        }
        turn.SetBattleValue(PrayerPouchCap, capacity);
    }

    private static void RestoreMorningCap(ICareerBoardTurn turn, string buff, string key)
    {
        int retained = turn.ReadBattleValue(key);
        if (retained == 0) return;
        var limits = (ICareerBuffLimits)turn;
        int capacity = limits.BuffCap(buff);
        if (capacity > retained) limits.ReduceBuffCap(buff, capacity - retained);
    }

    private static void ClockGranted(ICareerBoardTurn turn)
    {
        RestoreMorningCap(turn, Clock, ReducedClockCap);
        turn.SetBattleValue(ClockLevel, turn.Buff(Clock));
        ShowClock(turn);
    }

    private void TickClock(ICareerBoardTurn turn)
    {
        int level = turn.Buff(Clock);
        if (level <= 0) return;
        turn.SetBattleValue(ClockLevel, level);
        // Resolve our own synchronous change in the original paid effect, including any
        // familiar reward which must wait for its departure data. Other writers use BuffChanged.
        turn.SetBattleValue(ClockTickInProgress, 1);
        try { turn.SetBuffLevel(Clock, level - 1, true); }
        finally { turn.SetBattleValue(ClockTickInProgress, 0); }
        ObserveClock(turn);
    }

    private void ObserveClock(ICareerBoardTurn turn)
    {
        if (!turn.HasBuff(Clock)) return;
        int prior = turn.ReadBattleValue(ClockLevel);
        int current = turn.Buff(Clock);
        if (current == prior) return;
        // Native writes notify synchronously. Consume this transition before refilling the buff.
        turn.SetBattleValue(ClockLevel, current);
        if (prior > 0 && current == 0)
        {
            // Keep the published clock floor of six across successive resets.
            int capacity = ((ICareerBuffLimits)turn).ReduceBuffCap(Clock, 1, MinimumClockCapacity);
            if (capacity > 0)
            {
                turn.SetBattleValue(ReducedClockCap, capacity);
                turn.SetBuffLevel(Clock, capacity, true);
                int restored = turn.Buff(Clock);
                turn.SetBattleValue(ClockLevel, restored);
                Starlight(turn, restored);
            }
        }
        ShowClock(turn);
    }

    private static void ShowClock(ICareerBoardTurn turn)
    {
        int capacity = ((ICareerBuffLimits)turn).BuffCap(Clock);
        turn.WriteText(ClockKey, capacity > 0 ? turn.Buff(Clock) + "/" + capacity : "");
    }

    private static void RefillRelicPouch(ICareerBoardTurn turn)
    {
        turn.SetBattleValue("RelicBlack", InitialBlackCapacity);
        turn.SetBattleValue("RelicWhite", 1);
        Exact(turn, RelicPouch, InitialBlackCapacity);
    }

    private static void OpenRelicPouch(ICareerBoardTurn turn)
    {
        turn.SetBattleValue("RelicRefills", turn.HasCareer ? 1 : 0);
        turn.SetBattleValue("RelicBlack", turn.Buff(RelicPouch));
        turn.SetBattleValue("RelicWhite", 1);
    }

    private void DrawRelicStone(ICareerBoardTurn turn)
    {
        int black = turn.ReadBattleValue("RelicBlack");
        int white = turn.ReadBattleValue("RelicWhite");
        if (black + white == 0)
        {
            if (turn.ReadBattleValue("RelicRefills") == 0) { turn.RemoveBuff(RelicPouch); return; }
            RefillRelicPouch(turn);
            black = InitialBlackCapacity;
            white = 1;
        }
        bool drewWhite = turn.DrawRandom("RelicStone", StoneWeights(black, white)) == "white";
        if (drewWhite) --white;
        else --black;
        turn.SetBattleValue("RelicWhite", white);
        turn.SetBattleValue("RelicBlack", black);
        turn.SetBuffLevel(RelicPouch, black, true);
        Starlight(turn, drewWhite ? black : 1);
        if (white + black != 0) return;
        if (turn.ReadBattleValue("RelicRefills") != 0) RefillRelicPouch(turn);
        else turn.RemoveBuff(RelicPouch);
    }
}
