using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

public sealed class WorldArtwork:ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var assets=session.GetService<IResourceApi>();if(!assets.IsSuccess)return Result<Unit>.Failure(assets.Error);
        var media=session.GetService<IPresentationApi>();if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        var fields=new[]{
            ("scorching_canopy","灼焰天幕","18adf4a6d4a5dd0d0e7eae364feae19029707de7f3f3a8093b0263900656659f",new BattlefieldAtmosphere(BattlefieldMotif.Embers,"#EF7946","#FFC676",32)),
            ("samsara_garden","轮回花庭","924599114b81f32d47fd097c00a4ca7d6680b9711e8cb2fabfa1a66591939555",new BattlefieldAtmosphere(BattlefieldMotif.Petals,"#73C9AE","#F1ACCD",24)),
            ("moon_domain","月域","7693f38d516efa9cb3edab3574b3d8254902e1913d5fcb8e02491401b1f21586",new BattlefieldAtmosphere(BattlefieldMotif.Stars,"#9BAEEF","#E5D8FF",28))};
        Result<Unit> Register(string id,string name,PresentationSlot slot,string subject,string path,string hash,BattlefieldAtmosphere? style=null,int patch=0)
        {
            var resource=assets.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Image,new Version(1,0,patch),path,hash,ResourceSyncPolicy.SyncFromHost)
                .WithDisplayName(name).WithUsage(ResourceTarget.ForSlot(slot,subject),ResourceVisibility.Creator));
            if(!resource.IsSuccess)return Result<Unit>.Failure(resource.Error);
            var definition=new PresentationDefinition(id,name,slot,subject,"Terrias/"+id,true,100);
            var registered=media.Value.RegisterPresentation(style==null?definition:definition.WithAtmosphere(style));
            return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
        }
        foreach(var f in fields)
        {
            if(session.Module.Value=="World."+f.Item1)
                return Register("World."+f.Item1,f.Item2,PresentationSlot.BattlefieldBackdrop,"Terrias_terrias_"+f.Item1,
                    "Resources/Media/Scenery/"+f.Item1+".png",f.Item3,f.Item4);
        }
        return session.Module.Value=="World.DimensionMarket"
            ?Register("World.DimensionMarket","次元商店",PresentationSlot.MapNodeArtwork,"Terrias_terrias_dimension_shop",
                "ModResource/Images/MapNode/DimensionShop.png","5d1dc7ff84f9b6845668f11cd345ec9dd66df4a05d0c773c3c3c7b569ad72085",patch:1)
            :Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知场景外观提供模块。");
    }
    public void Deactivate(ModuleStopReason reason){ }
}
