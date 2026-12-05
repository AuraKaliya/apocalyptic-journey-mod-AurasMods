using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

public sealed class EndlessAbyssModule : ICoreModule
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
        new[]{"enemy_10048","enemy_10027","enemy_10060","enemy_10055"}).WithThemes(Themes.Select(t=>new ExpeditionTheme(t.Id,t.Title,t.Pack)));
    internal static StartField ThemeDeck()=>new StartField(StartSlot.Deck,Themes.Select(t=>new StartOption(t.Id,BaseDeck.Concat(t.Cards))),
        defaultOption:"academy_required");
    public Result<Unit> Activate(ICoreSession session)
    {
        var modes=session.GetService<IAdventureModeApi>();if(!modes.IsSuccess)return Result<Unit>.Failure(modes.Error);
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var legacy=new ExpeditionLegacySource("Terrias_EndlessSea","TerriasEndlessSea","Terrias_EndlessAbyssEvacuation");
        var registered=modes.Value.RegisterMode(runtime.Value,new ModeSpec("EndlessAbyss","无尽深渊","Normal",Array.Empty<ModeSectionSpec>(),new[]{ThemeDeck()}).WithExpedition(Cycle.WithLegacy(legacy)));
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
