using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;

namespace Terrias.Presentation;

/// <summary>Native career fields reference these package images. ChoiceIcon is already declared by the
/// archive rail. Shared fields on the same image have one release with multiple explicit uses.</summary>
internal static class WitchAppearanceResources
{
    private const string Wuna="Terrias_wuna_wuna",Loneer="Terrias_loneer_loneer",
        Columbina="Terrias_columbina_columbina",Olimya="Terrias_olimya_olimya";

    private static ResourceDescriptor Image(string subject,string id,string path,string digest,params ResourceUse[] uses)
    {
        var asset=new ResourceDescriptor("Appearance."+id,ResourceKind.Image,new Version(1,0,0),
            "ModResource/Images/"+path+".png",digest,ResourceSyncPolicy.SyncFromHost);
        foreach(var use in uses)asset=asset.WithUsage(use,subject,ResourceVisibility.Internal);
        return asset;
    }
    internal static readonly IReadOnlyList<ResourceDescriptor> All=new[]
    {
        Image(Wuna,"Wuna.Avatar","Avatar/WuNa","10a76faf7f5bd841cb8b68a87a8a0b891c8ac08bd5a73ce778a2263dd35a180b",ResourceUse.Avatar),
        Image(Wuna,"Wuna.Dialogue","Dialogue/WuNa","1d7b41a4c8027c377eb645ac9b375b57603e24248deade06e0cf85cef2085bb5",ResourceUse.DialoguePortrait),
        Image(Wuna,"Wuna.Career","CareerImage/WuNa","cd116b121ce7f9850c0058c6a27111494551654560436ec7fdd25f4e284a11d6",ResourceUse.CareerPortrait),
        Image(Wuna,"Wuna.Character","Character/WuNa","cd116b121ce7f9850c0058c6a27111494551654560436ec7fdd25f4e284a11d6",ResourceUse.CharacterPortrait,ResourceUse.BattlePortrait),
        Image(Loneer,"Loneer.Avatar","Icon/Loneer2","573b4919b58f77b89ccf5e392a4abba107e688066fae675139375b612ac250af",ResourceUse.Avatar),
        Image(Loneer,"Loneer.Dialogue","Dialogue/Loneer","9f1d665274beb5dd06996168785c508807f4c17eb7427a2db64fdd10ab974f66",ResourceUse.DialoguePortrait),
        Image(Loneer,"Loneer.Character","Character/Loneer","8888ddb7b39c13219071999a8b14fe6104a99cb7612c2d7373d34d5cf7962fa0",ResourceUse.CharacterPortrait,ResourceUse.BattlePortrait,ResourceUse.CareerPortrait),
        Image(Columbina,"Columbina.Avatar","Icon/Columbina2","2b4e01af15460346f27e5dd26f7399379a6c5c0a51e80716a065b7d2ea176a9e",ResourceUse.Avatar),
        Image(Columbina,"Columbina.Career","CareerImage/Columbina","77cd1f665c600cdd90551d239b74e2f624ea596e3940e130ceea768d16bc47c2",ResourceUse.CareerPortrait),
        Image(Columbina,"Columbina.Character","Character/Columbina","4116e2855aebac42a7130405630dd823b51c91b8f9188da6565c7d090f8022ef",ResourceUse.CharacterPortrait,ResourceUse.BattlePortrait),
        Image(Olimya,"Olimya.Avatar","Icon/Olimya2","7cb3668397ff634f5131a24c37d759d577ac4561be772055e86607b383eab47f",ResourceUse.Avatar),
        Image(Olimya,"Olimya.Career","CareerImage/Olimya","d1053d06a592b47e2bba8dbeed0f721e591fd79b4d6eb331767fdf6f657a7d2c",ResourceUse.CareerPortrait),
        Image(Olimya,"Olimya.Character","Character/Olimya","d1053d06a592b47e2bba8dbeed0f721e591fd79b4d6eb331767fdf6f657a7d2c",ResourceUse.CharacterPortrait,ResourceUse.BattlePortrait)
    };
}
