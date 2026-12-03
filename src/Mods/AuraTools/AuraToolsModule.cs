using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace AuraTools;

public sealed class AuraToolsModule : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var lifecycle = session.GetService<IModuleLifecycle>();
        return lifecycle.IsSuccess
            ? Result<Unit>.Success(Unit.Value)
            : Result<Unit>.Failure(lifecycle.Error);
    }

    public void Deactivate(ModuleStopReason reason) { }
}
