using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;

namespace Terrias.Presentation;

internal sealed partial class WitchArchive
{
    // Shared table illustrations for the archive and the card workshop.
    // A table path is only a lookup key. Never resolve an arbitrary filesystem path.
    private static readonly Dictionary<string,string> linkedImages=new(StringComparer.Ordinal)
    {
        ["Mods/Terrias/ModResource/Images/Card/MoreDimension/fate_star"]="6982d49982826bf1d0bd0862b71c04741c4a3d3d27734f7296d987953757bbd4",
        ["Mods/Terrias/ModResource/Images/Card/MoreDimension/xin_bian"]="a8aa84abf4a84ede9390c21e74509441b51e1092c6b8f715168dad797bfa302c",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/borrow"]="4a9ea9867cdbad92d434320f215fc223b92357149827894e86c3e4e775b5b687",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/change"]="40be54b993fbb037437f688bb4fcc56a746a7e9d164cddec2b5e18ef5353bea2",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/cleanse"]="c09f1bf131d9be2d4ec5010d6e74fa832c791d9fc09a31cb3802af733901096e",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/encore"]="42712e89e29ec273abcd761ec9214fcc1eedae4abdb93fe71e67fc4a55e8b976",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/faces"]="62b152ed907594a59944bfcb34d81f968f4660e4035fe59f05e51c0bfddf5581",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/gild"]="01483baab098ab55f1b03b5cb05d5aa7c5f41a07aa7cad54fce1722cdd7db356",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/initial"]="a93700d5740e221a024c7b50b6f9fec759972b8f7ffe3e3be5b2bc62032f0bf7",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/other"]="ef6b3c4a2a995c3708b1529ec61b81c0cfb7b99668f64971e0e02327d0474103",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/smile"]="33a422066fb94a5d5869116ccdd0011ed13f7c958ec642dbc44a4803bd341098",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/sorrow"]="09f311b432d76f3b4d9bbb2bdc758914a46befcd1799bf40795a011734a6c844",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/switch"]="3b8f28f33a40b7d3218ed3cef01b3ed7382aafc30686b3458770d716cb8567b5",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/trace"]="7f19fc9cc0b93072dc1dfba56f73f8e1864b69bcf4a818f06aae19a6decb865e",
        ["Mods/Terrias/ModResource/Images/Card/ThousandSelves/unity"]="33a177d6eec8fbedb01e1095798f7960adede50abb1af5265c5cb810797fe371",
        ["Mods/Terrias/ModResource/Images/Buff/Area/MoonDomain"]="ad8b3192da717b15d1a8a2a8fa535ba1ca5d72c6e64b0d1bec94d2e1a8efaa37",
        ["Mods/Terrias/ModResource/Images/Buff/GenshinImpact/FrostmoonMarrow"]="29cf55f0cb199d0b980b20da988f98591499b97bcfc3e99382116801870fb465",
        ["Mods/Terrias/ModResource/Images/Buff/GenshinImpact/GravityRipple"]="b7dd135b5a20f3e9499b142822985f0f5fa278d1d1480aae7ffaa85cc297bcb3",
        ["Mods/Terrias/ModResource/Images/Buff/GenshinImpact/GravityValue"]="159f2482703a2526579e2f424ae41fcce1c2aa950a0900278f1382e9dd45213b",
        ["Mods/Terrias/ModResource/Images/Buff/GenshinImpact/命之座"]="59e493fcaf8a58096701371e32dd2f658b8dd2191dade7ff7987459a3249c907",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/body_burn"]="4d5b6fe1657bb3b9ac53db45a728dcd3fe41f2a78fcb5571a3a3389dd9de1385",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/ember_cloak"]="56dcc87591f766409f5ad6666422b6225a5861d4ada9500a513818ca93506b7f",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/gathered_flame"]="738d17707393a7029a8268f69822b726ff0792194eab676dc100575260be1bdb",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/miracle_clock"]="1ce067212aa064a69bdf60856670a43e25488d8e73455d0c247edaae7f638962",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/moonlight"]="92ff594de68afda659e7be8aca7eb1fea32e7d91eb18a7eaa4a9d42133052540",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/resonance"]="7c2e0c1af43dfa794abeb6d236555f3110b47ee2aa65081cfe085f2b9510c5f9",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/scorching_canopy"]="0e300f49b0eac558e57d3fdedddb88af233940c0b45f017f229e9cec77afc8b2",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/solar_crown"]="03db73c697dc5cefe2f1c95d6867ef29662cb3d4df428bc14ec85150e0f6b639",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/solar_crown_tier"]="7e35abdc4d93ca579c3f372deaf4f7938510709b7718a548a8567c78eafe3c9d",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/solar_radiance"]="ce81635214417a80066737640844e1105c6c0102fb4be0d4e7b4ffc418207460",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/star_blessing"]="ec40192c6fc608a6cda16ba81ff72d5adf1a7db40291b81b7cf1127018fc7467",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/star_score"]="79ae1e0a93798c2cd8d070acc8fe985f0df472a88618164af624626326378308",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/star_stage"]="af81de8baee31931833145c9f72a017db3111f0bb15ae1119c5bf58256590136",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/star_stone_pouch"]="605dcf9e9ecbbf0aa1838fec70ac598bdb7a9e119a2df9c6a54096cc7ee24601",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/starlight"]="6423f90766bdc06fdd110c7fe8d9f7652b9186ddc29269285564681c68204247",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/wuna_ember"]="7b30ac15460847990ec2e6b8bdf4fdd814108bff7f0a6e7ea0d6716f6e674a58",
        ["Mods/Terrias/ModResource/Images/Buff/Terrias/黄金化"]="67599ed90b435c4cde075d2ac931bbcf578c7de2df61a8ee0c80c0a1f86159ba",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/flower_sea_moon_night"]="270bf984b423467e29ceaa0de89e972d443f28e5221030f76aacd9e931a94266",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/frostmoon_new_god"]="ef7cc8b7c83232222248d3a1cbd409a7e2dfd1ff98753082203567e02c557cfb",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/kuutar_morning_mist"]="594023e366cb2e41e165e87c1c8fc796b70d8a1cb1f1cf9af10caad55fec793c",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/luonnotar"]="ed89107c1b40c5ab7f0c1a757520f22f97352760e4977e51688903cccf2b39f2",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/moon_chronicle_i"]="66fd6689424051db9d12e2e74ea39289043362c0aa5fb9c99b438c89979cf4b7",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/moon_chronicle_ii"]="52302d5c95488c43264dd2b4e7c54e62cab0849691cf7c916d975b3510fb5dd7",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/moon_chronicle_iii"]="4664f0a5e66ce531d2021715c456f566c8ff7eb3ab76f869d50582ad281ffb1f",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/moon_homecoming_night"]="ba4163cad2814e853cf185c5113b18da0a5e1066cf2ec0483ed1e4315c7586ab",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/moon_offering"]="a16ef28389d420a11b237433950d4f8d641433f6768e553302cf9b34a8612f6f",
        ["Mods/Terrias/ModResource/Images/Card/GenshinImpact/new_moon_blessing"]="17c0880c017b2a1309e16267586e9cee1127eba677549246d26d33e4303fbdd8",
        ["Mods/Terrias/ModResource/Images/Card/Gold/展示财力"]="52b4c9a328bedda71e1a116ee31f2a3dca168648423142656c4ba8e75fdd8881",
        ["Mods/Terrias/ModResource/Images/Card/Gold/押注"]="45da285ac71075548e52146e6652384363a5912bdb132b772e4cac569c532fcf",
        ["Mods/Terrias/ModResource/Images/Card/Gold/空头支票"]="37e0316d50dee699f413fb8d63df598e2ce6937e02994bc75c64d0cc320bf14b",
        ["Mods/Terrias/ModResource/Images/Card/Gold/豪掷千金"]="d09aa21ff7295d2d003cb4179cc6791ebc815bdb5bd75c53531da938e593de5d",
        ["Mods/Terrias/ModResource/Images/Card/Gold/鎏金蝴蝶"]="dbbdb2e4e88729d88c56921a2828f09dedce920257d211a01d9a8fc02b54e03d",
        ["Mods/Terrias/ModResource/Images/Card/Gold/黄金梦乡"]="826c582403578fa47682107828fae56876e8cac831800be25fd26f4e8d388ad2",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/WitchStarScore"]="353799b3cb7771754f72ee9f5c98f6003302fadf9314380fd94e3f470d4aad43",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/all_beings_aspect"]="5938fe14c9ddabe21aad3453ec5b4b30a78277d769529148024a916ef12675df",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/all_beings_ferry"]="7bf3cb54484f49cb87d02d3291a2906ec445719b40f914eadc57c409613ca2a1",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/all_beings_wish"]="c86670648e0bb0db796b319ef367e981c7450c63c0fddfd12421ad23df014111",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/morning_star_afterglow"]="53704f44a072c0c07f51862373ad897aa68d0011f9fbcc91bcfe230968096ed7",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/morning_star_elegy"]="c1de6eb864025077ba0d9fc6e67e1147908935f8f00a9c93b5d97c2c924182a5",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/omen_transfer"]="3a8167891010545c1eab3927d21f0fd1f6dd3889afa586d88353e51a38e0bb0f",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/reverse_formula"]="d5fd43c373e2efa5f3c138062afa3e3f942edbf1a6dfaa7b2a707b1cfb99acb3",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/stellar_overture_close"]="d7345e8886fe3f0ff599dd6e4d637888c45ed6090c08f30fe50678d3a547a4ba",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/stellar_overture_start"]="5094231228a5bc66cd6234fda1e62dd731a84940af79cfb822c5ff0995dad8b3",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/stellar_overture_sustain"]="0e9366d38339243499376431a6a947f7ed314d7e1a50b89998b8d1d2c26e4a29",
        ["Mods/Terrias/ModResource/Images/Card/Loneer/stellar_overture_turn"]="0af995db3221296300cccf57eeb814c574842f70c146569bd16dbaa0393941f4",
        ["Mods/Terrias/ModResource/Images/Card/MoreDimension/bai_bian"]="0979160e405f1ad58f9118e064216c285a0e193e8d22c26ac1a0a64fee5eab2a",
        ["Mods/Terrias/ModResource/Images/Card/MoreDimension/help_me"]="2929f0d95090825b48f871913fa118ff9a0b4a0daa37ad6ef9f40cab20b1209a",
        ["Mods/Terrias/ModResource/Images/Card/MoreDimension/spirit_ball"]="5256e9cb1a7b8074a2ff1571c8b82e6bd6e1a49e3a174e7c2f3c9ab71a25c59f",
        ["Mods/Terrias/ModResource/Images/Card/MorningStar/blank_star_score"]="ac3f313914304658bc5b21369143c4fc9186e5c0a3b6fee1bb5cdb3d1057fc46",
        ["Mods/Terrias/ModResource/Images/Card/MorningStar/meter_rewrite"]="c227aba03e245e9f43bb7f47b3c6371f022cab2d8d3912316e039434e8a44f45",
        ["Mods/Terrias/ModResource/Images/Card/MorningStar/morning_star_stage"]="9ddd793c75f31e5d93ba2a437cc5f23e5ad057d3adbe00fc7f88c0a0653d2fce",
        ["Mods/Terrias/ModResource/Images/Card/MorningStar/prewritten_measure"]="ab5220bf2efcd4111fc54a9ca9b27f0d978d23b010d274fc730ea368d16eb446",
        ["Mods/Terrias/ModResource/Images/Card/MorningStar/rest_mark"]="b7eeab423d4e86606318dd3ed14adf9564b95fd05e956554ab3c34ef18e12733",
        ["Mods/Terrias/ModResource/Images/Card/MorningStar/star_map"]="a067a700c668428a83f4c3506fec67f77f5dab75f2447b8c0f35ec061818ac7a",
        ["Mods/Terrias/ModResource/Images/Card/MorningStar/star_orbit_transpose"]="7eb57c7b127855d9295a495b6876b2a609b216dd3b6eea3bd4478f0856e42637",
        ["Mods/Terrias/ModResource/Images/Card/MorningStar/star_score_echo"]="9a1901d0e88b89ac3f03cea61538a057717c83f86ed1f033bb60e947783f755b",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/afterglow_omen_card"]="08697fe0474e4bb067ada85b3893c5ab682c252d70a4a58681e6eb9255b6fca8",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/blazing_crown_collapse"]="13a45760892a01a113a53c1eaadedc25b62e642d0ec1ea07b49bc24db1f90f64",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/burning_calamity"]="b46e7fe881f4845a28f4937ffa9182b83a69175eae40fcf96c596fe3a24ac509",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/burning_crown_oath"]="79c22b08ff8cfffbcd86af0f222c89efa055f30f8e5156844ca3195ede51b1fd",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/burning_star_hex"]="ae70cf921fe4f67451377f82e7e94cf4b794e20716f130c4ad40ff32abe04b48",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/canopy_return"]="b83a9af6abe9788ca8367b24f1b2ed71571c7b9916167b34a85356b11f148187",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/crown_radiance"]="b59a62af426c6b0c446ac11693fc8f0a38c42b5612fc6c7dff17aa611f8f0bbd",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/draw_flame"]="8404c6798630760d7f990bff5f9b194161116f8d8135d65af9bafb7df802137b",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/eclipse_hex"]="bf1ed247b189d6503380a984b2c35d3fb47a13a98c0be4e7495272d0bc9c9248",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/ember_cloak_card"]="0f07449d36c7847d737dc208bc08a1efd794ece8cd2e4213f5af8dbe9f61120b",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/ember_tower"]="4259d35cb66fc56bb04d943415d04b5af72d4be24f51c788002b67f56981c4dd",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/flamewheel_recurrence"]="e9800e86bd79a1f29acadc3135826ac03ddbd9a605b02454f08c88e7a2bbf698",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/gathered_flame_cycle"]="0b03d3935ab45a037cbffce05af830e7bec12f308891681ee121ac51f8a5298b",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/gathered_flame_shield"]="2afe8c75ce33ba042ab22e4f01dafe5779dac6b3e12267b3371e1671f8561a51",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/impurity_purge"]="60e1c6a00e4b42ca227639921afa6b14514ec4c8609099f08c7fa83bc6c52cf2",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/morning_light_bulwark"]="f6b3532038ad276f13e8357a144012f69a00ce1ae689d672eb6419199d0b4812",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/radiant_flame_slash"]="b7e17cc41d58294af0c35aefb11a4039f44f81a5cdef1b97a05d217e3a3f737c",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/radiant_oath"]="5b49d1cc494a73b2772a47b4c04c93b39105b67d3d6326e4cb0d833d0ea31817",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/scorching_canopy_card"]="8857840178da222df417361587647e766007c913cbad2bbbe8d1050ceadfc973",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/scorching_flow_reclaim"]="fea350022e12c2a1bc0339b4e6e1d6cfb023ad498f7d9ba5659308fe56c7c69a",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/smoke_erosion"]="5a9b60112efc493cf4ff7df84aae8ae5929f57ba959cf97dadb444661c90ef9e",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/solar_coronation"]="9e5f92b840162fcd43255ef657d8156f4f6209f7badeb75d52a7ef82f67b2a17",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/solar_eclipse"]="6df3d20c118f37908ac0f4b0a05af77aa3c962f1f9724abb0439ce740744b418",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/solar_ignition"]="c20e6c41e26b6081bf7e965211b0b57401c3762b65f0724612dcb62cc70989a0",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/solar_origin_core"]="893146177ed94ec1b94cb6af6dcd56a4bcae15fef51b38e779db968a4523b565",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/solar_phase_tuning"]="3bb4596abc2b6a5afd6b8baf5696fa0e9927374c6fdd24ad2d30318708b12127",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/solar_prayer"]="d5af2df1a9d4d65e207e1e52a326189779d3681e7b526dcb16fa7ed4616b7605",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/solar_return"]="1ef4742eb6a938e62684d370604692dd603d01304dbaf9a83974898f06b4c5fb",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/solar_scorching_light"]="05abaae44e8cdcc58ee622a4d0bcae12ed2cafb65ee52bbe3c78b80d8b3a47ea",
        ["Mods/Terrias/ModResource/Images/Card/Terrias/spark"]="bbb2eba7ab16a236ec844b163dbfc96ac665b284cc562cc6949e0c0ebd84e390",
        ["Mods/Terrias/ModResource/Images/CardPack/cardpack_false_gold_dream"]="fec84fe3881bc8397db0b6325f9e8f8aea2f1b36fffdf180fb3b5879dd56b231",
        ["Mods/Terrias/ModResource/Images/CardPack/cardpack_moon_homecoming"]="d26a658604557088bd7282ea5d3f1137bc49755748c7a90f4d4c39868bb10641",
        ["Mods/Terrias/ModResource/Images/CardPack/cardpack_morning_star_overture"]="df1b84456f96448b1b010f06447acd3cd841ae47b4f6b4917da1bc3330c5d694",
        ["Mods/Terrias/ModResource/Images/CardPack/cardpack_solar_ember_crown_canopy"]="45b72e6b0781becdbd198273317e4f77a59591dd018379bbeef43154079725b9",
        ["Mods/Terrias/ModResource/Images/Relic/Terrias/BlackSunCross"]="c28814513a6d069da6f700b1bec57a749ece4a65b3ba65f1bb470912ad74ccd0",
        ["Mods/Terrias/ModResource/Images/Relic/Terrias/DimStarStone"]="d5db75552af1938ec0e513adc4f7ef40d9dc894f1037376245af2744ab0284d1",
        ["Mods/Terrias/ModResource/Images/Relic/Terrias/FoxHarp"]="eb8dcd44a665c7ac0f3237e93b2d09b788bf00f1750d4b3b8c3823d20a11ce04",
        ["Mods/Terrias/ModResource/Images/Relic/Terrias/LoneerStarStonePouch"]="70fa0178dc6539adca569d37a7f3bd55ce2fd99d2b0e397abc085658e4b848ee",
        ["Mods/Terrias/ModResource/Images/Relic/Terrias/TimelessClock"]="657a1cad0a426b82926f9b8d51e76fd8e10a8ed87b769dcc6a8626bf6150a0bf",
        ["Mods/Terrias/ModResource/Images/Skill/EternalTide"]="045b1fc3539473ff623043cdb25df9bde6610b9f282ba025c0fdcc4f5230fcb8",
        ["Mods/Terrias/ModResource/Images/Skill/GraveSong"]="899ccb6dfa69aefd7d70337445f7e250332ab0fc880be7897ce3b26872096830",
        ["Mods/Terrias/ModResource/Images/Skill/Homesickness"]="5eee324734d7d647e8492c93a4d4a0f8a63ea4e74fbc83746bfcf04a3f8808a3",
        ["Mods/Terrias/ModResource/Images/Skill/MorningStarPrayer"]="c43a2f3087b798df5853b6c0ef31f09a2f9d5410456da28413b3eba03728c456",
        ["Mods/Terrias/ModResource/Images/Skill/WhiteSunPrayer"]="c0e98d1d2ddfd7d18e91e0f820fefdd4e43480f44c6142e3a7d975fc8bc64fb1",
        ["Mods/Terrias/ModResource/Images/Skill/点金"]="dabd0c321040fef023f76ebfb195be65cc2778bf134bcb021f7cf13b6e858a04",
    };
    private readonly Dictionary<string,string> linkedAddresses=new(StringComparer.Ordinal);
    private string? LinkedIcon(string icon)
    {
        if(!icon.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase))return icon.Length==0?null:"game:sprite/"+icon;
        return linkedAddresses.TryGetValue(icon,out var known)?known:null;
    }
    private void RegisterLinkedImages()
    {
        const string prefix="Mods/Terrias/";
        foreach(var pair in linkedImages)
        {
            string local="Archive.Link."+pair.Value.Substring(0,20);
            var asset=new ResourceDescriptor(local,ResourceKind.Image,new Version(1,0,0),
                pair.Key.Substring(prefix.Length)+".png",pair.Value,ResourceSyncPolicy.SyncFromHost);
            // Only the curated card illustrations participate in the workshop. Portraits and dependencies stay private.
            if(pair.Key.StartsWith(prefix+"ModResource/Images/Card/",StringComparison.Ordinal))
                asset=asset.WithUsage(ResourceUse.CardRecreation,"*",ResourceVisibility.Creator)
                    .WithUsage(ResourceUse.CardSharing,"*",ResourceVisibility.Creator);
            if(resources.RegisterResource(asset).IsSuccess)linkedAddresses[pair.Key]=session.Provider.Value+"/"+local;
        }
    }
}
