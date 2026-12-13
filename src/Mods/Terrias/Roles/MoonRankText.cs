using System.Collections.Generic;

namespace Terrias.Roles;

internal static partial class MoonConstellations
{
    private static readonly IReadOnlyDictionary<string,string> TravelerDisplay=new Dictionary<string,string>{
        ["Name"]="命之座-旅人座",
        ["Description"]="1层：获得50层超凡。\n2层：每回合开始时获得10%最大生命值护盾。\n3层：获得100层超凡。\n4层：每回合开始时获得1点魔能。\n5层：获得100层超凡。\n6层：每回合开始时全队获得300层超凡、20%最大生命值的护盾、2点魔能。",
        ["Name_zh-Hant"]="命之座-旅人座",
        ["Description_zh-Hant"]="1層：獲得50層超凡。\n2層：每回合開始時獲得最大生命值10%的護盾。\n3層：獲得100層超凡。\n4層：每回合開始時獲得1點魔能。\n5層：獲得100層超凡。\n6層：每回合開始時全隊獲得300層超凡、最大生命值20%的護盾、2點魔能。",
        ["Name_en"]="Constellation - Traveler",
        ["Description_en"]="Level 1: Gain 50 Transcendence.\nLevel 2: At the start of each round, gain a shield equal to 10% of Max HP.\nLevel 3: Gain 100 Transcendence.\nLevel 4: At the start of each round, gain 1 Power.\nLevel 5: Gain 100 Transcendence.\nLevel 6: At the start of each round, all player characters gain 300 Transcendence, a shield equal to 20% of Max HP, and 2 Power.",
        ["Name_ja"]="命ノ星座・旅人座",
        ["Description_ja"]="1層：超凡を50得る。\n2層：各ターン開始時、最大HP10%分のシールドを得る。\n3層：超凡を100得る。\n4層：各ターン開始時、魔力を1得る。\n5層：超凡を100得る。\n6層：各ターン開始時、味方キャラクター全員が超凡を300、最大HP20%分のシールド、魔力を2得る。",
    };
    private static readonly IReadOnlyDictionary<string,string> DoveDisplay=new Dictionary<string,string>{
        ["Name"]="命之座-御月鸽座",
        ["Description"]="1层：触发【月】反应时，全体存活玩家和投影获得1点魔能，生命上限提高各自进战时最大生命的1%（至少1点）。\n2层：引力值达到50时，额外触发一次引力干涉。\n3层：获得100层超凡。\n4层：触发引力干涉时，增加自身50点血量上限。\n5层：获得100层超凡。\n6层：处于月之领域时，每次成功出牌的行动者获得80层超凡。",
        ["Name_zh-Hant"]="命之座-御月鴿座",
        ["Description_zh-Hant"]="1層：觸發【月】反應時，全體存活玩家與投影獲得1點魔能，生命上限提高各自進戰時最大生命的1%（至少1點）。\n2層：引力值達到50時，額外觸發一次引力干涉。\n3層：獲得100層超凡。\n4層：觸發引力干涉時，增加自身50點生命上限。\n5層：獲得100層超凡。\n6層：處於月之領域時，每次成功出牌的行動者獲得80層超凡。",
        ["Name_en"]="Constellation - Lunar Dove",
        ["Description_en"]="Level 1: When a Lunar Reaction triggers, each living player and projection gains 1 Power and 1% of their starting Max HP (minimum 1).\nLevel 2: When Gravity Value reaches 50, trigger Gravity Interference one additional time.\nLevel 3: Gain 100 Transcendence.\nLevel 4: When Gravity Interference triggers, increase this character's Max HP by 50.\nLevel 5: Gain 100 Transcendence.\nLevel 6: While Moon Domain is active, each successful card play grants its user 80 Transcendence.",
        ["Name_ja"]="命ノ星座・御月鳩座",
        ["Description_ja"]="1層：【月】反応発動時、生存しているプレイヤーと投影全員が魔力を1得て、戦闘開始時の最大HPの1%（最低1）だけ最大HPが増加する。\n2層：引力値が50に達した時、引力干渉を追加で1回発動する。\n3層：超凡を100得る。\n4層：引力干渉発動時、自身の最大HPが50増加する。\n5層：超凡を100得る。\n6層：月の領域展開中、カードを使用した味方が超凡を80得る。",
    };
}
