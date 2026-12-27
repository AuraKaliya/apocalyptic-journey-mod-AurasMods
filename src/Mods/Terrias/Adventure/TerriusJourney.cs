using Aura.Core.Api.Adventure.Worlds;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

internal static class TerriusJourney
{
    private const string Art="Resources/GUI/World/";
    private static readonly WorldJourney Definition=new("Terrius",
        new GuiText("特瑞厄斯","特瑞厄斯","Terrius","テリアス"),
        new GuiText("档案里，这个世界早已被注销。\n水面的倒影中，圣都却又响起了晨钟。",
            "檔案裡，這個世界早已被註銷。\n水面的倒影中，聖都卻又響起了晨鐘。",
            "The archive struck this world from its pages long ago.\nIn the reflection, the morning bells of the Holy City ring again.",
            "この世界はとうに記録から抹消された。\nそれでも、水面に映る聖都に朝の鐘が響く。"),
        "Wuna",new GuiText("乌娜","烏娜","Wuna","ウナ"),
        new WorldGallery(Art+"Vesper/",new[]{
            ("Loneer",new GuiText("洛奈尔","洛奈爾","Loneer","ロネール")),
            ("Wuna",new GuiText("乌娜","烏娜","Wuna","ウナ")),
            ("Olimya",new GuiText("奥莉米娅","奧莉米婭","Olimya","オリミヤ")),
            ("Columbina",new GuiText("哥伦比娅","哥倫比婭","Columbina","コロンビーナ"))
        },Art+"Vesper/Controls.png"),
        "ModResource/Images/Avatar/WuNa.png",Art+"Atlas.png",
        new WorldTrial(new GuiText("失控的环日镜","失控的環日鏡","Wild solar mirror","暴走した環日鏡"),
            Art+"WildMirror.png",new GuiText("晨光重返驿站，习得「落日」","晨光重返驛站，習得「落日」",
                "Dawn returns to the outpost. Sunfall learned.","宿場に朝が戻り、落日を習得した。"),
            resistance:28,reward:3,hours:1,damage:new[]{4,5,8},cover:4),
        new WorldRelay(new GuiText("校准镜面","校準鏡面","Align mirror","調整する"),
            new GuiText("已经校准","已經校準","Aligned","調整済"),
            new GuiText("镜面已校准，边境驿站开放","鏡面已校準，邊境驛站開放","Mirror aligned · frontier open","調整完了・辺境解放"),
            hours:1,reward:1),
        new WorldInterior(Art+"Apothecary.png",new GuiText("药铺","藥鋪","Shop","薬屋"),
            new GuiText("窗外的日轮仍在发光。","窗外的日輪仍在發光。","The sun still shines outside.","窓の向こうに日輪が輝く。"),
            new GuiText("进入药铺","進入藥鋪","Apothecary","薬屋へ"),new GuiText("回到长廊","回到長廊","Terrace","回廊へ")),
        Art+"Vines.png",Art+"NightGate.png","Resources/Audio/Terrius/",TerriusWalker.Wuna,
        12,TerriusMagic.Book,new[]{
            new WorldSite("Capital",new GuiText("圣都","聖都","Holy City","聖都"),
                new GuiText("在长廊漫步，走近左侧药铺。","在長廊漫步，走近左側藥鋪。",
                    "Walk along the terrace to the apothecary on the left.","回廊を歩き、左の薬屋へ。"),
                WorldSiteKind.Town,Art+"Capital.png",794,602,0,approachX:100,horizon:Art+"Skyline.png",street:Art+"RainCourt.png",
                approachY:927,lantern:Art+"SunLantern.png",lanternX:707,lanternY:355,floorDepth:398),
            new WorldSite("Mirror",new GuiText("环日镜塔","環日鏡塔","Mirror Spire","環日鏡の塔"),
                new GuiText("校准镜面，让光照向边境。","校準鏡面，讓光照向邊境。",
                    "Align the mirror to light the frontier.","鏡を調整して辺境を照らす。"),
                WorldSiteKind.Relay,Art+"MirrorCourt.png",402,340,2,"Capital",788,floorDepth:374),
            new WorldSite("Border",new GuiText("边境驿站","邊境驛站","Frontier Post","辺境の宿場"),
                new GuiText("全员迎战失控的环日镜。","全員迎戰失控的環日鏡。",
                    "Face the wild mirror together.","全員で暴走した環日鏡に挑む。"),
                WorldSiteKind.Encounter,Art+"Border.png",1516,572,3,"Mirror",865,restored:Art+"BorderDawn.png")
        });

    internal static Result<Unit> Register(ICoreSession session)
    {
        var saves=session.GetService<IAdventureSaveApi>();if(!saves.IsSuccess)return Result<Unit>.Failure(saves.Error);
        var registered=saves.Value.RegisterSaveType(Definition.Id,AdventureSaveKind.World,2);
        if(!registered.IsSuccess)return registered;
        var api=session.GetService<IWorldJourneyApi>();
        return api.IsSuccess?api.Value.Register(Definition):Result<Unit>.Failure(api.Error);
    }
}
