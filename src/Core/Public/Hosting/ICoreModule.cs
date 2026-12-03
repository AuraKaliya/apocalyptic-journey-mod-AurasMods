#nullable enable
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Hosting
{
    public enum ModuleStopReason
    {
        Reload,
        ActivationFailed
    }

    public interface ICoreModule
    {
        Result<Unit> Activate(ICoreSession session);
        void Deactivate(ModuleStopReason reason);
    }
}
