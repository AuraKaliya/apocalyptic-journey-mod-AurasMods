using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;
namespace AuraTools.Presentation;

public sealed partial class BundledCardFrames
{
    private static readonly Dictionary<string,Frame> Frames=new(StringComparer.Ordinal)
    {
        ["Bundled.Frame.Solar"]=new Frame("日耀",new Image("Resources/Media/Cards/Frames/solar/frame.png","7fcc1b579bb7041bbf46d89b41dda22faa8b08c1682f177a2d0bf1c9c6332d08"),
            new Image("Resources/Media/Cards/Frames/solar/background.png","a835d7697843ee27779f625cc90a2e08e25cf960cb9b472db3096d67cc0b862d"),new CardVisualMapping("Terrias",new string[]{"Terrias_terrias_cardpack_solar_ember_crown_canopy"},new string[]{})),
        ["Bundled.Frame.MorningStar"]=new Frame("晨星",new Image("Resources/Media/Cards/Frames/morning-star/frame.png","99ec60aed4f3b8a2b77aace32252e29fa94c244d8b69d8a626b3ea9007153cb0"),
            null,new CardVisualMapping("Terrias",new string[]{"Terrias_terrias_cardpack_morning_star_overture"},new string[]{"Terrias_terrias_stellar_overture_start","Terrias_terrias_stellar_overture_sustain","Terrias_terrias_stellar_overture_turn","Terrias_terrias_stellar_overture_close"})),
        ["Bundled.Frame.RadiantMoon"]=new Frame("辉月",new Image("Resources/Media/Cards/Frames/radiant-moon/frame.png","fcaf8b3e7b0e16d9ae4c4f2fc941c78e69a644a1280243528a48d072d3bd7d7c"),
            null,null),
    };
}
