using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed class BundledGuiIcons : ICoreModule
{
    private static readonly (string Name,string Sha256)[] Icons={
        ("tactical-signals","0d90e3822f41f38d920a80e04bd4ad3139d90d866cc89d3d022493b6c49e330a"),
        ("scene-workshop","018a1d26ba4d57a5e1ae538c68186e838c5828c67e40ba947c8419b35d3b2ce2"),
        ("intelligence","d6b8b59cdf1f8176773bf05ac3ddfd087a6d50cd39a15544fc2bd5b92b51a503"),
        ("card-refresh","f02e239825b27b7b5c60202c5f0477de59f9e10f0be2bc000e64c3e3d033a233"),
        ("feast","eb4b5d4182b122e3a4c437fa9a5d81c40da6e22576abb01638390d81d3f492c4"),
        ("safe-box","6c5e53158fb595a027d08c08b22238cce7a95990520efea1f09bc20a4abfcfe5"),
        ("skin","d17f81f38971680dcb659cbb6080d1e240cd95e1855e6e386bcc36955ef55d49"),
        ("feast-cg","88aee9d3501cc3f1fab2a92a9f6cfd88e0f4840d0ddaa3d3b5a737cb115a01dd"),
        ("battle-bgm","a66eb50bc8682e963147617fbe9d37102e863260a146952d78797c6be58d4695"),
        ("card-use-audio","fb3297c33c143c2f00706c6c9649a50560a48835a226ab2374bb4cde3a46054a"),
        ("pixel-emoji","626c1dbd30a0634b56f5b67d9ab229b891c3ba4d49b1291e5f387baba2837cd0"),
        ("skill-cg","3b7ca06bccbd1f3d4a414ac93228646312152207cf0e5365da7aca7d59e98f55"),
        ("card-use-cg","c8667371ebc866f21b91fbbd949220fedf7b195c717537811d7bf6dd6b997687"),
        ("battle-replay","1f1976b56562d63e8957cf94f1ba76b47429e447e26f28ede11521c0ca976183"),
        ("folder","d3da65a0ff416552fb7d980735582558b993f6e440c9e342d1083690f42d1f25"),
        ("lobby-status","098065602d921315569c181dc145f01a30103e2c2b2433060acb9449aa1c708f"),
        ("multiplayer","63644409023fa84dea8b642582d8c94b6bfb861eb44f9ca8ea8596213fa33ba7"),
        ("knowledge-workshop","07ae150294c85bf943582496609abb0f346588d6c4cf8999384067f3a13deb14"),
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
        ("starter-deck","028abd198645559ea28fc038a264abab1a85b1f1a611c7236dd5b9b90b7b3991"),
        ("card-workshop","609a77226b2205d897760f8e25caa3637652cfff930eb408fa3b4f7d44f0003e"),
        ("role-voice","e12da8a2f14ea2896a18407c653622664c3634620467bd11d1e61b5543147509"),
        ("data-recording","1edff487f46bbac05b81f820ba7c4085931b6638e01d81d0b55534909c0656ae"),
        ("version-check","22f65cd0dd22c76a500c3c264b5eb850493b78344b99be66bbf20b87051a1151"),
        ("card-visual","df828cc5fea0e76dd41518b3fd6031116c210ec7b8dced8f515be556f467aa47"),
        ("random-role","e59384525aeffa8149e0e9a5a242d1ce6b3353b402dfaabc6d7bad55079fa066"),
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
            PresentationSlot.GuiEntryIcon,"Core/RoomSync",session.Provider.Value+"/Gui.mod-sync",false));
        return appearance.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(appearance.Error);
    }

    public void Deactivate(ModuleStopReason reason) { }
}
