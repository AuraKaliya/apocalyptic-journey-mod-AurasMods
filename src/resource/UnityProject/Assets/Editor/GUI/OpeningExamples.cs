using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using AuraTools.Opening;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // Inert illustrations for the four CustomStart master sheets. No scripts, player saves,
        // workshop scans or game assemblies are needed to inspect the editor.
        static string ReferenceAssets=>Aura.Gui.Preview.HostReference.Assets;
        const string StartOverview="CustomStartOverview";
        const string StartRoute="Open/tool:AuraTools/OrdinaryStart";
        const string SolarPack="日耀：烬冠天幕",StarPack="晨星：众生祈愿";
        static readonly (string label,string sample)[] WindowSamples={
            ("角色总览","RoleOverview"),("角色选择","RoleSelection"),("素材预览","MaterialPreview"),
            ("开局 · 总览",StartOverview),("开局 · 卡牌","CustomStartCards"),
            ("开局 · 遗物","CustomStartRelics"),("开局 · 方案","CustomStartPresets"),
            ("开局 · 读牌","CustomStartDetail")
        };
        static bool OpeningSample(string name)=>name.StartsWith("CustomStart",StringComparison.Ordinal);

        static OpeningSession ExampleSession()
        {
            var session=new OpeningSession{Unapplied=true};
            foreach(var (id,name) in new[]{("Wuna","乌娜"),("Loneer","洛奈尔"),("Columbina","哥伦比娅"),("Olimya","奥莉米娅")})
                session.Roles.Add(new Entry{Id=id,Name=name,Provider="Terrias"});
            void Card(string id,string name,int rank,int cost,string effect,string tags="白曜",string type="技能牌",string pack=SolarPack)
            {
                session.Cards.Add(new Entry{Id=id,Name=name,Cost=cost.ToString(),Tier=rank,Rarity=rank,Description=effect,
                    Provider=pack=="基础卡包"?"游戏主体":"Terrias",Pack=pack,PackName=pack,Type=type,Tags=tags,
                    Emphasis="日耀\n余烬\n灼烧\n灼热天幕\n聚焰\n焚毁\n圣冕显化\n圣冕等阶\n日耀系数",
                    Summary=id=="ember_tower"?"余烬和灼烧转为聚焰。\n每转化5层，抽1张牌。":
                        id=="draw_flame"?"吸收目标全部灼烧，转为等量聚焰。":""});
            }
            Card("spark","星火",1,0,"造成5点伤害。给予目标2层灼烧。获得1层日耀。",type:"攻击牌");
            Card("morning_light_bulwark","晨光壁垒",1,1,"获得6点护盾。");
            Card("ember_tower","凝烬成塔",1,1,"将自身所有余烬和灼烧转化为等量聚焰。每转化满5层，抽1张牌。");
            Card("solar_ignition","日耀：引燃",1,1,"敌方全体获得2层灼烧，并立刻生效一次。");
            Card("radiant_flame_slash","耀焰斩",1,1,"造成10（10 + 1 × 日耀系数）点伤害。","白曜 阳炣","攻击牌");
            Card("draw_flame","引炎",1,1,"吸收任意目标的所有灼烧，转化为等量的聚焰。",type:"攻击牌");
            Card("scorching_canopy_card","灼热天幕",1,1,"铺上1层灼热天幕场地，全体获得2层灼烧。");
            Card("solar_origin_core","被燃尽的名字",2,0,"焚毁当前所有手牌，获得等量魔能。");
            Card("solar_return","日耀：回转",2,0,"获得1层日耀，然后抽1张牌。");
            Card("impurity_purge","焚污除秽",2,1,"移除自身所有负面 Buff，并获得等同于这些负面 Buff 总层数的灼烧。");
            Card("burning_star_hex","燃星之咒",2,1,"获得5层聚焰，造成8（8 + 1 × 日耀系数）点伤害。给予目标2层灼烧。",type:"攻击牌");
            Card("burning_crown_oath","燃冠誓言",2,1,"消耗自身所有聚焰。敌方全体获得等同于消耗层数一半的灼烧，并立即生效一次。");
            Card("solar_prayer","太阳圣祷",2,1,"获得2层日耀。将自身的灼烧全部转移给随机一名友方单位。","白曜 阳炣");
            Card("solar_phase_tuning","被珍藏的名字",3,1,"弃置手中所有牌，获得等同弃置牌数的日耀，然后抽3张牌。","白曜 焚毁");
            Card("flamewheel_recurrence","炎轮再临",3,1,"敌方全体的灼烧立即生效2 × N次，N为本场战斗已使用此牌次数 + 1。本次总费用等于N。","白曜 阳炣");
            Card("solar_coronation","日耀：授冕",3,2,"获得3层日耀和2层圣冕显化。",type:"能力牌");
            Card("crown_radiance","冠冕威光",3,2,"敌方全体获得6层灼烧。若场上存在灼热天幕，全体目标的灼烧立即生效圣冕等阶层数等量次数。");
            Card("blazing_crown_collapse","炽冕崩落",3,3,"对敌方全体造成40（40 + 圣冕等阶 × 日耀系数）点伤害。若没有圣冕显化，自身承受等额反噬。随后结束圣冕显化，消耗全部聚焰，自身获得消耗聚焰层数一半的灼烧。",type:"攻击牌");
            Card("afterglow_omen_card","圣庭净裁",3,5,"消除目标除灼烧和焚身外的所有 Buff，每消除一种，给予目标1层灼烧。若没有圣冕显化，自身承受同样的效果。","保留 白曜 湮灭");
            Card("spirit_ball","精灵球",3,1,"对一名可捕获敌人进行捕获检定。\n基础成功率为10%，目标每损失1%生命，成功率提高0.8%，最高90%。\n成功时记录该精灵。携带未满则加入背包，否则进入仓库。","保留 湮灭",pack:"更多的次元");

            // Fixed list from NormalMapManager, build 25641160. Attribute bonuses happen in-game.
            Card("card_1","法杖敲头",1,1,"造成5点伤害。","","攻击牌","基础卡包");
            Card("card_2","魔能屏障",1,1,"获得5点护盾。","保留","技能牌","基础卡包");
            Card("card_3","冥想针剂",3,0,"抽2张卡牌。","焚毁","消耗技能牌","基础卡包");
            Card("card_4","无锋重刃",1,1,"对所有敌人造成6点伤害。","","消耗攻击牌","基础卡包");
            Card("burningcard_1","火雨术",1,1,"对所有敌人造成4点伤害，并给予2层灼烧。","","攻击牌","基础卡包");
            Card("burningcard_2","炽焰新星",1,1,"对目标造成6点伤害，并给予2层灼烧。","","消耗攻击牌","基础卡包");
            session.BaseDeck.AddRange(new[]{"card_1","card_2","card_1","card_2","card_1","card_2","card_2","burningcard_1","card_4","card_3","burningcard_2"});

            void Relic(string id,string name,int rank,string effect,string pack=SolarPack)
            {
                session.Relics.Add(new Entry{Id=id,Name=name,Tier=rank,Rarity=rank,Description=effect,Type="遗物",
                    Provider="Terrias",Pack=pack,PackName=pack});
            }
            Relic("DimStarStone","黯淡星石",1,"回合开始时，随机获得1层正面 Buff。",StarPack);
            Relic("LoneerStarStonePouch","洛奈尔的星石袋",2,"战斗开始时，额外获得1个备用星石袋。",StarPack);
            Relic("BlackSunCross","黑日十字",3,"每回合开始的抽牌结束后，手牌中每有1张诅咒，获得1层愿力。回合结束时，每层愿力恢复相当于最大生命值1%的生命，且不消耗愿力。",StarPack);
            Relic("FoxHarp","狐女的竖琴",3,"每向敌方施加2次负面 Buff，随机清除自身1种负面 Buff。同一次施加无论层数多少，只计1次。",StarPack);
            Relic("TimelessClock","无刻时钟",4,"每行动3次，随机使1张费用大于0的手牌在本场战斗中费用变为0。",StarPack);
            Relic("morning_shard","晨辉碎片",1,"战斗开始时，获得2层日耀。");
            Relic("ember_cloak_lining","烬衣衬布",1,"回合开始时，移除1层灼烧，获得2层聚焰。");
            Relic("solar_prism","日心棱镜",1,"战斗开始时，获得1层日耀。每回合第一次获得日耀后，额外获得1层元素。");
            Relic("blazing_sundial","曜阳日晷",1,"回合开始时，至多4名带有灼烧的敌人获得1层无力和1层腐朽。");
            Relic("sun_orbit_mirror","环日镜",2,"每行动3次，获得1层聚焰，对随机敌人施加3层灼烧。");
            Relic("burning_calamity_wind_belt","燃灾风带",2,"回合开始时，至多4名带有灼烧的敌人各使随机另一名敌人获得3层灼烧。");
            Relic("coronation_throne","授冕圣座",2,"每场战斗第一次获得圣冕显化后，抽2张牌并回复2点魔能。");
            Relic("sun_bottle","太阳瓶",2,"回合开始时，随机一名带有灼烧的敌人，其灼烧立刻生效一次。");
            Relic("ash_charm","灰烬护符",3,"回合结束时，获得等于自身灼烧层数的余烬和护盾。");
            Relic("gathered_flame_charm","聚焰护符",3,"自身灼烧层数增加后，获得等量的聚焰。");
            Relic("solar_phase_dial","日相刻盘",3,"回合开始时，根据日耀层数最多触发三种效果。4+抽1张牌，8+获得1点魔能，12+全体灼烧立刻生效一次。");
            Relic("miniature_sunwheel","小型日轮",3,"回合开始时，获得自身负面 Buff 总层数等量的聚焰，敌方全体获得你日耀层数的灼烧。");
            Relic("blazing_crown_heart","炽冠圣心",4,"战斗开始时，获得8层日耀、1层圣冕显化，为场地铺上2层灼热天幕。");

            var plan=session.Draft;
            plan.PerRole=true;
            plan.Global.CardsMode=plan.Global.RelicsMode="replace";
            foreach(var (id,count) in new[]{("spark",3),("solar_return",2),("solar_ignition",4),("draw_flame",2),("solar_coronation",3),("blazing_crown_collapse",1)})
                plan.Global.Cards.AddRange(Enumerable.Repeat(id,count));
            plan.Global.Relics.AddRange(new[]{"morning_shard","sun_orbit_mirror","sun_bottle","gathered_flame_charm","solar_phase_dial","blazing_crown_heart","ash_charm"});
            var wuna=plan.Global.Copy();
            wuna.Role="Wuna";
            wuna.Cards.AddRange(new[]{"spirit_ball","spirit_ball"});
            wuna.Relics[5]="miniature_sunwheel";wuna.Relics[6]="blazing_crown_heart";
            plan.Roles.Add(wuna);
            var loneer=plan.Get("Loneer",true);
            loneer.RelicsMode="replace";
            loneer.Relics.AddRange(new[]{"DimStarStone","LoneerStarStonePouch","TimelessClock"});
            plan.Get("Columbina",true).CardsMode="native";
            session.Saved=plan.Copy();
            session.Applied=new Plan{Global=plan.Global.Copy()};
            var solar=plan.Copy();
            solar.Name="烬冠天幕";
            var star=loneer.Copy();
            star.CardsMode="replace";star.Cards.AddRange(session.BaseDeck);
            var dimensions=session.Applied.Copy();
            dimensions.Name="次元旅人";dimensions.Global.Cards.Insert(0,"spirit_ball");
            session.Presets.Add(solar);
            session.Presets.Add(new Plan{Name="星谱回响",PerRole=true,SingleRole="Loneer",Roles={star}});
            session.Presets.Add(dimensions);
            return session;
        }

        static OpeningEditor ExampleEditor(OpeningSession session,string name)
        {
            var editor=new OpeningEditor(session);
            switch(name)
            {
                case "CustomStartCards":editor.Open("Cards","Wuna","白曜",SolarPack,"solar_ignition");break;
                case "CustomStartDetail":
                    var ball=session.Cards.First(x=>x.Id=="spirit_ball");
                    ball.Summary="对可捕获敌人进行检定。\n目标生命越低越易捕获。\n成功率 10%～90%。";
                    ball.Explanation="保留　回合结束后，这张卡留在手中。\n湮灭　从牌组中永久移除此卡。";
                    editor.Open("Cards","Wuna","精灵球","","spirit_ball");
                    editor.Render();editor.Invoke("Pick.0",InventoryCell.InspectAction);break;
                case "CustomStartRelics":editor.Open("Relics","Wuna","","","blazing_crown_heart","Terrias");break;
                case "CustomStartPresets":editor.Open("Presets");break;
                default:editor.Open("Overview");break;
            }
            return editor;
        }

        static Sprite OpeningIllustration(InventoryCell item,List<Object> temporary)
        {
            string id=item.Art;
            string relative=item.ArtKind switch
            {
                "Career" when id=="Wuna"=>"Resources/Characters/Wuna/Avatar",
                "Career"=>"ModResource/Images/Icon/"+id+"2",
                "Relic"=>"ModResource/Images/Relic/Terrias/"+id,
                "Card" when id=="spirit_ball"=>"ModResource/Images/Card/MoreDimension/spirit_ball",
                "Card"=>"ModResource/Images/Card/Terrias/"+id,
                _=>throw new InvalidDataException("Unknown preview art slot "+item.ArtKind)
            };
            string path=Path.Combine(Application.dataPath,"../../Terrias",relative+".png");
            if(item.ArtKind=="Card"&&NativeIcon(id) is {} native)
            {
                path=Path.Combine(ReferenceAssets,"GameResources/Icon/Card",native+".png");
                if(!File.Exists(path))return null; // Unpacked host art is optional and never copied into the project.
            }
            return ExampleSprite(relative,path,temporary);
        }
        static void ApplyExampleFrame(InventoryCell cell,RectTransform view,List<Object> temporary)
        {
            if(cell.Style is not ("Card" or "Large")||!view.TryGetComponent<CardDisplay>(out var display))return;
            if(NativeIcon(cell.Art)!=null||cell.Art=="spirit_ball")
            {
                if(Directory.Exists(ReferenceAssets))
                    display.SetFrame(OpeningFrame(cell.Curse?"银卡":cell.Rank==3?"彩卡":cell.Rank==2?"金卡":"铜卡",temporary),null);
                return;
            }
            const string prefix="Resources/Media/Cards/Frames/solar/";
            Sprite Load(string file)=>ExampleSprite(prefix+file,Path.Combine(Application.dataPath,"../../AuraTools",prefix+file+".png"),temporary);
            display.SetFrame(Load("frame"),Load("background"));
        }
        static string NativeIcon(string id)=>id switch
        {
            "card_1"=>"法杖敲头","card_2"=>"魔能屏障","card_3"=>"冥想针剂","card_4"=>"无锋重刃",
            "burningcard_1"=>"火雨术","burningcard_2"=>"炽焰新星",_=>null
        };
    }
}
