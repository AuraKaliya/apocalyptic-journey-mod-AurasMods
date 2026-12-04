using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Terrias.Storage;

namespace Terrias;

public sealed class TerriasModule : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var files = session.GetService<ISystemFileApi>();
        return files.IsSuccess ? LegacyCollections.Register(files.Value) : Result<Unit>.Failure(files.Error);
    }

    public void Deactivate(ModuleStopReason reason) { }
}
