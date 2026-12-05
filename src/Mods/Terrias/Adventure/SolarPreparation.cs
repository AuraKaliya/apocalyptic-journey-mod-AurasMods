using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;

namespace Terrias.Adventure;

internal static class SolarPreparation
{
    private static readonly string[] TechnicalBlessings={
        "dusk_afterheat_recovery","star_clay_doll_placeholder","sandrone_cat_placeholder","origin_strength_50",
        "origin_spirit_50","origin_fortune_50","origin_perceive_50"};
    internal static readonly OpeningPreparation Rules=new OpeningPreparation(11,50,
        new Dictionary<int,int>{{4,2},{3,3},{2,5},{1,5}},
        new[]{"solar_memory_event","SolarMemoryEvent","_event_","card_event","EventCard","事件牌","事件卡"},
        TechnicalBlessings.SelectMany(id=>new[]{id,"Terrias_terrias_"+id}),
        legacyComplete:"Terrias_SolarMemorySetupFinished",legacyDeck:"Terrias_SolarMemoryStarterDeckApplied",
        legacyOrigins:"Terrias_SolarMemoryOriginConfigured",legacyBlessings:"Terrias_SolarMemoryBlessConfigured",
        legacyPacks:"Terrias_SolarMemorySelectedPacks")
        .WithStory(new OpeningStory(new RouteDialogue("Terrias_terrias_solar_memory_opening_1","Terrias_terrias_solar_memory_opening_4"),
            continueIfUnavailable:true,legacySeen:"Terrias_SolarMemoryPostPreparationDialogueSeen"));
}
