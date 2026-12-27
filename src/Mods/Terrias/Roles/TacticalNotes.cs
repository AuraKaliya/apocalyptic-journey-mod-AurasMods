using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using static Aura.Core.Api.Combat.TacticalEffect;

namespace Terrias.Roles;

internal static class TacticalNotes
{
    internal const string Version="Solar.8-Moon.4-Gold.1-Morning.1";
    internal static Result<Unit> Register(ICoreSession session)
    {
        var api=session.GetService<ITacticalKnowledgeApi>();
        if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        const string sun="Terrias_terrias_",wuna="Terrias_wuna_wuna";
        const string moon=ColumbinaMoon.Career;
        var registered=api.Value.Register(Version,new TacticalKnowledge[]
        {
            new(wuna+"_grave_song","圣庭墓曲","余烬至少 31 点。消耗全部余烬，按原生命上限的相应百分比回复（向下取整，至少 1），再按每消耗 1 点余烬提高 1 点生命上限。全场施加消耗量一半（向下取整）的灼烧，自身获得烬衣清除灼烧与焚身，再立即触发全场灼烧。友方也会受影响。冷却 4 回合。",
                SpendEmber|IgniteAllies|Heal,skillCareer:wuna,resource:sun+"ember",minimum:31),
            new(wuna+"_white_sun_prayer","白曜圣祷","为队伍当前手牌追加焚毁和一次性白曜，获得一张零费的日耀：授冕。冷却 5 回合。",AllySupport,skillCareer:wuna),
            new(wuna+"_coronation_token","日耀：授冕","白曜圣祷生成的牌。获得 2 层日耀和 2 层圣冕显化。"),
            new(sun+"solar_coronation","日耀：授冕","获得 3 层日耀和 2 层圣冕显化。"),
            new(sun+"blazing_crown_collapse","炽冕崩落","全体敌人分别承受 40 加系数乘冕阶的伤害。系数受日耀、聚焰和该敌方灼烧影响，有圣冕显化时翻倍。没有圣冕显化时自身还会承受最高一击。移除圣冕显化和聚焰，并按原聚焰的一半给自己施加灼烧。",Attack|AllEnemies|SelfDamageWithoutStatus,40,resource:sun+"solar_crown"),
            new(sun+"spark","星火","基础伤害 5，向目标施加 2 层灼烧，自身获得 1 层日耀。",Attack,5),
            new(sun+"solar_ignition","日耀：引燃","全体敌人获得 2 层灼烧，立即触发一次。",Attack|AllEnemies),
            new(sun+"draw_flame","引炎","吸收目标的全部灼烧，转化为等量聚焰。"),
            new(sun+"solar_return","日耀：回转","获得 1 层日耀，抽 1 张牌。"),
            new(sun+"gathered_flame_shield","聚炎护盾","消耗全部聚焰，获得 6 加聚焰层数的护盾。",Shield,6),
            new(sun+"ember_cloak_card","烬衣","按自身灼烧与焚身总层数的一半获得护盾，再获得烬衣并清除这两种状态。",Shield),
            new(moon+"_eternal_tide","万古潮汐","获得 20 层引力涟漪。冷却 3 回合。",skillCareer:moon),
            new(moon+"_homesickness","她的乡愁","对全体敌人造成自身最大生命值 30% 的水元素伤害，随后铺设月之领域。冷却 7 回合，获得卡牌时也会缩短冷却。",Attack|AllEnemies,skillCareer:moon),
            new(sun+"flower_sea_moon_night","花海的月夜","对全体敌人施加草元素附着，再按结算时最大生命值的 20% 获得护盾。",Shield|AllEnemies),
            new(sun+"kuutar_morning_mist","晨雾中的库塔尔","抽一张牌，获得 3 层引力涟漪。"),
            new(sun+"moon_homecoming_night","月亮回家的夜晚","按使用时手牌中持有的伴月纪闻分别生效。其一增加 2 魔能并抽 1 张牌，其二增加 5 层引力涟漪，其三使下一张牌额外生效一次。"),
            new(sun+"frostmoon_new_god","霜月的新神","铺设月之领域，没有霜月月髓时获得一层。"),
            new(sun+"moon_offering","供奉","焚毁另一张手牌，按其当前应扣魔能每点回复 10% 最大生命。不能打出的手牌也可以被选中。",Heal|BurnOne),
            new(sun+"ember","余烬","每层提高自身伤害 1%，灼烧结算前等量抵消。"),
            new(sun+"ember_cloak","烬衣","获得时及下回合开始清除自身灼烧与焚身。"),
            new(sun+"solar_radiance","日耀","行动时获得层数 5 倍的超凡。通常上限 12，乌娜上限 15。授冕时按当时的日耀确定冕阶，分界为 1、4、8、12、15 层。"),
            new(sun+"radiant_flame_slash","耀焰斩","对所选敌人造成 10 加日耀系数的伤害。系数为日耀的两倍，加聚焰的三分之一和目标灼烧的一半，各项向下取整。有圣冕显化时系数翻倍。",Attack,10),
            new(sun+"solar_prayer","太阳圣祷","获得 2 层日耀。自身有灼烧时将全部灼烧转给随机友方，需留意队友的生命。",MayBurnAllies),
            new(sun+"burning_star_hex","燃星之咒","先获得 5 层聚焰，再按新的日耀系数加 8 对目标造成伤害，施加 2 层灼烧。",Attack,8),
            new(sun+"solar_phase_tuning","被珍藏的名字","弃掉手牌，每实际弃掉一张获得一层日耀，然后抽三张。"),
            new(sun+"scorching_flow_reclaim","灼流回收","目标有灼烧时立即触发一次，把触发后剩下的灼烧转化为自己的聚焰。",Attack),
            new(sun+"impurity_purge","焚污除秽","把自身移除的负面状态层数合计，转为等量灼烧。"),
            new(sun+"flamewheel_recurrence","炎轮再临","本战每打出一次增加后续费用。按累计使用次数的两倍触发全体敌人的灼烧，灼烧耗尽时停止。",Attack|AllEnemies),
            new(sun+"eclipse_hex","蚀天之咒","目标再获得等同其当前灼烧的层数，至少 8 层，随后立刻触发灼烧。",Attack),
            new(sun+"solar_scorching_light","浴火","先触发自身灼烧，按触发前层数的两倍给全体敌人施加灼烧。",Attack|AllEnemies),
            new(sun+"burning_calamity","燃灾","按目标灼烧的一半向下取整，给其他敌人施加灼烧，再立即触发原目标的灼烧。",Attack|AllEnemies),
            new(sun+"burning_crown_oath","燃冠誓言","消耗全部聚焰。至少消耗两层时，向敌方全体施加消耗量一半的灼烧并立即触发。",Attack|AllEnemies,resource:sun+"gathered_flame"),
            new(sun+"morning_light_bulwark","晨光壁垒","按 6 加当前日耀系数获得护盾。系数取日耀的两倍加聚焰的三分之一，有圣冕显化时系数翻倍。",Shield,6),
            new(sun+"solar_origin_core","被燃尽的名字","焚毁当前手牌，每实际焚毁一张获得 1 点魔能。"),
            new(sun+"ember_tower","凝烬成塔","移除自身全部余烬与灼烧，转为等量聚焰。每转化 5 层抽一张牌。",SpendEmber,resource:sun+"ember"),
            new(sun+"gathered_flame_cycle","聚炎轮转","获得聚炎轮转。监测到自身灼烧增加时按增加量获得聚焰。"),
            new(sun+"smoke_erosion","烟蚀","造成 7 加目标灼烧层数的伤害。如果目标原有负面状态，再施加 2 层灼烧。",Attack,7),
            new(sun+"afterglow_omen_card","圣庭净裁","将目标灼烧与焚身以外的状态按移除种数转成灼烧。缺少圣冕显化时也会转化自身。",SelectEnemy),
            new(sun+"scorching_canopy_card","灼热天幕","铺设一层灼热天幕，全场获得 2 层灼烧。自身有烬衣时清除自己的灼烧和焚身。",AllEnemies|MayBurnAllies),
            new(sun+"canopy_return","天幕再临","铺设两层灼热天幕。没有烬衣时自身获得 3 层灼烧。全体敌人获得 3 层灼烧并立即触发。",Attack|AllEnemies),
            new(sun+"radiant_oath","启辉誓言","获得 3 层日耀。已有灼热天幕时抽一张牌，否则铺设天幕。"),
            new(sun+"crown_radiance","冠冕威光","全体敌人获得 6 层灼烧。已有灼热天幕时，按当前冕阶次数触发全场灼烧，可能波及队友。",Attack|AllEnemies|MayBurnAllies),
            new(sun+"solar_eclipse","日蚀","全体敌人获得 3 层灼烧。已有灼热天幕时还会追加负面状态，并随机移除各敌人一种正面状态。",AllEnemies),
            new(sun+"gathered_flame","聚焰","回合开始获得等量灼烧和 10 倍层数的超凡。提前用聚炎护盾会消耗全部聚焰。"),
            new(sun+"body_burn","焚身","回合开始，每层按最大生命的 1% 加 1 承受真实伤害，随后移除。可用烬衣提前清除。"),
            new(sun+"moon_chronicle_i","伴月纪闻·其一","进入手牌时，本场战斗魔能上限和当前魔能各加 1。持有时会让月亮回家的夜晚回能并抽牌。"),
            new(sun+"moon_chronicle_ii","伴月纪闻·其二","进入手牌时本次冒险的最大生命增加 5。持有时会让月亮回家的夜晚增加引力涟漪。"),
            new(sun+"moon_chronicle_iii","伴月纪闻·其三","入手时按最大生命的 10% 获得护盾。持有时会让月亮回家的夜晚强化下一张牌。"),
            new(sun+"luonnotar","努昂诺塔","获得 30 层重生，将随机一张伴月纪闻置入本场弃牌堆。此时还没有触发入手效果。",resource:"buff_rebirth"),
            new(sun+"new_moon_blessing","新月的祝福","获得 30 金币和 90 真理之晶，结算以实际到账为准。"),
            new(sun+"gravity_ripple","引力涟漪","行动后对随机敌人造成最大生命 3% 的水元素伤害，至少 1。按伤害个位数累积引力值，消耗一层涟漪。",resource:sun+"gravity_value"),
            new(sun+"gravity_value","引力值","从低于阈值升至 50 获得 1 魔能，达到 75 抽一张牌。达到 100 触发引力干涉并清空。星级会改变额外触发。"),
            new(sun+"dendro_core","草原核","轮到持有者时每层造成 10 点真实伤害，随后移除。提前触发元素反应可能消耗这些层数。"),
            new(sun+"frozen","冻结","轮到持有者时跳过一次行动并移除。元素反应可能提前解除。"),
            new(sun+"moonlight","月华","回合结束时获得等同月华层数的锋锐和强韧。"),
            new(OlimyaGold.Career+"_golden_touch","点金","选择一名敌人施加黄金化。冷却 3 回合。优先在多段攻击前使用。",SelectEnemy,skillCareer:OlimyaGold.Career,resource:sun+"olimya_goldenized"),
            new(sun+"olimya_goldenized","黄金化","持续到该敌人本回合结束，不叠加。每段伤害按实际损失的生命与护盾之和结算金币。投影单独获得，使魔与精灵归主人。"),
            new(sun+"wager","押注","支付真实金币，数额为 50 加当前真实金币的十分之一（向下取整），获得等量伪金。",resource:sun+"false_gold"),
            new(sun+"fortune_throw","豪掷千金","每次生效都要支付 1000 金币，先扣伪金。对原目标进行六次检定，造成真实伤害。每次打出只飞升一次。",Attack,resource:sun+"false_gold"),
            new(sun+"display_wealth","展示财力","弃掉其余手牌，每实际弃一张获得一张押注。会失去手中的防御与组合牌。"),
            new(sun+"gilded_butterfly","鎏金蝴蝶","给当前手牌附上黄金梦。之后新抽到的牌不会因本次效果获得这个标记。"),
            new(sun+"blank_check","空头支票","先按真金与伪金之和验资。满千不足百万抽 3 张并回 1 魔能，满百万不足十亿获得百万护盾，满十亿获得多种强化。之后获得 1000 伪金和三回合后到期的 2000 债务。",PossibleShield,resource:sun+"debt_due_3"),
            new(sun+"golden_dreamland","黄金梦乡","把全部伪金的一半向下取整兑换为真实金币。全部债务提前到下一回合到期。",resource:sun+"debt_due_1"),
            new(sun+"false_gold","伪金","本场战斗有效。豪掷千金和偿债优先扣伪金，战斗结束清空。"),
            new(sun+"debt_due_1","债务·1回合","下回合抽牌及入手结算后到期。先用伪金再扣真实金币，不足会弃掉全部手牌并清空魔能。战斗结束作废。"),
            new(LoneerMorning.Career+"_morning_star_prayer","晨星祈愿","触发自然晨星。正常完成后本战黑石上限减少 2，最低为 1。冷却 2 回合。未获得收益且发放失败时恢复原冷却。",skillCareer:LoneerMorning.Career)
        });
        if(!registered.IsSuccess||api.Value is not IKnowledgePublisher publisher)return registered;
        using var data=typeof(TacticalNotes).Assembly.GetManifestResourceStream("Aura.Knowledge.Terrias.json");
        if(data==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"缺少 Terrias 战斗知识。");
        using var reader=new System.IO.StreamReader(data);
        return publisher.RegisterLibraryJson(reader.ReadToEnd());
    }
}
