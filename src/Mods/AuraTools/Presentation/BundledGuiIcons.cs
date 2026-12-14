using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed class BundledGuiIcons : ICoreModule
{
    private static readonly (string Name,string Sha256)[] Icons={
        ("vault","661c1ecd623b12e47a6b066803f1b7a427260d85c02689cf8099d39bef8cea6e"),
        ("mod-sync","4c87e7024c5f8b9cddde882d5201ae3cdc0bdce4d5abd673325db2b4377bec9e"),
        ("adventure-archive","2d9bebace2fda24e33c375b3c93c88de13dcd38d5c890527e6849aa96de39cab"),
        ("damage-statistics","017c0bf479b25ecac1903b6aac728a7d2649aef7e0ccd6a7b4196a70f5694d4c"),
        ("extensions","3b0e711ad1d8fc77a4b681b39ff2e7fe4a939a9d25bdfee12b90946ba340c696"),
        ("file-logging","5f7bfa95a92ef13863be57e106df8ddb9b6b18d4ac6ffd429616bf5d27c94c4a"),
        ("gameplay","bb31e9afdede53e489ea9b601fb9e95282045244efdb944d08ca9af893c985d6"),
        ("presentation","5c62c7e03dbd7826b3cdc28938402ee9787b6e2e925a56fc73b12ff27b869e94"),
        ("records","6251d93c1a2c37f11b6cf40073cea7b39f0df05074e70c9465bfa10314af2181"),
        ("starter-deck","5c1e40edf6c695bf399886ff362223e91030115bf956cad8e09eb34607097aa1"),
    };

    public Result<Unit> Activate(ICoreSession session)
    {
        var resources=session.GetService<IResourceApi>();
        if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        foreach(var icon in Icons)
        {
            var registered=resources.Value.RegisterResource(new ResourceDescriptor("Gui."+icon.Name,ResourceKind.Image,
                new Version(1,0,0),"Resources/GUI/Icons/"+icon.Name+".png",icon.Sha256,ResourceSyncPolicy.SyncFromHost)
                .WithUsage(ResourceUse.GuiEntryIcon,icon.Name=="mod-sync"?"Core/RoomSync":"AuraTools/Gui."+icon.Name,ResourceVisibility.Internal));
            if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        }
        var media=session.GetService<IPresentationApi>();
        if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        var appearance=media.Value.RegisterPresentation(new PresentationDefinition("Gui.RoomCheck","版本与资源检查",
            PresentationSlot.GuiEntryIcon,"Core/RoomSync",session.Provider.Value+"/Gui.mod-sync",true));
        return appearance.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(appearance.Error);
    }

    public void Deactivate(ModuleStopReason reason) { }
}
