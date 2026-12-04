using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using AuraTools.Storage;
using AuraTools.Presentation;

namespace AuraTools;

public sealed class AuraToolsModule : ICoreModule
{
    private SettingsPanel? panel;
    public Result<Unit> Activate(ICoreSession session)
    {
        var files = session.GetService<ISystemFileApi>();
        if(!files.IsSuccess)return Result<Unit>.Failure(files.Error);
        var registered=LegacySettings.Register(files.Value);
        if(!registered.IsSuccess)return registered;
        panel=new SettingsPanel(session);
        return panel.Register();
    }

    public void Deactivate(ModuleStopReason reason) => panel?.Dispose();
}
