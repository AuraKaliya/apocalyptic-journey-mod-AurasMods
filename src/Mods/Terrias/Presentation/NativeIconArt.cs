using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

public sealed class NativeIconArt : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var presentation=session.GetService<IPresentationApi>();if(!presentation.IsSuccess)return Result<Unit>.Failure(presentation.Error);
        Result<Unit> Publish(string group,string title,(string Path,string Digest)[] images,int[] order,(PresentationSlot Slot,string Id)[] subjects)
        {
            var addresses=new string[images.Length];
            for(int i=0;i<images.Length;i++)
            {
                string id="Frames."+group+"."+i;
                var asset=resources.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Image,new Version(1,0,0),images[i].Path,images[i].Digest,ResourceSyncPolicy.SyncFromHost));
                if(!asset.IsSuccess)return Result<Unit>.Failure(asset.Error);
                addresses[i]=session.Provider.Value+"/"+id;
            }
            foreach(var subject in subjects)
            {
                string id="Frames."+subject.Id;
                var option=new PresentationDefinition(id,title,subject.Slot,"Terrias_terrias_"+subject.Id,addresses[order[0]],true,100)
                    .WithIconFrames(.2,order.Skip(1).Select(frame=>addresses[frame]).ToArray());
                var added=presentation.Value.RegisterPresentation(option);if(!added.IsSuccess)return Result<Unit>.Failure(added.Error);
            }
            return Result<Unit>.Success(Unit.Value);
        }
        return session.Module.Value switch
        {
            "Frames.Dusk" => Publish("Dusk", "黄昏余热", new[]{
                ("ModResource/Images/Buff/Terrias/huanghun_1.png","5ab9e9ffe02ef60f4b5b9e43b7126175fe767f66a67a7cb6ead63c5ec01aa114"),
                ("ModResource/Images/Buff/Terrias/huanghun_2.png","270718acda4ad0509daf8b569530d8d85f676d6a771553a3fac3ac64a80ff0cf"),
                ("ModResource/Images/Buff/Terrias/huanghun_3.png","5a8bebf09d8efc378bc8955e83c649c35e1b48aa805600ee4c6f6929085bfcc1"),
                ("ModResource/Images/Buff/Terrias/huanghun_4.png","ce7b68530aeccdd8d29ab6fb65d55070b98f8c177c9001d65e2a443cb2a88a18")}, new[]{0,1,2,3,2,1}, new[]{
                (PresentationSlot.BlessingIcon,"dusk_afterheat_recovery"),
                (PresentationSlot.BuffIcon,"dusk_afterheat_recovery_trait")}),
            "Frames.StarClay" => Publish("StarClay", "星垒人偶", new[]{
                ("ModResource/Images/Buff/Loneer/renkui_1.png","b3e59d528299191a1bc51904f228141cab1c85fa3d9eaef9694f652afce27db6"),
                ("ModResource/Images/Buff/Loneer/renkui_2.png","1aee95e19f1063bd410e58a4aa7038bf34fa601f27ac9b3d1378b80ded49eff7"),
                ("ModResource/Images/Buff/Loneer/renkui_3.png","7571f6eb90dcea280ada811891f473a9f4ebc97cd3134db1cc945e43f87cc6b4"),
                ("ModResource/Images/Buff/Loneer/renkui_4.png","8e19e4f7c705d8fc2d5e69109e7dbd7404f880e887ddc9f566e8c3b8bd27e87e")}, new[]{0,1,2,3,2,1}, new[]{
                (PresentationSlot.BlessingIcon,"star_clay_doll_placeholder"),
                (PresentationSlot.BuffIcon,"star_clay_body"),
                (PresentationSlot.BuffIcon,"star_clay_doll_trait")}),
            "Frames.SaintWuna" => Publish("SaintWuna", "白曜圣女", new[]{
                ("ModResource/AnimationLib/WuNa_e/Dict/Dict_00.png","2c92c476620bfb35b5b2ebf2b55159205aaae32d76037b528e3251db31a6833a"),
                ("ModResource/AnimationLib/WuNa_e/Dict/Dict_01.png","6f55df9a5813d2cb370325109ada33b40b80815d7226f617b75cba934b76d03e"),
                ("ModResource/AnimationLib/WuNa_e/Dict/Dict_02.png","c6f271f449f8a4bd3645ef417633d5a675625414d900810eb1d773f4576aa934"),
                ("ModResource/AnimationLib/WuNa_e/Dict/Dict_03.png","fdf8512e6b560a7afd4efb5645da3da2d5753c2d9071735af2e143134782a1e2"),
                ("ModResource/AnimationLib/WuNa_e/Dict/Dict_04.png","e60707cfca57988d36a70fe59b0556bc12e9097e2e3e71b398ceb9bc3d1de913"),
                ("ModResource/AnimationLib/WuNa_e/Dict/Dict_05.png","2874658c92fb37aba08b065069ce56994420b97949ceba073e56ea304ae9abc2"),
                ("ModResource/AnimationLib/WuNa_e/Dict/Dict_06.png","f99b00cbf75ea6128fe67aab228bb1d2b2f4287c15284461d203d7b73df999a7"),
                ("ModResource/AnimationLib/WuNa_e/Dict/Dict_07.png","c162572378f2e9e95bed9123d4d8ccb8a1669f13e174b5317dd875352ad962b8")}, new[]{0,1,2,3,4,5,6,7}, new[]{
                (PresentationSlot.EnemyDictionaryIcon,"boss_saint_wuna")}),
            "Frames.SecondSun" => Publish("SecondSun", "第二轮日", new[]{
                ("ModResource/AnimationLib/SecondSunWeel_e/Dict/Dict_00.png","bd38a9adb28eb21c286e79d878414645090ae3ef7b7e947bcf87a8948485bcab"),
                ("ModResource/AnimationLib/SecondSunWeel_e/Dict/Dict_01.png","38f88b9310aaadacbedf98c4dce41ae31c212cf6c4b6e4f17db2d2d1a7602cd6"),
                ("ModResource/AnimationLib/SecondSunWeel_e/Dict/Dict_02.png","ff9f53a089e22381fd2ac0a14658a2c3b7557f03a54d3ed74567fddc5cf5e528"),
                ("ModResource/AnimationLib/SecondSunWeel_e/Dict/Dict_03.png","085772b12deec1c959f5d41f4735c6a5f1855fdb3d7a9b9843d89d07c731cb31"),
                ("ModResource/AnimationLib/SecondSunWeel_e/Dict/Dict_04.png","0bace2b5fea39e1ebc455b14da3920c4e9d74784a0b829edae566c4239f6fffe"),
                ("ModResource/AnimationLib/SecondSunWeel_e/Dict/Dict_05.png","529f5ebc225bd93b2f064e59baed88b98a5bfb9ff4b96c75df7fa921d20cf8c2"),
                ("ModResource/AnimationLib/SecondSunWeel_e/Dict/Dict_06.png","f5e9c06579b83bc3c094ec13f481dc748c5d5e3a383ea8edb06131b1f0d41ba4"),
                ("ModResource/AnimationLib/SecondSunWeel_e/Dict/Dict_07.png","311be8cd2c8b2ebb3cf550591582caf5aaacb399f62849381465e3cd6ce01fa7")}, new[]{0,1,2,3,4,5,6,7}, new[]{
                (PresentationSlot.EnemyDictionaryIcon,"boss_second_sun_last_day")}),
            _=>Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知逐帧图标模块。")
        };
    }
    public void Deactivate(ModuleStopReason reason){ }
}
