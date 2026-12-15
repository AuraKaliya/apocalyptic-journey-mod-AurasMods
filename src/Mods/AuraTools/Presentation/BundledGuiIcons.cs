using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed class BundledGuiIcons : ICoreModule
{
    private static readonly (string Name,string Sha256)[] Icons={
        ("intelligence","d6b8b59cdf1f8176773bf05ac3ddfd087a6d50cd39a15544fc2bd5b92b51a503"),
        ("card-refresh","f43ace734bb9c737822e24c0abd4b4928f80e4d0f68b9f196710941199a84ca0"),
        ("feast","4cd48448be138de0747f9f10342b685da3d254ec10d334dae44af88a3da83d6f"),
        ("safe-box","b1130062e0e7371cc9c94c6cadf872ffaa64cbf14461bdd802c4805fd7703e36"),
        ("skin","93d5a0b5fec89575da067df9e93c2980425f6470846f0f47d83ff4b724d342d2"),
        ("feast-cg","88aee9d3501cc3f1fab2a92a9f6cfd88e0f4840d0ddaa3d3b5a737cb115a01dd"),
        ("battle-bgm","02f1035eec4effa45808a1b4acdd2e0d4e429b0fd7ec521bcca940b8e0934580"),
        ("card-use-audio","948341fa43c30f878189eaf2e91412094fcefab65a256f2fd532a6891ecd7d4e"),
        ("pixel-emoji","6c5968299b94740935a9f73a142b76c535e5b43357a2373cb30dbd8393af1fc4"),
        ("skill-cg","b782b5f55c2b3748dd7ac29743c618e72a18318b875443568dbcf69d475712a7"),
        ("card-use-cg","1eebcabf0b614aee94cc4c79674362f3bb6997ad74ae842dee9339b21fec6ce7"),
        ("battle-replay","1f1976b56562d63e8957cf94f1ba76b47429e447e26f28ede11521c0ca976183"),
        ("folder","d3da65a0ff416552fb7d980735582558b993f6e440c9e342d1083690f42d1f25"),
        ("lobby-status","098065602d921315569c181dc145f01a30103e2c2b2433060acb9449aa1c708f"),
        ("multiplayer","63644409023fa84dea8b642582d8c94b6bfb861eb44f9ca8ea8596213fa33ba7"),
        ("preset-library","8177ef53831909d6c9ff79bf7b1aa29687a6254ab9c2bd859f7f37bc80a28182"),
        ("mod-health","864b2ab6ac3f77007af434b016f83d00e965c841cc1aecb7fe24f1621ec1a799"),
        ("system","8cff53a02a7446dff3ca8e08768c3508ea2e85df6d08f1933afb456ccee9a786"),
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
