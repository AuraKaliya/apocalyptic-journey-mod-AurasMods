using System;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

public sealed class EndlessSeaModule : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var modes=session.GetService<IAdventureModeApi>();
        if(!modes.IsSuccess)return Result<Unit>.Failure(modes.Error);
        var scope=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);
        if(!scope.IsSuccess)return Result<Unit>.Failure(scope.Error);
        var spec=new ModeSpec("EndlessSea","无尽之海","Normal",Array.Empty<ModeSectionSpec>(),
            new[]{EndlessAbyssModule.ThemeDeck()}).WithExpedition(EndlessAbyssModule.Cycle);
        var registered=modes.Value.RegisterMode(scope.Value,spec);
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
