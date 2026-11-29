using System;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class NativeEnemyStats
{
    internal NativeEnemyStats(int attack, int defence, int maxHp, int actions)
    { Attack = attack; Defence = defence; MaxHp = maxHp; Actions = actions; }
    public int Attack { get; }
    public int Defence { get; }
    public int MaxHp { get; }
    public int Actions { get; }
}

/// <summary>The numerical part of Enemy.Init in build 25641160, before Status.Init/entry triggers.</summary>
public static class NativeEnemyGrowth
{
    public static NativeEnemyStats Compute(int printedAttack, int printedDefence, int printedHp, int actions,
        float positive, float extraHp, int adventureLevel, int playerCount,
        int extraAttackPercent, int extraHpPercent, int lateHpPercent,
        float adjustedGrowthCount, float debugAttackMultiplier = 1, float debugHpMultiplier = 1)
    {
        Finite(positive); Finite(extraHp); Finite(adjustedGrowthCount); Finite(debugAttackMultiplier); Finite(debugHpMultiplier);
        // Match native conv.r4 and conv.i4 boundaries while retaining Mono's
        // extended arithmetic between them. Preview helpers use different rounding.
        var attack = Truncate((double)(float)Truncate((double)(float)printedAttack * ((double)positive * .4f + .6f)) * (1d + (double)(float)extraAttackPercent / 100d));
        var defence = Truncate((double)(float)printedDefence * ((double)positive * .5f + .5f) * (float)Math.Max(playerCount, 1));
        var hp = Truncate((double)(float)printedHp * ((double)positive + .2f) * (1d + (double)(float)extraHpPercent / 100d));
        if (hp <= 10) hp = 10;
        hp = Truncate((double)(float)hp * extraHp);
        hp = Truncate((double)(float)hp * (1d + (double)adjustedGrowthCount * .3f));
        if (adventureLevel >= 18) hp = Truncate((double)(float)hp * ((double)(float)lateHpPercent + 100d) / 100d);
        attack = Truncate((double)(float)attack * (1d + (double)adjustedGrowthCount * .2f));
        defence = Truncate((double)(float)defence * (1d + (double)adjustedGrowthCount * .2f));
        attack = Math.Max(0, Round((float)((double)(float)attack * debugAttackMultiplier)));
        hp = Math.Max(1, Round((float)((double)(float)hp * debugHpMultiplier)));
        return new NativeEnemyStats(attack, defence, hp, actions);
    }

    public static int GrowthCount(int adventureLevel, int enemyLevel) => enemyLevel == 4 ? 0 : unchecked((adventureLevel - 1) / 12 - enemyLevel + 1);

    public static float MapPositive(int level, int difficulty)
    {
        var logarithm = (float)Math.Log((float)unchecked(difficulty + 4), 5f);
        // Match Mono's extended arithmetic between conv.r4 and the Single return.
        return (float)(((double)(float)(level / 6) * .4f + 1d) * (float)Truncate(logarithm) *
            ((double)(float)level * (1d + (double)(float)level / 25f) * .04f + 1d));
    }

    private static void Finite(float value)
    { if (float.IsNaN(value) || float.IsInfinity(value)) throw new NotSupportedException("Non-finite enemy growth input."); }
    private static int Truncate(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) throw new NotSupportedException("Non-finite enemy growth input.");
        if ((double)value < int.MinValue || (double)value > int.MaxValue) throw new NotSupportedException("Native float-to-int overflow is not portable.");
        return (int)value;
    }
    private static int Round(float value) => Truncate((float)Math.Round(value, MidpointRounding.ToEven));
}
