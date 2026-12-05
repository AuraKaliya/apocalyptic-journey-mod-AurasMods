using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

public sealed class DifficultyFields : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var api=session.GetService<IDifficultyApi>();if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        var world=session.GetService<ICareerWorldApi>();if(!world.IsSuccess)return Result<Unit>.Failure(world.Error);
        if(world.Value is not IAmbientFieldApi ambient)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"轮回花庭需要原场地回合机制。");
        const string garden="Terrias_terrias_samsara_garden";
        var source=ambient.RegisterAmbientField(garden,"1",5,new CareerFieldEffects(5,"buff_rebirth",30));
        if(!source.IsSuccess)return Result<Unit>.Failure(source.Error);
        var solar=api.Value.Register(new DifficultyRule("ScorchedWorld",NativeDifficulties.HardRow("terrias_scorched_world"),DifficultyMoment.BattleOpeningField,1,"Terrias_terrias_scorching_canopy"));
        if(!solar.IsSuccess)return Result<Unit>.Failure(solar.Error);
        var samsara=api.Value.Register(new DifficultyRule("SamsaraGarden",NativeDifficulties.HardRow("terrias_samsara_garden"),DifficultyMoment.BattleOpeningField,1,garden));
        return samsara.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(samsara.Error);
    }
    public void Deactivate(ModuleStopReason reason){}
}
