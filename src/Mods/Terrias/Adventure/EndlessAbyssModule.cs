using System;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

public sealed class EndlessAbyssModule : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var modes=session.GetService<IAdventureModeApi>();if(!modes.IsSuccess)return Result<Unit>.Failure(modes.Error);
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var legacy=new ExpeditionLegacySource("Terrias_EndlessSea","TerriasEndlessSea","Terrias_EndlessAbyssEvacuation");
        var registered=modes.Value.RegisterMode(runtime.Value,new ModeSpec("EndlessAbyss","无尽深渊","Normal",Array.Empty<ModeSectionSpec>(),new[]{EndlessExpedition.ThemeDeck()}).WithExpedition(EndlessExpedition.Cycle.WithLegacy(legacy)));
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
