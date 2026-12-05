using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

public sealed class NativeDifficulties : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var api=session.GetService<IDifficultyApi>();
        if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        foreach(var rule in new[]{
            new DifficultyRule("WhiteRadianceCourt","Terrias_terrias_white_radiance_court",DifficultyMoment.EnemyActionBuff,1,"Terrias_terrias_solar_radiance"),
            new DifficultyRule("Rebirth","Terrias_terrias_rebirth",DifficultyMoment.EnemySpawnBuff,50,"buff_rebirth"),
            new DifficultyRule("StagnantWater","Terrias_terrias_other_dimension_stagnant_water",DifficultyMoment.SkillCooldownMultiplier,2),
            new DifficultyRule("BlackSun","Terrias_terrias_black_sun_calamity",DifficultyMoment.BurnCardEveryPersonalTurns,5),
            new DifficultyRule("DimmedCost","Terrias_terrias_morning_star_dimmed",DifficultyMoment.CardCostAddition,1),
            new DifficultyRule("DimmedEnergy","Terrias_terrias_morning_star_dimmed",DifficultyMoment.BattleEnergyMaximum,1)})
        {
            var saved=api.Value.Register(rule);if(!saved.IsSuccess)return Result<Unit>.Failure(saved.Error);
        }
        return Result<Unit>.Success(Unit.Value);
    }
    public void Deactivate(ModuleStopReason reason){}
}
