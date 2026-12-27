using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.GUI;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Lot=Aura.Core.Presentation.MarketSheet.Lot;
using Price=Aura.Core.Presentation.MarketSheet.CommandSpec;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            // Use the logical Sprite.rect from build 27493125, including transparent padding.
            // The exported textureRect can be much smaller than the sprite used by ShopUI.
            sealed class ShopSkin : IMarketSkin
            {
                readonly Showcase owner;
                readonly Dictionary<string,Sprite> sprites=new();
                public ShopSkin(Showcase owner){this.owner=owner;}
                public CommonTheme Theme=>CoreCommonBuilder.Theme(owner.library);
                public TMP_FontAsset Font=>null;
                public Sprite Native(string name)
                {
                    if(sprites.TryGetValue(name,out var found))return found;
                    const string shop=Art+"商店/",fresh=shop+"新商店/";
                    Sprite Slice(string file,float x,float y,float w,float h)
                    {
                        var path=Path.Combine(owner.local,file+".png");
                        if(!File.Exists(path))return null;
                        var atlas=ExampleSprite(file,path,owner.pageAssets);
                        var sprite=Sprite.Create(atlas.texture,new Rect(x,y,w,h),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
                        owner.pageAssets.Add(sprite);
                        return sprite;
                    }
                    return sprites[name]=name switch
                    {
                        "Merchant"=>Slice(fresh+"商店可可",0,0,1920,1080),
                        "Shelves"=>Slice(fresh+"底面左",335,0,1057,1080),
                        "BackGround"=>Slice(Art+"局外商店/完整背景/Render 3_00000",0,0,1920,1080),
                        "Backpack"=>Slice(fresh+"遗物底",1138,84,697,926),
                        "@coin"=>Slice(shop+"商店&自由变换信息框",1171,1035,26,27),
                        "@truth"=>Slice(Art+"icon/资源图标",5,0,15,27),
                        "Exit"=>Slice(Art+"局外商店/关闭按钮",127,0,68,67),
                        "Base"=>Slice(fresh+"散件",84,660,217,336),
                        "Frame"=>Slice(shop+"商店&自由变换信息框",1280,1017,65,63),
                        "Rank"=>Slice(fresh+"散件",320,737,64,16),
                        "双生" or "相片" or "铸金"=>Slice("Resources/icon/enchicon/"+name,20,36,74,80),
                        "维瑞之印" or "不可视之子"=>Slice("GameResources/Icon/Card/"+name,0,8,212,197),
                        _=>null
                    };
                }
                public void Paint(Image image,string path,Lot item=null)
                {
                    Sprite sprite=null;
                    if(path.Contains("/"))
                    {
                        string file=Path.Combine(Application.dataPath,"../../Terrias/ModResource/Images",path+".png");
                        sprite=ExampleSprite(path,file,owner.pageAssets);
                    }
                    else if(path!="")sprite=Native(path);
                    image.sprite=sprite;image.enabled=sprite;image.preserveAspect=true;image.color=Color.white;
                }
                public void Frame(CardDisplay display,InventoryCell cell)
                {
                    if(cell==null)display.SetFrame(null,null);
                    else ApplyExampleFrame(cell,(RectTransform)display.transform,owner.pageAssets);
                }
                readonly List<(TMP_Text data,Text label)> labels=new();
                Text metric;
                public void Adapt(UnityEngine.Component view)
                {
                    // A disabled TMP component still runs Awake when its parent opens.
                    // Keep the data node inactive and mirror its layout under the same mask.
                    foreach(var data in view.GetComponentsInChildren<TMP_Text>(true))
                    {
                        data.gameObject.SetActive(false);
                        var child=Rect("PreviewText",data.transform.parent);
                        child.SetSiblingIndex(data.transform.GetSiblingIndex()+1);
                        var t=child.gameObject.AddComponent<Text>();
                        t.font=owner.font;t.raycastTarget=false;
                        t.alignment=data.alignment==TextAlignmentOptions.TopLeft?TextAnchor.UpperLeft:
                            data.alignment==TextAlignmentOptions.MidlineLeft?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter;
                        t.fontStyle=data.fontStyle.HasFlag(FontStyles.Bold)?FontStyle.Bold:FontStyle.Normal;
                        t.fontSize=Mathf.RoundToInt(data.fontSize);t.alignByGeometry=true;
                        t.resizeTextForBestFit=data.enableAutoSizing;
                        t.resizeTextMinSize=Mathf.RoundToInt(data.fontSizeMin);t.resizeTextMaxSize=Mathf.RoundToInt(data.fontSizeMax);
                        if(data.name=="Description"){t.lineSpacing=.84f;t.resizeTextMinSize=Mathf.FloorToInt(data.fontSizeMax*.79f);}
                        t.supportRichText=data.richText;
                        labels.Add((data,t));
                        if(data.name=="Paragraph")metric=t;
                    }
                    Canvas.preWillRenderCanvases+=Sync;
                }
                public float Height(TMP_Text label,string value,float width)
                {
                    var settings=metric.GetGenerationSettings(new Vector2(width,10000));
                    return metric.cachedTextGeneratorForLayout.GetPreferredHeight(value,settings)/metric.pixelsPerUnit;
                }
                void Sync()
                {
                    foreach(var (data,label) in labels)
                    {
                        if(!label||!data)continue;
                        var original=data.rectTransform;var target=label.rectTransform;
                        target.anchorMin=original.anchorMin;target.anchorMax=original.anchorMax;
                        target.pivot=original.pivot;target.sizeDelta=original.sizeDelta;
                        target.anchoredPosition=original.anchoredPosition;
                        label.text=data.text;label.color=data.color;
                    }
                }
                public void Dispose(){Canvas.preWillRenderCanvases-=Sync;labels.Clear();sprites.Clear();}
            }
            // Illustrative values only. No game state, player files or online transactions.
            static Lot Exhibit(string id)
            {
                Lot Sample(string title,string image,string cost,int tier,string text,string type)=>new Lot
                {
                    Name=title,Icon=image,Type=type,Cost=cost,Card=cost==""?"":id,Rarity=tier.ToString(),
                    Summary=text,Description=text
                };
                return id switch
                {
                        "solar_origin_core"=>Sample("被燃尽的名字","Card/Terrias/solar_origin_core","0",2,"焚毁当前所有手牌，获得等量魔能。","技能牌"),
                        "ember_cloak_card"=>Sample("烬衣","Card/Terrias/ember_cloak_card","0",1,"根据自身灼烧与焚身层数获得护盾。","技能牌"),
                        "solar_return"=>Sample("日耀：回转","Card/Terrias/solar_return","0",2,"获得1层日耀，然后抽1张牌。","技能牌"),
                        "spark"=>Sample("星火","Card/Terrias/spark","0",1,"造成伤害。给予目标2层灼烧，获得1层日耀。","攻击牌"),
                        "morning_light_bulwark"=>Sample("晨光壁垒","Card/Terrias/morning_light_bulwark","1",1,"获得护盾。","技能牌"),
                        "gathered_flame_shield"=>Sample("聚炎护盾","Card/Terrias/gathered_flame_shield","1",2,"消耗所有聚炎，获得护盾。","技能牌"),
                        "ember_tower"=>Sample("凝烬成塔","Card/Terrias/ember_tower","1",1,"将自身余烬和灼烧转化为聚炎。","技能牌"),
                        "burning_calamity"=>Sample("燃灾","Card/Terrias/burning_calamity","1",2,"将目标一半的灼烧施加给其他敌人，目标的灼烧生效一次。","攻击牌"),
                        "solar_ignition"=>Sample("日耀：引燃","Card/Terrias/solar_ignition","1",1,"敌方全体获得2层灼烧，并立刻生效一次。","技能牌"),
                        "flamewheel_recurrence"=>Sample("炎轮再临","Card/Terrias/flamewheel_recurrence","1",3,"敌方全体的灼烧立即生效，次数随本场使用次数增加。","技能牌"),
                        "draw_flame"=>Sample("引炎","Card/Terrias/draw_flame","1",1,"吸收目标的灼烧，转化为聚炎。","攻击牌"),
                        "scorching_flow_reclaim"=>Sample("灼流回收","Card/Terrias/scorching_flow_reclaim","1",2,"目标的灼烧生效一次，移除灼烧并获得等量聚炎。","攻击牌"),
                        "star_score_echo"=>Sample("晨星：复奏","Card/MorningStar/star_score_echo","2",3,"复奏最近完成的谱句，然后进行谱曲。","技能牌"),
                        "solar_prayer"=>Sample("太阳圣祷","Card/Terrias/solar_prayer","1",2,"获得2层日耀，转移自身灼烧。","技能牌"),
                        "morning_star_stage"=>Sample("晨星：星台","Card/MorningStar/morning_star_stage","2",3,"获得1层星台。","技能牌"),
                        "radiant_flame_slash"=>Sample("耀焰斩","Card/Terrias/radiant_flame_slash","1",1,"造成随日耀系数变化的伤害。","攻击牌"),
                        "scorching_canopy_card"=>Sample("灼热天幕","Card/Terrias/scorching_canopy_card","1",1,"铺上1层灼热天幕场地，全体获得2层灼烧。","技能牌"),
                        "crown_radiance"=>Sample("冠冕威光","Card/Terrias/crown_radiance","2",3,"敌方全体获得6层灼烧。","技能牌"),
                        "gathered_flame_cycle"=>Sample("聚炎轮转","Card/Terrias/gathered_flame_cycle","2",2,"获得轮转：聚焰。","能力牌"),
                        "solar_coronation"=>Sample("日耀：授冕","Card/Terrias/solar_coronation","2",3,"获得3层日耀和2层圣冕显化。","能力牌"),
                        "eclipse_hex"=>Sample("蚀天之咒","Card/Terrias/eclipse_hex","2",2,"施加灼烧并立即生效一次。","攻击牌"),
                        "blazing_crown_collapse"=>Sample("炽冕崩落","Card/Terrias/blazing_crown_collapse","3",3,"对敌方全体造成伤害。","攻击牌"),
                        "afterglow_omen_card"=>Sample("圣庭净裁","Card/Terrias/afterglow_omen_card","5",3,"清除目标的其他效果，保留灼烧与焚身。","技能牌"),
                        "morning_shard"=>Sample("晨辉碎片","Relic/Terrias/morning_shard","",1,"战斗开始时，获得2层日耀。","遗物"),
                        "sun_orbit_mirror"=>Sample("环日镜","Relic/Terrias/sun_orbit_mirror","",2,"每行动3次，获得1层聚炎，对随机敌人施加3层灼烧。","遗物"),
                        "sun_bottle"=>Sample("太阳瓶","Relic/Terrias/sun_bottle","",2,"回合开始时，随机一名带有灼烧的敌人，其灼烧立刻生效一次。","遗物"),
                        "solar_phase_dial"=>Sample("日相刻盘","Relic/Terrias/solar_phase_dial","",3,"回合开始时，根据日耀层数触发效果。","遗物"),
                        "spirit_ball"=>Sample("精灵球","Card/MoreDimension/spirit_ball","1",3,"对一名可捕获敌人进行捕获检定。","技能牌"),
                        "fate_star"=>Sample("命星","Card/MoreDimension/fate_star","1",3,"若命之座未达上限，点亮1层。否则四大本源上限增加10点。","技能牌"),
                        "solar_prism"=>Sample("日心棱镜","Relic/Terrias/solar_prism","",1,"战斗开始时，获得1层日耀。","遗物"),
                        "coronation_throne"=>Sample("授冕圣座","Relic/Terrias/coronation_throne","",2,"每场战斗第一次获得圣冕显化后，抽2张牌并回复2点魔能。","遗物"),
                        "burning_calamity_wind_belt"=>Sample("燃灾风带","Relic/Terrias/burning_calamity_wind_belt","",2,"回合开始时，至多4名带有灼烧的敌人各使随机另一名敌人获得3层灼烧。","遗物"),
                        "fox_woman_harp"=>Sample("狐女的竖琴","Relic/Terrias/FoxHarp","",3,"每向敌方施加2次负面效果，随机清除自身1种负面效果。","遗物"),
                        "gathered_flame_charm"=>Sample("聚炎护符","Relic/Terrias/gathered_flame_charm","",3,"自身灼烧层数增加后，获得等量的聚炎。","遗物"),
                        "blazing_crown_heart"=>Sample("炽冠圣心","Relic/Terrias/blazing_crown_heart","",4,"战斗开始时，获得8层日耀。","遗物"),
                        "timeless_clock"=>Sample("无刻时钟","Relic/Terrias/TimelessClock","",4,"每行动3次，随机使1张费用大于0的手牌在本场战斗中费用变为0。","遗物"),
                        "polymorph"=>Sample("百变","Card/MoreDimension/bai_bian","1",3,"选择一个已注册角色，获得本场战斗可用的一次性化身牌。","技能牌"),
                        "heart_change"=>Sample("心变","Card/MoreDimension/xin_bian","1",3,"场上至少有两名敌人未被控制时，使目标下次行动攻击其同伴。","技能牌"),
                        "ash_charm"=>Sample("灰烬护符","Relic/Terrias/ash_charm","",3,"回合结束时，获得等于自身灼烧层数的余烬和护盾。","遗物"),
                        "miniature_sunwheel"=>Sample("小型日轮","Relic/Terrias/miniature_sunwheel","",3,"回合开始时，按负面效果获得聚炎，按日耀层数施加灼烧。","遗物"),
                        "black_sun_cross"=>Sample("黑日十字","Relic/Terrias/BlackSunCross","",3,"每回合开始抽牌后，根据手牌中诅咒数量获得誓约之力。","遗物"),
                        _=>throw new InvalidDataException(id)
                };
            }
            MarketSurface market;
            MarketSheet sampleShop;
            int serial,marketStep;
            static void Hold(Lot lot,int section)
            {
                lot.Section=section;lot.Location=MarketSheet.SectionName(section);lot.HasPrice=true;
                lot.Price=new Price("sell/"+lot.Identity,"+"+(lot.Rank*(lot.Card.Length>0?20:70)));
                lot.Unequip=section==3?new Price("remove/"+lot.Identity,"卸下"):null;
            }
            static MarketSheet SampleShop()
            {
                var data=new MarketSheet{Title="次元商店",HasBackpack=true,ReserveLimit=5,Minimum=13,
                    StockNumber=1,StockTotal=1,Visit="sample",Refresh=new Price("refresh","刷新  1")};
                data.Payment.Name="真理";data.Payment.Icon="@truth";data.Payment.Amount=16557;
                data.Proceeds.Name="金币";data.Proceeds.Amount=150;
                void Group(int section,string names)
                {
                    foreach(string id in names.Split(' '))
                    {
                        var lot=Exhibit(id);
                        lot.Identity=section+"/"+id+"/"+data.Backpack.Count;
                        if(id=="solar_return"||id=="burning_calamity")
                        {
                            lot.Enchant=lot.EnchantIcon=id=="burning_calamity"?"铸金":data.Backpack.Any(x=>x.Enchant=="双生")?"相片":"双生";
                            lot.EnchantText=lot.Enchant switch{"双生"=>"附着卡打出次数 +1。","相片"=>"附着卡获得保留词条。",_=>"附着卡打出时获得 6 金币。"};
                            lot.Keywords="<color=#ffe6a3>日耀</color>\n每次行动时，获得等同于日耀层数5倍的超凡。\n\n<color=#ffe6a3>白曜</color>\n没有圣冕显化时，打出后获得等同本次费用的日耀。已有圣冕显化时，触发一次圣冕显化。";
                            lot.Tags="白曜";
                            if(id=="burning_calamity"){lot.Tags="";lot.Keywords="灼烧生效时，造成伤害。";}
                        }
                        Hold(lot,section);data.Backpack.Add(lot);
                    }
                }
                Group(0,"solar_origin_core ember_cloak_card solar_return solar_return spark morning_light_bulwark gathered_flame_shield ember_tower burning_calamity solar_ignition flamewheel_recurrence draw_flame scorching_flow_reclaim star_score_echo solar_prayer morning_star_stage radiant_flame_slash draw_flame scorching_canopy_card crown_radiance gathered_flame_cycle solar_coronation solar_coronation eclipse_hex blazing_crown_collapse afterglow_omen_card");
                Group(1,"spirit_ball fate_star solar_coronation");
                Group(2,"solar_prism coronation_throne burning_calamity_wind_belt fox_woman_harp gathered_flame_charm blazing_crown_heart timeless_clock");
                Group(3,"morning_shard sun_orbit_mirror sun_bottle solar_phase_dial");
                foreach(string id in "polymorph fate_star heart_change ash_charm miniature_sunwheel black_sun_cross".Split(' '))
                {
                    var lot=Exhibit(id);lot.Identity="offer/"+id;
                    lot.Price=new Price("buy/"+lot.Identity,"8");lot.Location="货架 · 8 真理";lot.HasPrice=true;
                    if(lot.Card!="")
                    {
                        lot.Tags=id=="fate_star"?"保留  湮灭":"焚毁";
                        lot.Summary=id switch
                        {
                            "polymorph"=>"选择一个角色，获得\n本场战斗可用的\n一次性化身牌。",
                            "fate_star"=>"点亮1层命之座。\n已满时，四大本源\n上限增加10点。",
                            _=>"至少两名敌人未被\n控制时，使目标下次\n行动攻击同伴。"
                        };
                        data.Cards.Add(lot);
                    }
                    else data.Relics.Add(lot);
                }
                data.Organize();return data;
            }
            void MarketAction(string key)
            {
                var d=sampleShop;
                if(key=="Close")
                {
                    if(d.Confirm==null)
                    {
                        if(gallery)ShowGame(7);
                        else if(fullView){fullView=false;Draw();}
                        else ShowGame(4);
                        return;
                    }
                    d.Confirm=null;d.ConfirmItem=null;
                }
                else if(key=="accept"&&d.ConfirmItem is {} sold)
                {
                    if(d.Removing){Hold(sold,2);d.Received=sold.Identity;d.Status="已卸下并放入遗物仓库";}
                    else
                    {
                        int amount=int.Parse(sold.Price.Text);
                        d.Proceeds.Amount+=amount;d.Backpack.Remove(sold);
                        d.Status="已出售，金币 +"+amount;d.Received="";
                    }
                    d.Confirm=null;d.ConfirmItem=null;
                }
                else if(key=="refresh")
                {
                    d.Payment.Amount--;d.Cards.Reverse();d.Relics.Reverse();d.Received="";d.Status="货架已刷新";
                    foreach(var x in d.Cards){x.HasPrice=true;x.Price=new Price("buy/"+x.Identity,"8");}
                }
                else if(key.StartsWith("buy/"))
                {
                    var offer=d.Find(key.Substring(4));
                    var item=Exhibit(offer.Identity.Substring(6));
                    item.Identity="new/"+(++serial);
                    d.Payment.Amount-=8;
                    bool card=item.Card!="";
                    Hold(item,card?1:d.Sections[3].Length<6?3:2);d.Backpack.Add(item);
                    if(!card)d.RelicUsed=true;
                    foreach(var x in card?new List<Lot>{offer}:d.Relics)
                    {x.HasPrice=false;x.Price=new Price("sold",card?"已购":"本局已购",false);}
                    d.Received=item.Identity;d.Status=item.Name+(item.Section==3?" 已装备":" 已放入"+item.Location);
                }
                else
                {
                    d.ConfirmItem=d.Find(key.Substring(key.IndexOf('/')+1));d.Removing=key.StartsWith("remove/");
                    d.Confirm=new Price("accept",d.Removing?"确认卸下":"确认出售");
                }
                foreach(var x in d.Cards.Where(x=>x.HasPrice))
                {
                    bool full=d.Backpack.Count(item=>item.Section==1)>=d.ReserveLimit;
                    x.Price=new Price("buy/"+x.Identity,full?"备用牌已满":"8",!full);
                }
                d.Close=new Price("Close",d.Confirm==null?"离开商店":"取消");
                d.Organize();market.Bind(d);
            }
            void DisplayMarket(RectTransform parent,int step)
            {
                sampleShop=SampleShop();serial=0;
                var d=sampleShop;
                if(step==4)
                {
                    var sign=d.Backpack[1];
                    sign.Name=sign.Icon="维瑞之印";sign.Summary=sign.Description="给予1名敌人2层易伤。";
                    sign.Other=new Lot{Name="不可视之子",Icon="不可视之子",Back=true,Card=sign.Card,Cost=sign.Cost,
                        Description="给予所有敌人2层易伤。",Summary="给予所有敌人2层易伤。",Rarity=sign.Rarity,Type="技能牌"};
                }
                if(step==5)
                {
                    var longCard=d.Sections[0].First(x=>x.Card=="solar_coronation");
                    longCard.Tags="白曜";
                    longCard.Keywords=d.Backpack[2].Keywords+
                        "\n\n<color=#ffe6a3>圣冕显化</color>\n持续期间，日耀系数翻倍。授冕时，根据当前日耀层数确定圣冕阶级。"+
                        "\n\n<color=#ffe6a3>圣冕显化 · 各阶效果</color>\n1阶　清除自身所有负面效果，\n转化为等量灼烧。"+
                        "\n2阶　抽1张牌。\n3阶　获得1点魔能。\n4阶　清除自身所有灼烧，\n获得等量聚焰。"+
                        "\n5阶　敌方全体获得5层灼烧，\n并立即触发一次。\n\n结束时消耗阶级值2倍的日耀。";
                }
                d.Organize();
                parent.gameObject.SetActive(false);
                var skin=new ShopSkin(this);
                market=MarketSurface.Create(parent,skin,()=>true,MarketAction,()=>{});
                var counter=market.ToolHost.Find("Merchant");
                counter.GetComponent<Image>().enabled=false;
                var host=TravelPoster(counter,"Olimya",465,805);
                TravelSurface.FitMerchant((RectTransform)counter,host);
                skin.Adapt(market);parent.gameObject.SetActive(true);
                market.Bind(d);
                TravelSurface.FitMerchant((RectTransform)counter,host);
                if(game)MarketTools();
                if(step==0)return;
                var target=step switch{2=>d.Sections[3][0],4=>d.Backpack[1],5=>d.Sections[0].First(x=>x.Card=="solar_coronation"),_=>d.Backpack[2]};
                market.Cursor.Select(target.Identity,step==6);
                if(step==5)market.Cursor.Offsets[0]=Mathf.Max(0,Array.IndexOf(d.Sections[0],target)/2*79-158);
                market.Bind(d);
                if(step==3)MarketAction(target.Price.Key);
            }
            void MarketTools()
            {
                var host=market.ToolHost;
                var old=host.Find("RecordTools");
                if(old)UnityEngine.Object.DestroyImmediate(old.gameObject);
                var stage=Place(host,"RecordTools",0,0,host.rect.width,host.rect.height);
                var dock=ToolboxLayout.Dock(host.rect.width,host.rect.height,false,.135f,bottom:.08f);
                int x=Mathf.RoundToInt(dock.X),y=Mathf.RoundToInt(host.rect.height-dock.Y-dock.Size);
                SceneIcon("toolbox",x,y,70,sceneRail,()=>{
                    sceneRail=!sceneRail;sceneOpen=false;MarketTools();
                },stage);
                if(!sceneRail)return;
                SceneSurface.Frame(Place(stage,"Rail",x+76,y-3,160,76),SceneFrame.Kind.Panel,true);
                foreach(var key in new[]{"Dpt","Book"})
                    SceneIcon(key,x+(key=="Dpt"?83:159),y+3,64,sceneOpen&&sceneTool==key,()=>{
                        sceneOpen=sceneTool!=key||!sceneOpen;sceneSample=0;sceneTool=key;MarketTools();
                    },stage);
                if(!sceneOpen)return;
                var sheet=SceneExample(false,true);
                var panel=ToolboxLayout.Place(host.rect.width,host.rect.height,dock.X,dock.Y,dock.Size,dock.Step,false,sheet.Width,sheet.Height);
                var reader=Place(stage,"Reader",0,0,sheet.Width,sheet.Height);
                SceneSurface.Place(reader,panel.X,host.rect.height-panel.Y-sheet.Height*panel.Scale,sheet.Width,sheet.Height);
                reader.localScale=Vector3.one*panel.Scale;reader.gameObject.SetActive(false);
                SceneSurface.Create(reader,null,SceneAct).Bind(sheet);
                PreviewText(reader.gameObject,pageAssets,font,library);
                reader.gameObject.SetActive(true);
            }
            void DrawMarketGallery()
            {
                var panel=Box(content,"ShopSample",143,0,1490,860);
                DisplayMarket(panel,sampleIndex+1);
                int i=0;
                foreach(string name in new[]{"附魔卡牌","装备遗物","出售确认","双面牌","长文预览","快捷操作"})
                {
                    int which=i++;
                    var tab=Action(content,"Market"+which,name,()=>{sampleIndex=which;Draw();},which==sampleIndex);
                    tab.sizeDelta=new Vector2(230,62);tab.anchoredPosition=new Vector2(-748,315-which*88);
                }
                var full=Action(content,"Open","进入次元商店",()=>ShowGame(7));
                full.sizeDelta=new Vector2(230,62);full.anchoredPosition=new Vector2(-748,-346);
            }
        }
    }
}
