using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Presentation;

public sealed class WitchArchiveModule:ICoreModule
{
    private WitchArchive? archive;
    public Result<Unit> Activate(ICoreSession session)
    {
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);
        if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        archive=new WitchArchive(session);
        return archive.Register(runtime.Value);
    }
    public void Deactivate(ModuleStopReason reason)=>archive?.Dispose();
}
