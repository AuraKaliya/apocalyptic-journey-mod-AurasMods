using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;
namespace AuraTools.Presentation;

public sealed partial class BundledCardMaterials
{
    private static readonly (string Path,string Hash) BundleFile=("Resources/Media/Cards/Effects/auratools_visuals","86c4c152671028c36f177c2c3c9254c67b04d92d8349d35148d178623da1d669");
    private static readonly Dictionary<string,Preset> Presets=new(StringComparer.Ordinal)
    {
        ["Bundled.Material.FoilHolo"]=new Preset("箔光幻彩","Resources/Media/Cards/Effects/foil-holo/foil.png","0c06eb4d3ef589a969b5599c53fe042378b03fb810ee7a8ce8b170d66805722a",
            bundle=>new CardMaterialStyle(bundle,CardMaterialLayer.Frame,
                "assets/auratoolsexp/visuals/materials/cardframeeffectui.mat","assets/auratoolsexp/visuals/materials/cardframeeffecturp.mat","_FoilTex",
                new Dictionary<string,float>{["_TerriasOverlayMode"]=0f,["_TerriasFrameOnlyOverlay"]=0f,["_TerriasEffectMode"]=0.23f,["_TerriasFoilMode"]=1.603f,["_TerriasFlowSpeed"]=-2f,["_TerriasFlowScale"]=1.603f,["_TerriasEffectIntensity"]=1.093f,["_TerriasRainbowStrength"]=1.25f},
                new Dictionary<string,string>{["_TerriasHoloColorA"]="#FFF0A6FF",["_TerriasHoloColorB"]="#A6F2FFFF",["_TerriasHoloColorC"]="#D2B8FFFF"},
                new[]{new CardMaterialParameter("_TerriasEffectIntensity","效果强度",0f,2f,0.05f),
                    new CardMaterialParameter("_TerriasFlowSpeed","流动方向与速度",-4f,4f,0.1f),
                    new CardMaterialParameter("_TerriasRainbowStrength","虹彩强度",0f,2f,0.05f)},
                new CardVisualMapping("Terrias",null,new string[]{"Terrias_terrias_blazing_crown_collapse"}),"Default","CardFrameEffectURP","UniversalPipeline")),
        ["Bundled.Material.Stardust"]=new Preset("晨星尘辉","Resources/Media/Cards/Effects/stardust/noise.png","7f9d0c07365635d2cc0c462fd6aac1d9ad1487f2f7d603cdfb86f794161ea3e7",
            bundle=>new CardMaterialStyle(bundle,CardMaterialLayer.Frame,
                "assets/auratoolsexp/visuals/materials/cardframeeffectui.mat","assets/auratoolsexp/visuals/materials/cardframeeffecturp.mat","_NoiseTex",
                new Dictionary<string,float>{["_TerriasOverlayMode"]=0f,["_TerriasFrameOnlyOverlay"]=0f,["_TerriasEffectMode"]=1f,["_TerriasFlowSpeed"]=0.72f,["_TerriasFlowScale"]=1.5f,["_TerriasEffectIntensity"]=0.95f,["_TerriasStardustDensity"]=0.46f,["_TerriasStardustTwinkle"]=1.25f,["_TerriasStardustTwinkleSpeed"]=2.15f},
                new Dictionary<string,string>{["_TerriasStardustColorA"]="#F3FBFFFF",["_TerriasStardustColorB"]="#FFE6A8FF"},
                new[]{new CardMaterialParameter("_TerriasEffectIntensity","效果强度",0f,2f,0.05f),
                    new CardMaterialParameter("_TerriasStardustDensity","星尘密度",0f,1f,0.05f),
                    new CardMaterialParameter("_TerriasStardustTwinkleSpeed","闪烁速度",0f,5f,0.1f)},
                new CardVisualMapping("Terrias",null,new string[]{"Terrias_terrias_stellar_overture_start","Terrias_terrias_stellar_overture_sustain","Terrias_terrias_stellar_overture_turn","Terrias_terrias_stellar_overture_close"}),"Default","CardFrameEffectURP","UniversalPipeline")),
    };
}
