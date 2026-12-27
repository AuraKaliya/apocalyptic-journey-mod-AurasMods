using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.GUI;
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
            ("scorching_canopy","灼热天幕","ed2c1ccb1d2938a6ee6c21a2f7d59e4ce18a285d62447eda0e0d6cb55f7b4058",new BattlefieldAtmosphere(BattlefieldMotif.Embers,"#EF7946","#FFC676",32)),
            ("samsara_garden","轮回花庭","0aff7a4e104bd02f992a38c7f6c785847890b6bf7505399d2b3898d95b0496fd",new BattlefieldAtmosphere(BattlefieldMotif.Petals,"#73C9AE","#F1ACCD",24)),
            ("moon_domain","月之领域","a1094d5b31773dce56c0f2076363f7170bbeb75eed230c32fbc309c43159b588",new BattlefieldAtmosphere(BattlefieldMotif.Stars,"#9BAEEF","#E5D8FF",28))};
        Result<Unit> Register(string id,string name,PresentationSlot slot,string subject,string path,string hash,BattlefieldAtmosphere? style=null,int patch=0)
        {
            if(style!=null)
            {
                ResourceDescriptor Part(string name,string digest,ResourceUse use)=>
                    new ResourceDescriptor("World."+name,ResourceKind.Image,new Version(1,0,0),"Resources/Media/Scenery/"+name+".png",
                        digest,ResourceSyncPolicy.SyncFromHost).WithUsage(use,subject,ResourceVisibility.Internal);
                PublishedResourceRef Pin(ResourceDescriptor part)=>
                    new PublishedResourceRef(new ResourceId(new ProviderId("Terrias"),part.LocalId),part.Version,part.Sha256);
                var emblem=id switch
                {
                    "World.samsara_garden"=>Part("GardenEmblem","1a8aa1fc7f457d56ebb8bed55c7d8de2d65d3c45c0b7ed95cae9f47c89887755",ResourceUse.BuffIcon),
                    "World.moon_domain"=>Part("MoonEmblem","361bacd65f12e759a1d62d2f4061d540c7b1b4354b91f81bdf876a3dedb89fad",ResourceUse.BuffIcon),
                    _=>Part("CanopyEmblem","d9ae73e7fba2392542bf37db4ab048435c9fac351b30f04751794447af4c9142",ResourceUse.BuffIcon)
                };
                var saved=assets.Value.RegisterResource(emblem);
                if(!saved.IsSuccess)return Result<Unit>.Failure(saved.Error);
                style=style.WithStatus(Status(id,Pin(emblem)));
                var atlas=id switch
                {
                    "World.samsara_garden"=>Part("GardenLayers","f3dca1f9532bcdb30048951faacb2b30c630be5a8b28be4945a0729dc37605e6",ResourceUse.BattlefieldBackdrop),
                    "World.moon_domain"=>Part("MoonLayers","d64a8037fa28a40527729ca2c704b54d68b89af2d664fdc9059a7aedae432e8b",ResourceUse.BattlefieldBackdrop),
                    _=>Part("CanopyLayers","75a81fb4c4df7deb4fe70425fafb95d8ddd16cf04552c2fc410978a719a6fc96",ResourceUse.BattlefieldBackdrop)
                };
                saved=assets.Value.RegisterResource(atlas);
                if(!saved.IsSuccess)return Result<Unit>.Failure(saved.Error);
                var sheet=id=="World.scorching_canopy"
                    ?new BattlefieldLayers(Pin(atlas),CanopySheet.GroundRow,CanopySheet.Marks(),
                        new BattlefieldGlow(CanopySheet.LightX,CanopySheet.LightY,CanopySheet.GlowAt,CanopySheet.FlareAt,CanopySheet.WhiteAt))
                    :BattlefieldLayers.Water(Pin(atlas),555,(id=="World.samsara_garden"?GardenSheet.Lilies():MoonSheet.Stones())
                        .Select(p=>new BattlefieldDetail(p.X,p.Y,p.Size)));
                style=style.WithLayers(sheet);patch=1;
            }
            var resource=assets.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Image,new Version(1,0,patch),path,hash,ResourceSyncPolicy.SyncFromHost,
                style?.Layers is {} layers?new[]{layers.Atlas}:null)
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

    private static BattlefieldStatus Status(string id,PublishedResourceRef emblem)=>id switch
    {
        "World.samsara_garden"=>new BattlefieldStatus(emblem,
            new GuiText(GardenSheet.Title,"輪迴花庭","Garden of Samsara","輪廻の花庭"),
            new GuiText(GardenSheet.Description,
                "每輪開始時，所有存活單位\n恢復各自最大生命的 {percent}%。\n滿層時額外獲得 {bonus} 層重生。",
                "At round start, all living units\nrecover {percent}% of their max HP.\nAt full stacks, also gain {bonus} Rebirth.",
                "各ラウンド開始時、生存者全員が\n最大HPの {percent}% を回復。\n最大時はさらに蘇生を {bonus} 層獲得。"),GardenSheet.Color,
            new GuiText(GardenSheet.Maximum,
                "每輪開始時，所有存活單位\n恢復各自最大生命的 {percent}%。\n已滿層，額外獲得 {bonus} 層重生。",
                "At round start, all living units\nrecover {percent}% of their max HP.\nFull stacks. Also gain {bonus} Rebirth.",
                "各ラウンド開始時、生存者全員が\n最大HPの {percent}% を回復。\n最大到達。さらに蘇生を {bonus} 層獲得。")),
        "World.moon_domain"=>new BattlefieldStatus(emblem,
            new GuiText(MoonSheet.Title,"月之領域","Moon Domain","月の領域"),
            new GuiText(MoonSheet.Description,
                "感電、綻放和結晶保留原效果，\n並觸發月感電、月綻放或月結晶。\n離開領域時暫停計數，再次進入時接續。",
                "Electro-Charged, Bloom and Crystallize\nalso trigger their lunar effects.\nCounts pause outside and resume on return.",
                "感電・開花・結晶の効果に加えて、\n月感電・月開花・月結晶が発生。\n領域の外では計数を止め、戻ると再開。"),MoonSheet.Color,
            reactions:new BattlefieldReactions(new GuiText(MoonSheet.Charged,"月感電","Lunar Charge","月感電"),
                new GuiText(MoonSheet.Bloom,"月綻放","Lunar Bloom","月開花"),
                new GuiText(MoonSheet.Crystal,"月結晶","Lunar Crystal","月結晶"))),
        _=>new BattlefieldStatus(emblem,
                    new GuiText(CanopySheet.Title,"灼熱天幕","Scorching Canopy","灼熱天幕"),
                    new GuiText(CanopySheet.Description,
                        "每輪開始時，存活單位\n獲得 {n} 層灼燒。\n溢出轉為等量焚身。燼衣抵擋兩者。",
                        "At round start, living units without Ember Cloak\ngain {n} Burn.\nExcess Burn becomes Body Burn unless cloaked.",
                        "各ラウンド開始時、燼衣のない生存者に\n燃焼を {n} 層付与。\n超過分は焚身に変わる。燼衣で防ぐ。"),
                    CanopySheet.Color)
    };
}
