using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Difficulties;

/// <summary>The in-game Hard selection and its saved copies supply the active stack count.</summary>
public enum DifficultyMoment { EnemySpawnBuff, EnemyActionBuff, SkillCooldownMultiplier, BurnCardEveryPersonalTurns, CardCostAddition, BattleEnergyMaximum, BattleOpeningField }

public sealed class DifficultyRule
{
    public string LocalId { get; }
    public string NativeDifficulty { get; }
    public DifficultyMoment Moment { get; }
    public int Amount { get; }
    public string? Buff { get; }

    /// <param name="amount">Positive buff stacks per selected copy or the positive cooldown multiplier per copy.</param>
    public DifficultyRule(string localId, string nativeDifficulty, DifficultyMoment moment, int amount, string? buff = null)
    { LocalId = localId; NativeDifficulty = nativeDifficulty; Moment = moment; Amount = amount; Buff = buff; }
}

/// <summary>Declarations are owned by the calling provider. Accepted original actions keep their captured declarations.</summary>
public interface IDifficultyApi
{
    Result<Revision> Register(DifficultyRule rule);
    Result<Revision> Update(DifficultyRule rule, Revision expected);
    Result<Unit> Withdraw(string localId, Revision expected);
}
