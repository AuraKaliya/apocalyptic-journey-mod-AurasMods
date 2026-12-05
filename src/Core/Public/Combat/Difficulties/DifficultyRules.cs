using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Difficulties;

/// <summary>The in-game Hard selection and its saved copies supply the active stack count.</summary>
public enum DifficultyMoment { EnemySpawnBuff, EnemyActionBuff, SkillCooldownMultiplier, BurnCardEveryPersonalTurns, CardCostAddition, BattleEnergyMaximum, BattleOpeningField, PriorBattlesHealthLoss }

public sealed class DifficultyRule
{
    public string LocalId { get; }
    public string NativeDifficulty { get; }
    public DifficultyMoment Moment { get; }
    public int Amount { get; }
    public string? Buff { get; }
    public int PercentageLimit { get; }
    public string? LegacyCounter { get; }

    /// <param name="amount">Positive buff stacks per selected copy or the positive cooldown multiplier per copy.</param>
    public DifficultyRule(string localId, string nativeDifficulty, DifficultyMoment moment, int amount, string? buff = null)
        : this(localId,nativeDifficulty,moment,amount,buff,0,null) { }

    /// <summary>For prior-battle loss, amount is the percentage per previously accepted battle. The original provider may import its named native save counter once.</summary>
    public DifficultyRule(string localId,string nativeDifficulty,DifficultyMoment moment,int amount,string? buff,
        int percentageLimit,string? legacyCounter)
    { LocalId=localId; NativeDifficulty=nativeDifficulty; Moment=moment; Amount=amount; Buff=buff; PercentageLimit=percentageLimit; LegacyCounter=legacyCounter; }
}

/// <summary>Declarations are owned by the calling provider. Accepted original actions keep their captured declarations.</summary>
public interface IDifficultyApi
{
    Result<Revision> Register(DifficultyRule rule);
    Result<Revision> Update(DifficultyRule rule, Revision expected);
    Result<Unit> Withdraw(string localId, Revision expected);
}
