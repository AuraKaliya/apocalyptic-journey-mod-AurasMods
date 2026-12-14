using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed class BundledAudio : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var media=session.GetService<IPresentationApi>();if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        var selection=session.Module.Value switch
        {
            "Bundled.BattleMusic"=>("battle_bgm","工具包默认战斗曲",PresentationSlot.BattleMusic,"3ead4551efb90c7da0e703f0b35595fba4f3e10f7f180753e43a4fe337aa4c52"),
            "Bundled.CardSound"=>("card_use","工具包默认出牌音",PresentationSlot.CardSound,"967d08cd80eec4e436ce2332a839b90730e047b0e96fecdc83d286fac587b861"),
            _=>default
        };
        if(selection.Item1==null)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知的工具包音频类型。");
        string id=session.Module.Value;
        var root=resources.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Audio,new Version(1,0,0),
            "Resources/Media/Audio/"+selection.Item1+".mp3",selection.Item4,ResourceSyncPolicy.SyncFromHost).WithDisplayName(selection.Item2)
            .WithUsage(ResourceTarget.ForSlot(selection.Item3),ResourceVisibility.Creator));
        if(!root.IsSuccess)return Result<Unit>.Failure(root.Error);
        var bound=media.Value.RegisterPresentation(new PresentationDefinition(id,selection.Item2,selection.Item3,"*",session.Provider.Value+"/"+id,true,-1000));
        return bound.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(bound.Error);
    }
    public void Deactivate(ModuleStopReason reason){ }
}
