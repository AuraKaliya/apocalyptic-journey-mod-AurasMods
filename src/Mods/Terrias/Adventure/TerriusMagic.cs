using Aura.Core.Api.Adventure.Worlds;
using Aura.Core.Api.GUI;

namespace Terrias.Adventure;

internal static class TerriusMagic
{
    const string Art="Resources/GUI/World/";
    static GuiText T(string cn,string tw,string en,string ja)=>new(cn,tw,en,ja);
    internal static readonly WorldMagic Book=new(Art+"Arcana.png",Art+"Grimoire.png",Art+"HeliosSeal.png",3600,155,4,
        new[]{
            new WorldSpell("attack",WorldArt.Strike,4,WorldUnlock.Known,
                T("焰羽","焰羽","Ember","焔羽"),
                T("伤害 4。碎冰每层追加 4，击碎日蚀外环可减伤 4。","傷害 4。碎冰每層追加 4，擊碎日蝕外環可減傷 4。",
                    "Deal 4, plus 4 per preceding Rime. Shatter reduces Eclipse by 4.","威力4。直前の霜1層につき追加4。砕氷で日蝕を4軽減。")),
            new WorldSpell("frost",WorldArt.Frost,3,WorldUnlock.Known,
                T("霜花","霜花","Rime","霜華"),
                T("伤害 3。接在火后生成雾幕，全队免伤。","傷害 3。接在火後生成霧幕，全隊免傷。","Deal 3. After fire, mist protects the whole party.","威力3。火の直後に霧を生み全員を守る。")),
            new WorldSpell("guard",WorldArt.Ward,1,WorldUnlock.Known,
                T("日轮盾","日輪盾","Sun ward","日輪盾"),
                T("反击 1，自身免伤。队友日蚀减伤 4，与碎冰不叠加。","反擊 1，自身免傷。隊友日蝕減傷 4，與碎冰不疊加。",
                    "Block and counter for 1. Allies take 4 less from Eclipse once, even with Shatter.","反撃1、自身を守る。日蝕を4軽減。砕氷と重複しない。")),
            new WorldSpell("echo",WorldArt.Repeat,3,WorldUnlock.Relay,
                T("复唱","複唱","Reprise","復唱"),
                T("复现上一道术式。首发时造成 3 点伤害。","復現上一道術式。首發時造成 3 點傷害。","Repeat the preceding spell. Deal 3 if first.","前の術式を再現。先頭なら威力3。"),
                T("定音棱镜","定音稜鏡","Tuning prism","調律のプリズム"),
                T("校准镜塔时，棱镜里传出了我的声音。\n它比我早开口了一秒。","校準鏡塔時，稜鏡裡傳出了我的聲音。\n它比我早開口了一秒。",
                    "The prism spoke in my voice, a second before I did.","調律の時、プリズムから私の声がした。\n私が口を開く一秒前に。")),
            new WorldSpell("mend",WorldArt.Mend,3,WorldUnlock.Shop,
                T("瓶中春","瓶中春","Bloom","瓶の春"),
                T("为全体存活同伴恢复 3 点生命。","為全體存活同伴恢復 3 點生命。","Restore 3 HP to every standing ally.","生存する味方全員のHPを3回復。"),
                T("封春小瓶","封春小瓶","Vial of spring","春の小瓶"),
                T("药铺的婆婆送我一瓶春天。\n瓶塞没开，掌心已长出新芽。","藥鋪的婆婆送我一瓶春天。\n瓶塞沒開，掌心已長出新芽。",
                    "A gift from the apothecary. A bud opened in my palm before I drew the cork.","薬屋でもらった春の小瓶。\n栓を抜く前に掌に芽が出た。")),
            new WorldSpell("nova",WorldArt.Nova,9,WorldUnlock.Win,
                T("落日","落日","Sunfall","落日"),
                T("消耗 2 点生命，造成 9 点火伤。需至少 3 点生命。","消耗 2 點生命，造成 9 點火傷。需至少 3 點生命。","Pay 2 HP to deal 9 fire damage. Requires 3 HP.","HP2を払い火属性の威力9。HP3以上必要。"),
                T("日轮残片","日輪殘片","Shard of dawn","日輪の欠片"),
                T("镜碎时，我听见了圣都的晨钟。\n从此驿站的长夜有了尽头。","鏡碎時，我聽見了聖都的晨鐘。\n從此驛站的長夜有了盡頭。",
                    "The mirror broke. I heard the city bells, and the long night at the outpost ended.","鏡が砕け、聖都の朝の鐘が鳴った。\n宿場の長い夜が終わった。"))
        },
        new[]{
            new WorldLeaf("shop",WorldFold.Sanctuary,4,WorldUnlock.Shop,Art+"Apothecary.png",
                T("圣都药铺","聖都藥鋪","Apothecary","薬屋"),
                T("全队恢复 4 点生命。\n执行后，药铺歇业至明早。","全隊恢復 4 點生命。\n執行後，藥鋪歇業至明早。","Heal everyone for 4. The shop closes today.","全員4回復。薬屋は本日休業。")),
            new WorldLeaf("spire",WorldFold.Reflect,7,WorldUnlock.Relay,Art+"Mirror.png",
                T("环日镜塔","環日鏡塔","Mirror spire","鏡の塔"),
                T("折返镜光，追加 7 点伤害。\n执行后，镜塔关闭至明早。","折返鏡光，追加 7 點傷害。\n執行後，鏡塔關閉至明早。","Reflect 7 damage. The spire closes today.","光を反射し追加7。塔は本日閉鎖。")),
            new WorldLeaf("bell",WorldFold.Delay,0,WorldUnlock.Known,Art+"Skyline.png",
                T("晨钟长廊","晨鐘長廊","Morning bells","暁の回廊"),
                T("本轮镜光停滞。\n执行后，圣都关闭至明早，可在地图扎营。","本輪鏡光停滯。\n執行後，聖都關閉至明早，可在地圖紮營。","Stop this volley. The city closes today. Camp on the map.","今の攻撃を止める。街は本日閉鎖。地図で休める。"))
        });
}
