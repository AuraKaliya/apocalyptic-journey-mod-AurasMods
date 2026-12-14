using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Presentation;

public sealed class MapIcons : ICoreModule
{
    internal const string FamiliarFeature="Terrias/FamiliarSnapshot";
    public Result<Unit> Activate(ICoreSession session)
    {
        foreach(var name in new[]{"spirit","familiar","evacuate"})
        {
            var result=Register(session,name);
            if(!result.IsSuccess)return result;
        }
        return Result<Unit>.Success(Unit.Value);
    }
    public void Deactivate(ModuleStopReason reason){}
    private static Result<Unit> Register(ICoreSession session,string name)
    {
        var (entry,hash)=name switch
        {
            "spirit"=>("Terrias/OpenSpiritSchool","6218db5e0d9031559e3403faba93cdbe5df5d2bfc0ea3b0703c7a8ee649bce3f"),
            "familiar"=>("Terrias/RunFamiliar","3c5bdbe1c6484a7bda900e53ed0837eb4f2ed3d76272467f26f83cba4486dc42"),
            "evacuate"=>("Core/ExpeditionExit","648dffbbdee90b600282fb075821b9fa8527028e579b0642439c3946ea038293"),
            _=>throw new ArgumentOutOfRangeException(nameof(name))
        };
        var api=session.GetService<IResourceApi>();
        if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        var r=api.Value.RegisterResource(new ResourceDescriptor("Map."+name,ResourceKind.Image,new Version(1,0,0),
            "Resources/GUI/Map/"+name+".png",hash,ResourceSyncPolicy.SyncFromHost)
            .WithUsage(ResourceUse.GuiEntryIcon,entry,ResourceVisibility.Internal));
        return r.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(r.Error);
    }
}
