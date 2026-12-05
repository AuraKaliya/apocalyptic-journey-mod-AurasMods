using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

public sealed class AbyssalShock : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var api=session.GetService<IDifficultyApi>();
        if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        if(api.Value is not IBoundaryDifficultyApi bound)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"深渊震荡需要地图关口与原资产结算。");
        var registered=bound.RegisterBoundary(new BoundaryDifficulty("AbyssalShock","1",NativeDifficulties.HardRow("terrias_abyssal_shock"),6,
            "Fragmented",2,30,"Terrias_Hard_AbyssalShock_AppliedBoundaries","TerriasHard_AbyssalShockHpStacks"));
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
