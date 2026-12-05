using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

public sealed class AfterglowOmen : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var service=session.GetService<IHolderRoundStatusApi>();if(!service.IsSuccess)return Result<Unit>.Failure(service.Error);
        var declared=service.Value.Register(new HolderRoundConversion("AfterglowOmen","1","Terrias_terrias_afterglow_omen","buff_burn","buff_vulnerability",2));
        return declared.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(declared.Error);
    }
    public void Deactivate(ModuleStopReason reason){ }
}
