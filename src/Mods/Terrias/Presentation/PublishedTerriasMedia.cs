using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

internal static class PublishedTerriasMedia
{
    private static readonly ResourceDescriptor[] Assets=
    {
        new ResourceDescriptor("WunaSelection",ResourceKind.Audio,new Version(1,0,0),"Resources/Audio/WunaSelection.wav",
            "56ae60029258a60a37c10c509e3cd9e3385b740840d40f651cb0d72d1b590b00",ResourceSyncPolicy.SyncFromHost)
            .WithDisplayName(new GuiText("乌娜 · 选择角色","烏娜 · 選擇角色","WuNa · Character selection","ウナ・キャラクター選択")),
        new ResourceDescriptor("Voice.Wuna.LowHealth.1",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/wuna_low_health.wav","a8f76b1af9395621162e355a1b73c4a009af2df0f7ba8977ad247ec60bbb0358",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Wuna.WhiteSunPrayer.1",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/wuna_white_sun_prayer.wav","12e0a251f3d4ee49143e3dd56989d6188d7ab4a97d85838330d02559ea2defa1",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Wuna.GraveSong.1",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/wuna_grave_song.wav","7557d1189ff93ff04f59befc83cd9048bc9f01189683ea20601de7e912a2be0f",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Wuna.BattleWin.1",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/wuna_battle_win.wav","7ff54cbdd2ed76bc9096c7abaaccba3dfcbb22a5caf3b695bc37d843bf31e46a",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.CareerSelected.1",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_career_selected_01.ogg","85338c01c44cd123fc6c9b086a228e4a78cb9ae545c56edd80999b22b4bba3ea",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.CareerSelected.2",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_career_selected_02.ogg","c6342d99bca072ca86fa02d87f7a6c4fff3dbaba06d0649e2703cc059aab1565",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.CareerSelected.3",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_career_selected_03.ogg","35f34cdbb5f4979bf1bcf046481d5299ea542421828fe2871f9b05fbb2ef70b9",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.CareerSelected.4",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_career_selected_04.ogg","98aa0e5b30975a914d89db53a81baa86b02dd364d62bd46e2351509f87e39c20",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.LowHealth.1",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_low_health_01.ogg","a6748dabbf7c7f8961655669203b2fce6308db807c0f4528bab56647e508513e",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.LowHealth.2",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_low_health_02.ogg","f865c5812c2a64cf1e06c64f52d4b535eed496016619f072744680fa4961e0d0",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.EternalTide.1",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_eternal_tide_01.ogg","7def3566d70f10f4b39e4ebece15c4d4bb5a6881d837b60701ba296f5c518c2d",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.EternalTide.2",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_eternal_tide_02.ogg","e2502cfca7c18cb5d072e51d103803a855525f2e276cd8bab3acbc17c72f9fbe",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.EternalTide.3",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_eternal_tide_03.ogg","f40f423efcef08299761983e38e7d9a68436c7dd17baacd118aa36791a807703",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.Homesickness.1",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_homesickness_01.ogg","2ac140d7a670dd69b53fefa3ffec90b3dc4803d43d0e78e9e1b4ec6c1b33d83b",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.Homesickness.2",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_homesickness_02.ogg","eaed2f8d9c4b3279053ac03ab8d3172c01a5274decd749799f0d6c4e3c921e40",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Voice.Columbina.Homesickness.3",ResourceKind.Audio,new Version(1,0,0),"Resources/Media/Voice/columbina_homesickness_03.ogg","e48e9017eaf5081e654405874629408db283b98f70a7c84b162d14fc98973bf8",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.Loneer.morningstarprayer",ResourceKind.Image,new Version(1,1,0),"Resources/Media/Scenes/MorningPrayer-Still.png","d8863ce9c308350fd9913bfde32ef3ee8a9adf81e3e5b831ec5ea1901fc5d257",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.Loneer.morningstarprayer.Film",ResourceKind.Video,new Version(1,0,0),"Resources/Media/Scenes/MorningPrayer.mp4","44ec85a9ec6cc63c3cc83842d7676fc7463b046616fba8f433f936a93ec74500",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.Loneer.morningstarprayer.Soft",ResourceKind.Video,new Version(1,0,0),"Resources/Media/Scenes/MorningPrayer-Soft.mp4","ad1c9aa89f977840e54d2b9f4b79791e278a454176b18ed98e311a8fd8e2dfd4",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.WuNa.whitesunprayer",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Scenes/WuNawhitesunprayer.png","c715786fbc1e4634f75d6742da24f9cf7cb6b95f2f7a56643dbd4c50e23705af",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.Columbina.homesickness",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Scenes/Columbinahomesickness.png","cb4181f47e69da8109f04d0834ce7bc0a808fd837fc5caf50c7885cb3c5305ad",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.BlazingCrown",ResourceKind.Video,new Version(1,1,0),"Resources/Media/Scenes/BlazingCrown.mp4","3f947320eb6cc8f6ea3715adcb3457483614325ea369550def21e992487f2742",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.Loneer.Feast",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Scenes/LoneerFeast.png","4221d4b031706a3186636738e6623a52b0f64f46df195a541c72e2f95f38437c",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.WuNa.Feast",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Scenes/WuNaFeast.png","a69ea2de8832380bbf3f01bd09f4d0098541cddb2881a33ae8762f400bdbe047",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.Columbina.Feast",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Scenes/ColumbinaFeast.png","2fb25ee3bac24cd418a2f767c6974133d2996f29f1e225120ea7c0117801631b",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Scene.Olimya.Feast",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Scenes/OlimyaFeast.png","bce366713fdf88bd762cdf3521c6ba3a3bc69466e9f9430d5efa9edae4b90979",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Mode.SolarMemory.ModeCover",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Modes/solar_memory_title_c.png","271f6db1aa068a630a57502ce4108e4d1e3df52830067112c11ac19696698e1c",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Mode.SolarMemory.ModeHighlight",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Modes/solar_memory_title_c_h.png","58347b29fa6e799223024ecfbf7ff5ac63aacfeda7e3521d60a0f17e30586d8d",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Mode.EndlessAbyss.ModeCover",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Modes/endless_sea_title_c.png","0b287ee92554ced02c8167936bb7fb72f81e977f88d9bae4e121316644e2552b",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Media.Mode.EndlessAbyss.ModeHighlight",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Modes/endless_sea_title_h.png","7c63543d6fefd130c0b3ed822802e8c0620e8eb5366c6bfa737c07aad678e107",ResourceSyncPolicy.SyncFromHost),
    };
    private static readonly PresentationDefinition[] Performances=
    {
        new PresentationDefinition("Performance.Wuna.CareerSelected","乌娜·选择角色",PresentationSlot.Voice,PresentationSubjects.Selection("Terrias_wuna_wuna"),"Terrias/WunaSelection",true,100,3).WithSyncPolicy(PresentationSyncPolicy.Local),
        new PresentationDefinition("Performance.Wuna.LowHealth","乌娜·生命值过低",PresentationSlot.Voice,PresentationSubjects.LowHealth("Terrias_wuna_wuna"),"Terrias/Voice.Wuna.LowHealth.1",true,200,3).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Performance.Wuna.WhiteSunPrayer","乌娜·白曜圣祷",PresentationSlot.Voice,PresentationSubjects.SkillVoice("Terrias_wuna_wuna_white_sun_prayer"),"Terrias/Voice.Wuna.WhiteSunPrayer.1",true,120,3).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Performance.Wuna.GraveSong","乌娜·墓歌",PresentationSlot.Voice,PresentationSubjects.SkillVoice("Terrias_wuna_wuna_grave_song"),"Terrias/Voice.Wuna.GraveSong.1",true,120,3).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Performance.Wuna.BattleWin","乌娜·战斗胜利",PresentationSlot.Voice,PresentationSubjects.Victory("Terrias_wuna_wuna"),"Terrias/Voice.Wuna.BattleWin.1",true,100,3).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Performance.Columbina.CareerSelected","哥伦比娅·选择角色",PresentationSlot.Voice,PresentationSubjects.Selection("Terrias_columbina_columbina"),"Terrias/Voice.Columbina.CareerSelected.1",true,100,3).WithAlternatives("Terrias/Voice.Columbina.CareerSelected.2","Terrias/Voice.Columbina.CareerSelected.3","Terrias/Voice.Columbina.CareerSelected.4").WithSyncPolicy(PresentationSyncPolicy.Local),
        new PresentationDefinition("Performance.Columbina.LowHealth","哥伦比娅·生命值过低",PresentationSlot.Voice,PresentationSubjects.LowHealth("Terrias_columbina_columbina"),"Terrias/Voice.Columbina.LowHealth.1",true,200,3).WithAlternatives("Terrias/Voice.Columbina.LowHealth.2").WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Performance.Columbina.EternalTide","哥伦比娅·永恒潮汐",PresentationSlot.Voice,PresentationSubjects.SkillVoice("Terrias_columbina_columbina_eternal_tide"),"Terrias/Voice.Columbina.EternalTide.1",true,120,3).WithAlternatives("Terrias/Voice.Columbina.EternalTide.2","Terrias/Voice.Columbina.EternalTide.3").WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Performance.Columbina.Homesickness","哥伦比娅·她的乡愁",PresentationSlot.Voice,PresentationSubjects.SkillVoice("Terrias_columbina_columbina_homesickness"),"Terrias/Voice.Columbina.Homesickness.1",true,120,3).WithAlternatives("Terrias/Voice.Columbina.Homesickness.2","Terrias/Voice.Columbina.Homesickness.3").WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Scene.Loneer.morningstarprayer","洛奈尔·晨星祈愿",PresentationSlot.SkillScene,"Terrias_loneer_loneer_morning_star_prayer","Terrias/Media.Scene.Loneer.morningstarprayer.Film",true,20,2)
            .WithFallbacks("Terrias/Media.Scene.Loneer.morningstarprayer").WithReducedMotion("Terrias/Media.Scene.Loneer.morningstarprayer.Soft")
            .WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Scene.WuNa.whitesunprayer","乌娜·白曜圣祷",PresentationSlot.SkillScene,"Terrias_wuna_wuna_white_sun_prayer","Terrias/Media.Scene.WuNa.whitesunprayer",true,20,1.4).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Scene.Columbina.homesickness","哥伦比娅·她的乡愁",PresentationSlot.SkillScene,"Terrias_columbina_columbina_homesickness","Terrias/Media.Scene.Columbina.homesickness",true,20,2.1).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Scene.BlazingCrown","炽冕崩落",PresentationSlot.CardScene,"Terrias_terrias_blazing_crown_collapse","Terrias/Media.BlazingCrown",true,30,2)
            .WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Scene.Loneer.Feast","洛奈尔·美餐",PresentationSlot.MealScene,PresentationSubjects.Meal("Terrias_loneer_loneer"),"Terrias/Media.Scene.Loneer.Feast",true,20,1.5).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Scene.WuNa.Feast","乌娜·美餐",PresentationSlot.MealScene,PresentationSubjects.Meal("Terrias_wuna_wuna"),"Terrias/Media.Scene.WuNa.Feast",true,20,1.5).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Scene.Columbina.Feast","哥伦比娅·美餐",PresentationSlot.MealScene,PresentationSubjects.Meal("Terrias_columbina_columbina"),"Terrias/Media.Scene.Columbina.Feast",true,20,1.5).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Scene.Olimya.Feast","奥莉米娅·美餐",PresentationSlot.MealScene,PresentationSubjects.Meal("Terrias_olimya_olimya"),"Terrias/Media.Scene.Olimya.Feast",true,20,1.5).WithSyncPolicy(PresentationSyncPolicy.Shareable),
        new PresentationDefinition("Mode.SolarMemory.ModeCover","日耀回忆 · 封面",PresentationSlot.ModeCover,"AuraMode.Terrias.SolarMemory","Terrias/Media.Mode.SolarMemory.ModeCover",true,20,3).WithSyncPolicy(PresentationSyncPolicy.Local),
        new PresentationDefinition("Mode.SolarMemory.ModeHighlight","日耀回忆 · 选中封面",PresentationSlot.ModeHighlight,"AuraMode.Terrias.SolarMemory","Terrias/Media.Mode.SolarMemory.ModeHighlight",true,20,3).WithSyncPolicy(PresentationSyncPolicy.Local),
        new PresentationDefinition("Mode.EndlessAbyss.ModeCover","无尽深渊 · 封面",PresentationSlot.ModeCover,"AuraMode.Terrias.EndlessAbyss","Terrias/Media.Mode.EndlessAbyss.ModeCover",true,20,3).WithSyncPolicy(PresentationSyncPolicy.Local),
        new PresentationDefinition("Mode.EndlessAbyss.ModeHighlight","无尽深渊 · 选中封面",PresentationSlot.ModeHighlight,"AuraMode.Terrias.EndlessAbyss","Terrias/Media.Mode.EndlessAbyss.ModeHighlight",true,20,3).WithSyncPolicy(PresentationSyncPolicy.Local),
    };
    internal static Result<Unit> Register(ICoreSession session)
    {
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var presentations=session.GetService<IPresentationApi>();if(!presentations.IsSuccess)return Result<Unit>.Failure(presentations.Error);
        // Only the main asset is browsable for authoring. Players select the whole performance.
        var primary=Performances.ToLookup(p=>p.Resource,StringComparer.Ordinal);
        foreach(var asset in Assets)
        {
            var descriptor=asset;
            foreach(var performance in primary[session.Provider.Value+"/"+asset.LocalId])
            {
                if(descriptor.DisplayName==null)descriptor=descriptor.WithDisplayName(performance.Title);
                descriptor=descriptor.WithUsage(ResourceTarget.ForSlot(performance.Slot,performance.Subject),ResourceVisibility.Creator);
            }
            var saved=resources.Value.RegisterResource(descriptor);
            if(!saved.IsSuccess)return Result<Unit>.Failure(saved.Error);
        }
        foreach(var scene in Performances){var saved=presentations.Value.RegisterPresentation(scene);if(!saved.IsSuccess)return Result<Unit>.Failure(saved.Error);}
        return Result<Unit>.Success(Unit.Value);
    }
}
