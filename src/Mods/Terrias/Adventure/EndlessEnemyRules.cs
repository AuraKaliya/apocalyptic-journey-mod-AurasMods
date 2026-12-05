using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;

namespace Terrias.Adventure;

internal static class EndlessEnemyRules
{
    private const string Mirror="Terrias_terrias_boss_trait_mirror_array";
    private static readonly string[] Traits=
    {
        "SpecialBuff_Law:Supreme","SpecialBuff_BlessedByHeaven","SpecialBuff_Snitch","SpecialBuff_AllogeneicConcentric",
        "SpecialBuff_Phoenix","SpecialBuff_ManInTheMirror","SpecialBuff_believer","SpecialBuff_hunting","SpecialBuff_ThievesKing",
        "SpecialBuff_Law:Judgment","SpecialBuff_Musician","SpecialBuff_ThirstForBlood","SpecialBuff_Twins","SpecialBuff_CAR_HeroBlessing",
        "SpecialBuff_Dragon'sBlood","SpecialBuff_Restrain","SpecialBuff_Irritable","SpecialBuff_CAR_Momentum","SpecialBuff_DesireWitch",
        "SpecialBuff_Joker:King","SpecialBuff_Priest","SpecialBuff_FortuneBoy","SpecialBuff_Hysteresis","SpecialBuff_TrialsOfWisdom",
        "SpecialBuff_BackToBasics","SpecialBuff_Transcendent",Mirror
    };
    internal static readonly ExpeditionEnemies Rules=new ExpeditionEnemies("Terrias_terrias_abyss_blessing",new[]{
        new ExpeditionBuff("buff_resilient"),new ExpeditionBuff("buff_keenedge"),new ExpeditionBuff("buff_vitality"),
        new ExpeditionBuff("buff_rebirth",5),new ExpeditionBuff("buff_extraordinary",10)
    },Traits.Select(id=>new ExpeditionBuff(id)),true,new[]{
        new ModeEncounter("Terrias_terrias_boss_orbit_mirror_array",Mirror,new[]{
            new EncounterEffect(EncounterEffectKind.AddBuff,EncounterTarget.Opponents,2,"buff_burn"),
            new EncounterEffect(EncounterEffectKind.ShieldFromBuffTotal,EncounterTarget.Opponents,1,"buff_burn")
        },Array.Empty<EncounterAction>())
    }).WithDeckIntents(new[]{
        new ExpeditionDeckIntent("Terrias_terrias_enemycard_abyss_life_theft","Terrias_cursecard_abyss_life_theft",2).WithCardHealth(new ExpeditionCardHealth(3,2,5)),
        new ExpeditionDeckIntent("Terrias_terrias_enemycard_abyss_deficit","Terrias_cursecard_abyss_deficit",2)
    });
}
