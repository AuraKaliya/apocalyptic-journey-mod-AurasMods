using System.Linq;
using Aura.Core.Api.Adventure.Modes;

namespace Terrias.Adventure;

internal static class EndlessExpedition
{
    private static readonly string[] BaseDeck={"card_1","card_1","card_1","card_2","card_2","card_2","card_2","card_3","card_3","card_4","burningcard_1"};
    private static readonly (string Id,string Title,string? Pack,string[] Cards)[] Themes=
    {
        ("academy_required","学院必修",null,new[]{"card_14","healcard_3","healcard_1","healcard_1"}),
        ("church_defense_tactics","教廷防卫技战术","cardpack_3",new[]{"counterattackcard_8","counterattackcard_2","counterattackcard_4","card_14"}),
        ("chrono_journey","时空奇旅","cardpack_4",new[]{"timekeeper_1","timekeeper_12","timekeeper_13","luckycard_9"}),
        ("black_witchcraft","黑色巫术","cardpack_6",new[]{"ReturnAgain_9","ReturnAgain_2","ReturnAgain_2","card_6"}),
        ("serpent_from_shadows","蛇自阴影中袭来","cardpack_7",new[]{"Crowdfundingcard_49","Crowdfundingcard_7","healcard_1","healcard_1"}),
        ("aldrin_oracles","奥尔德林诸神谕","cardpack_9",new[]{"combo_1","combo_8","Crowdfundingcard_16","card_8"}),
        ("chaos_ensemble","混沌乐团","cardpack_12",new[]{"Crowdfundingcard_43","Crowdfundingcard_41","luckycard_8","luckycard_8"}),
        ("bloodfiend_lineage","血鬼谱系综述","cardpack_14",new[]{"blood_9","blood_11","healcard_8","perceivecard_5"}),
        ("origin_of_elements","万物元素之始","cardpack_15",new[]{"elementscard_1","elementscard_6","elementscard_13","card_15"}),
        ("spell_sequence","法术序列","cardpack_18",new[]{"universalcard_1","SpellCard_8","universalcard_20","perceivecard_5"}),
        ("supreme_rituals","超位仪式","cardpack_19",new[]{"ritualcard_3","ritualcard_15","ritualcard_1","card_7"})
    };
    internal static readonly ModeExpedition Cycle=new ModeExpedition(3,7,5,new[]{"enemy_10007","enemy_10015","enemy_10022","enemy_10033","enemy_10020",
        "enemy_10029","enemy_10046","enemy_10047","AbyssPhantom_abyssphantom_abyss_brood_matron","enemy_10061","enemy_10032","enemy_10059"},
        new[]{"enemy_10048","enemy_10027","enemy_10060","enemy_10055"}).WithThemes(Themes.Select(t=>new ExpeditionTheme(t.Id,t.Title,t.Pack)))
            .WithEnemies(EndlessEnemyRules.Rules)
            .WithCombat(new ExpeditionCombat(6,new ExpeditionStatCurve(.14,.007,1.30,.05,80,.25,.025,.50,1.12,1.20,1.30),
                new ExpeditionStatCurve(.025,.0007,1.12,.02,8,.25,.0075,.15,1.05,1.08,1.12),new[]{
                    new ExpeditionVictoryReward(1,null,2,1,new[]{new[]{1}}),new ExpeditionVictoryReward(3,null,2,1,new[]{new[]{2}}),
                    new ExpeditionVictoryReward(5,false,3,1,new[]{new[]{1,2,3},new[]{1,2,3}}),new ExpeditionVictoryReward(5,true,5,1,new[]{new[]{3,4}}),
                    new ExpeditionVictoryReward(7,false,5,0,new[]{new[]{1,2,3,4},new[]{2,3,4}}),new ExpeditionVictoryReward(7,true,5,1,new[]{new[]{3,4}})}))
            .WithCardRules(new ExpeditionCardRules("Burnout","Crack","Fragmented",3,new ExpeditionLegacyTags("裂痕",
                "TerriasEndlessSeaStarterCardInstance","TerriasEndlessSeaPurifiedCardInstance","TerriasRuntimeMarkers",
                "TerriasEndlessSeaStarterDeckBaseline","TerriasAbyssCrackTemporaryFragmented","TerriasAbyssCrackCount","remove-burnout")));
    internal static StartField ThemeDeck()=>new StartField(StartSlot.Deck,Themes.Select(t=>new StartOption(t.Id,BaseDeck.Concat(t.Cards))),
        defaultOption:"academy_required");
}
