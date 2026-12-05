using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
namespace Terrias.Presentation;
public sealed partial class MorningNotation
{
    private static readonly ResourceDescriptor[] Files={
        new ResourceDescriptor("Original.RoleEffects",ResourceKind.Other,new Version(1,0,0),"Resources/Media/RoleVisuals/terrias_visuals","b1c5fd8eef331874793c910298e238d6f8a483c736cf8ce53b47207be2a8abdc",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Orbit.Noise",ResourceKind.Image,new Version(1,0,0),"Resources/Media/RoleVisuals/WunaOrbitTrailNoise.png","17602c577e39579b1d833704a49506f03cf117ab25835017c8f1a1c50f9da10e",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.Back",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/Back.png","a415955ff282b6c15e818e336087630e7ee7a2d22d0bb162639fb4fa4b2d7f92",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.Frame",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/Frame.png","7a003025667522fc1cf541badcda31eb281d68d395a2d46697d63990ff8388d4",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.Opening",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/Opening.png","0612ff6f8e75acc13c727637eb288b95dda305de2f344903d4d28a606f4745d7",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.Sustain",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/Sustain.png","36cc59b8964dc347c7f09d1688fb3019dd5cb6f98f9c873e1320d60d75755cac",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.Turn",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/Turn.png","2e5aa72737d38892f94907399ce0a53dfbe58a6991e978ce6341af51168e9d2c",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.Close",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/Close.png","6c126ce87511256cea36e006b1b42e33adc01a7e05182da6b08014500f25ebb6",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.FlyingOpening",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/FlightOpening.png","79e40176f20c237d0c2a55a60db744ce6a8632a6915abdaf9af9bae1d875e81a",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.FlyingSustain",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/FlightSustain.png","9a9c753838777a6ddb3bc05b9c00d2fe6e7433cfebcc4e6140dc555178b6c4a6",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.FlyingTurn",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/FlightTurn.png","28450fe8bd854216f77ae31768f69eea3ac909cdf5324fed1383e6fcb60e7bf8",ResourceSyncPolicy.SyncFromHost),
        new ResourceDescriptor("Notation.FlyingClose",ResourceKind.Image,new Version(1,0,0),"Resources/Media/Notation/FlightClose.png","847e04c03c74ac14a0f8d3a059a0bb6cedf733f33b285ee581c7528cce796ac1",ResourceSyncPolicy.SyncFromHost)};
    private static readonly CharacterOrbitLayer Hud=new CharacterOrbitLayer("assets/terrias/visuals/materials/starscorehudlit.mat",new Dictionary<string,float>{["_TerriasFlowSpeed"]=0.55f,["_TerriasFlowScale"]=1.2f,["_TerriasEdgeGlow"]=0.35f},new Dictionary<string,string>{["_TerriasGlowColor"]="#FFE08AFF",["_TerriasFlowColor"]="#9DDCFFFF"});
    private static readonly CharacterOrbitLayer Flights=new CharacterOrbitLayer("assets/terrias/visuals/materials/cardusestardust.mat",new Dictionary<string,float>{["_TerriasEffectMode"]=1.0f,["_TerriasFlowSpeed"]=0.72f,["_TerriasFlowScale"]=1.5f,["_TerriasNoiseScale"]=6.2f,["_TerriasDistortion"]=0.004f,["_TerriasEffectIntensity"]=0.95f,["_TerriasEdgeGlow"]=0.12f,["_TerriasStardustGrain"]=0.28f,["_TerriasStardustDensity"]=0.46f,["_TerriasStardustTwinkle"]=1.25f,["_TerriasStardustTwinkleSpeed"]=2.15f,["_TerriasStardustOrbit"]=0.18f,["_TerriasStardustGlowRadius"]=0.18f,["_TerriasStardustGlowPower"]=5.4f,["_TerriasStardustSweepSpeed"]=1.85f,["_TerriasStardustSweepIntensity"]=0.62f,["_TerriasStardustSweepWidth"]=0.045f,["_TerriasEdgeSample"]=2.0f},new Dictionary<string,string>{["_TerriasStardustColorA"]="#F3FBFFFF",["_TerriasStardustColorB"]="#FFE6A8FF"});
}
