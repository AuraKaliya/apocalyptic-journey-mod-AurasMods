using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using AuraTools.Storage;

namespace AuraTools;

public sealed class AuraToolsModule : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var files = session.GetService<ISystemFileApi>();
        return files.IsSuccess ? LegacySettings.Register(files.Value) : Result<Unit>.Failure(files.Error);
    }

    public void Deactivate(ModuleStopReason reason) { }
}
