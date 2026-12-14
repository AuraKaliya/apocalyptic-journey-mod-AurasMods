using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
namespace Terrias.Presentation;
public sealed partial class SolarOrbit
{
    private static readonly ResourceDescriptor[] Files={
        RoleVisualResources.Effects,
        new ResourceDescriptor("Orbit.Trail",ResourceKind.Image,new Version(1,0,0),"Resources/Media/RoleVisuals/WunaOrbitTrailMask.png","28ddd2813632d94510e1d1c7f412e2ee78b8084ac45efcbd9935b5155fd8235d",ResourceSyncPolicy.SyncFromHost),
        RoleVisualResources.Noise,
        new ResourceDescriptor("Orbit.Atlas",ResourceKind.Image,new Version(1,0,0),"Resources/Media/RoleVisuals/Flame02_16x4.png","83b579fb46c6a590d5a612a31ae2721a3c5d22786854a57e8618162e25cfdf02",ResourceSyncPolicy.SyncFromHost)};
    private static readonly CharacterOrbitLayer[] Layers={
        new CharacterOrbitLayer("assets/terrias/visuals/materials/wunaorbitfireback.mat",new Dictionary<string,float>{["_TerriasNoiseScale"]=2.0f,["_TerriasDistortion"]=0.08f,["_TerriasAlphaCutoff"]=0.01f,["_TerriasAlphaSoftness"]=0.12f,["_TerriasFlowSpeed"]=0.34f},new Dictionary<string,string>{["_TerriasCoreColor"]="#FFF5B8D8",["_TerriasEdgeColor"]="#FF7A26A8",["_TerriasSmokeColor"]="#35100822"}),
        new CharacterOrbitLayer("assets/terrias/visuals/materials/wunaorbitfirefront.mat",new Dictionary<string,float>{["_TerriasNoiseScale"]=2.35f,["_TerriasDistortion"]=0.11f,["_TerriasAlphaCutoff"]=0.01f,["_TerriasAlphaSoftness"]=0.1f,["_TerriasFlowSpeed"]=0.48f},new Dictionary<string,string>{["_TerriasCoreColor"]="#FFFFC8F0",["_TerriasEdgeColor"]="#FF9C36D8",["_TerriasSmokeColor"]="#42100828"}),
        new CharacterOrbitLayer("assets/terrias/visuals/materials/wunaorbitfireback.mat",new Dictionary<string,float>{["_TerriasNoiseScale"]=2.45f,["_TerriasDistortion"]=0.18f,["_TerriasAlphaCutoff"]=0.03f,["_TerriasAlphaSoftness"]=0.08f,["_TerriasFlowSpeed"]=0.48f},new Dictionary<string,string>{["_TerriasCoreColor"]="#FFE9A0C0",["_TerriasEdgeColor"]="#E85A1A94",["_TerriasSmokeColor"]="#38140C30"}),
        new CharacterOrbitLayer("assets/terrias/visuals/materials/wunaorbitfirefront.mat",new Dictionary<string,float>{["_TerriasNoiseScale"]=3.1f,["_TerriasDistortion"]=0.24f,["_TerriasAlphaCutoff"]=0.035f,["_TerriasAlphaSoftness"]=0.07f,["_TerriasFlowSpeed"]=0.68f},new Dictionary<string,string>{["_TerriasCoreColor"]="#FFF8B8E8",["_TerriasEdgeColor"]="#FF6C20C8",["_TerriasSmokeColor"]="#45140C34"})};
}
