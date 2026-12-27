using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.GUI;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            bool sceneOpen,sceneRail,scenePin,sceneInSettings,trialReset;
            string sceneTool;
            int sceneSample;

            void ResetScene(int index)
            {
                sceneInSettings=false;scenePin=trialReset=false;sceneOpen=sceneRail=true;sceneSample=0;
                sceneTool=index==3?"Check":index==4?"Book":"Dpt";
            }

            bool DrawHostPlate(string id)
            {
                // Optional local-only backgrounds from the current build review. Never put game captures in Assets.
                string file=Path.Combine(Output,"SceneTools","check-"+id+".png");
                if(!File.Exists(file))return false;
                var node=Place(content,"HostPlate",0,0,1920,1080);
                var image=node.gameObject.AddComponent<Image>();
                image.sprite=ExampleSprite(id,file,pageAssets);image.raycastTarget=false;
                return true;
            }

            RectTransform ShowSheet(string id,SceneSheet sheet,int x,int y,Action<string> onClick)
            {
                var rect=Place(content,id,x,y,sheet.Width,sheet.Height);
                rect.gameObject.SetActive(false);
                var panel=SceneSurface.Create(rect,null,onClick);
                panel.Bind(sheet);
                PreviewText(rect.gameObject,pageAssets,font,library);
                RemoveHostText(rect.gameObject);
                rect.gameObject.SetActive(true);
                return rect;
            }
            void SceneIcon(string key,int x,int y,int size,bool active,Action click,Transform host=null)
            {
                var slot=Place(host?host:content,key,x,y,size,size);
                var face=SceneSurface.Frame(slot,SceneFrame.Kind.Tile,true);
                face.Bind(SceneFrame.Kind.Tile,active);
                var target=slot.gameObject.AddComponent<Button>();
                target.targetGraphic=face;target.onClick.AddListener(()=>click());face.Track(target);
                if(key=="toolbox"||key=="claim")
                    CostumePart(slot,"Core/GUI/Floating/"+key+".png",7,7,size-14,size-14);
                else SceneSurface.Frame(Place(slot,"Glyph",5,5,size-10,size-10),SceneFrame.Kind.Glyph,glyph:key);
            }
            void DrawWardrobe()
            {
                bool longName=examplePage==6;
                SceneIcon("Cape",1199,longName?316:196,54,drawerOpen||worn,()=>
                {
                    if(drawerOpen)gameApplied=worn;
                    trialReset=false;drawerOpen=!drawerOpen;Draw();
                });
                if(!drawerOpen)return;
                var pane=SceneSheet.Dressing(gameApplied?(standaloneWardrobe?WhiteSunTitle:"夏日清凉"):"原版",
                    (trialReset?"恢复默认":gameApplied==worn?"使用中":"试穿中")+(gameApplied?"  ·  2 / 2":"  ·  1 / 2"),
                    worn&&!trialReset,worn!=gameApplied||trialReset,canManage:!standaloneWardrobe);
                ShowSheet("Dress",pane,223,230,key=>
                {
                    if(key=="Manage"){game=false;Launch("RoleSelection");return;}
                    if(key=="Prev"||key=="Next"){gameApplied=!gameApplied;trialReset=false;}
                    else if(key=="Reset"){trialReset=true;gameApplied=false;}
                    else {if(key=="Apply")worn=gameApplied;else gameApplied=worn;drawerOpen=trialReset=false;}
                    Draw();
                });
            }

            void SceneAct(string key)
            {
                if(key=="Leave")key="Close";
                if(key=="Close"&&sceneInSettings){sceneInSettings=false;Draw();return;}
                if(key=="Close"){sceneOpen=false;scenePin=false;}
                else if(key=="Pin")scenePin=!scenePin;
                else if(key=="Team"){sceneTool="Dpt";sceneSample=1;}
                else if(key=="Back"||key=="Return"){sceneSample=0;}
                else if(key=="Battle"){sceneTool="Dpt";sceneSample=0;}
                else if(key=="History"){sceneTool="History";sceneSample=0;}
                else if(key=="Start"){sceneTool="Dpt";sceneSample=3;}
                else if(key=="Stop"){sceneTool="Dpt";sceneSample=2;}
                else if(key=="Member")sceneSample=4;
                else if(key=="Refresh"&&sceneTool!="Dpt")sceneSample=sceneSample==0?1:0;
                else if(key=="Detail")sceneSample=2;
                else if(key=="Run")sceneSample=5;
                else if(key=="Round")sceneSample=6;
                else if(key=="Latest")sceneSample=1;
                else if(key=="Event")sceneSample=1;
                else if(key=="Claim")sceneOpen=false;
                if(game&&examplePage==7)MarketTools();else Draw();
            }

            void CycleScene()
            {
                sceneRail=sceneOpen=true;scenePin=false;
                sceneTool=examplePage==3?"Check":examplePage==4?"Book":"Dpt";
                sceneSample=(sceneSample+1)%(examplePage==3?3:examplePage==4?2:7);
                Draw();
            }

            void DrawSceneTools()
            {
                bool hall=examplePage==3,map=examplePage==4;
                if(examplePage!=8&&!DrawHostPlate(hall?"lobby":map?"map":"field"))
                    GameLabel(content,"当前场景底图仅在本机提供，以下为控件演示。",190,950,1000,56,23);
                float w=root.sizeDelta.x,h=root.sizeDelta.y;
                var clear=hall?ToolboxLayout.Clearance.Lobby(w,h):map?default:ToolboxLayout.Clearance.Battle(w,h);
                DrawToolbox(hall,map,ToolboxLayout.DefaultHeight,clear,null);
            }

            void DrawToolbox(bool hall,bool map,float height,ToolboxLayout.Clearance clear,SceneSheet sample)
            {
                float w=root.sizeDelta.x,h=root.sizeDelta.y;
                var dock=ToolboxLayout.Dock(w,h,true,height,bottom:hall||map?.13f:.275f,clearance:clear);
                int cx=Mathf.RoundToInt(dock.X+35),cy=Mathf.RoundToInt(h-dock.Y-35);
                SceneIcon("toolbox",cx-35,cy-35,70,sceneRail&&!scenePin,()=>
                {
                    sceneRail=!sceneRail;scenePin=sceneOpen=false;Draw();
                });
                if(sceneRail&&!scenePin)
                {
                    var tools=hall?new[]{"Check","People","Dpt","Book"}:map?new[]{"Dpt","Book","claim"}:new[]{"Dpt","Book"};
                    int n=0,step=Mathf.RoundToInt(dock.Step);
                    SceneSurface.Frame(Place(content,"Rail",cx-49-tools.Length*step,cy-38,8+tools.Length*step,76),SceneFrame.Kind.Panel,true);
                    foreach(string tool in tools)
                    {
                        int left=cx-41-step*(++n);
                        SceneIcon(tool,left,cy-(step-12)/2,step-12,sceneTool==tool&&sceneOpen,()=>
                        {
                            sceneOpen=!sceneOpen||sceneTool!=tool;
                            sceneTool=tool;sceneSample=0;Draw();
                        });
                    }
                }
                if(!sceneOpen)return;
                var sheet=sample??SceneExample(hall,map);
                var panel=ToolboxLayout.Place(w,h,dock.X,dock.Y,dock.Size,dock.Step,true,sheet.Width,sheet.Height,scenePin,clear);
                float top=h-panel.Y-sheet.Height*panel.Scale;
                var board=ShowSheet("Reader",sheet,Mathf.RoundToInt(panel.X),Mathf.RoundToInt(top),SceneAct);
                SceneSurface.Place(board,panel.X,top,sheet.Width,sheet.Height);
                board.localScale=new Vector3(panel.Scale,panel.Scale,1);
            }

            SceneSheet SceneExample(bool hall,bool map)
            {
                if(sceneTool=="Check"||sceneTool=="People")
                {
                    bool state=sceneTool=="People";
                    bool room=state||sceneSample!=0;
                    var panel=new SceneSheet(432,350,state?"大厅状态":"MOD 一致性检查",sceneTool,back:sceneSample==2);
                    panel.Label(!room?"本机已启用":sceneSample==2?"差异明细":"已收到清单  2 / 2",22,73,269,39,21,SceneInk.Soft);
                    if(!room)panel.Label("2 个 MOD",288,73,122,39,22,SceneInk.Gold,1);
                    for(int i=0;i<2;i++)
                    {
                        int y=120+i*55;panel.Row(y,49);
                        panel.Label(room&&sceneSample!=2?i==0?"1P  阿米莉娅  ·  房主":"2P  乌娜":i==0?"Terrias":"妙妙工具",32,y,235,49);
                        panel.Label(!room?"0.1.181":state?i==0?"已准备":"选择中":sceneSample==2?i==0?"版本不同":"待重启":i==0?"房主基准":"2 项待核对",
                            265,y,135,49,19,!room?SceneInk.Soft:i==0?SceneInk.Mint:SceneInk.Coral,1);
                    }
                    panel.Label(room?"此处为房间示例，未连接实际玩家。":"尚未加入房间，暂时只能检查本机。",18,236,396,48,19,SceneInk.Soft,0);
                    panel.Footer(room&&!state&&sceneSample==1?"Detail":"Refresh",room&&!state&&sceneSample==1?"查看差异":"重新检查");
                    return panel;
                }
                if(sceneTool=="claim"||sceneTool=="Cat")
                {
                    bool pending=sceneTool=="claim";
                    var s=new SceneSheet(420,249,pending?"待领取":"本局使魔",pending?"Book":"Cat");
                    s.Label(pending?"随机祝福     ·     已付款":"本局使魔训练",23,80,374,42,23,SceneInk.Gold);
                    s.Label(pending?"继续后由游戏显示祝福选择。":"仅展示入口，训练状态以实机为准。",23,126,374,44,20);
                    s.Footer("Claim",pending?"继续选择":"收起");return s;
                }
                if(sceneTool=="History"||hall)
                {
                    bool trip=sceneTool=="Book";
                    var s=new SceneSheet(594,460,trip?"历史冒险历程":"历史 DPT",trip?"Book":"Dpt");
                    s.Label("最近 5 局",24,65,204,36,19,SceneInk.Soft);
                    s.Label(trip?"关卡    ·    历时":"最高一击   ·   队伍 DPT   ·   MVP",235,65,333,36,18,SceneInk.Gold,1);
                    for(int i=0;i<5;i++)
                    {
                        int y=105+i*57;s.Row(y,52);
                        s.Label(new[]{"乌娜","阿米莉娅","奈奈","可可","乌娜"}[i],31,y,200,29,20);
                        s.Label("2026-12-20 "+(23-i)+":45",31,y+26,200,23,16,SceneInk.Soft);
                        s.Label(trip?"密林遗址   ·   "+(34+i)+" 分钟":(456-i*7)+"    ·    "+(320-i*17)+"    ·    本人",228,y+2,320,48,20,SceneInk.Gold,1);
                        s.Label("›",550,y,23,50,24,SceneInk.Gold,0);
                    }
                    if(!hall)s.Footer("Leave","返回");
                    else
                    {
                        s.Button("Previous","‹",20,399,50,40,enabled:false,size:28);
                        s.Label("第 1 页",76,399,442,40,19,SceneInk.Soft,0);
                        s.Button("Next","›",524,399,50,40,enabled:false,size:28);
                    }
                    return s;
                }
                if(sceneTool=="Book")
                {
                    if(sceneSample==1)
                    {
                        var d=new SceneSheet(466,383,"历程详情","Book",back:true);
                        d.Label("商店购买",24,70,418,44,24,SceneInk.Gold);
                        d.Label("获得圣庭净裁\n金币   210 → 150",24,154,418,116,21);
                        d.Footer("Return","返回历程");return d;
                    }
                    var s=new SceneSheet(496,map?476:407,"冒险历程","Book");
                    s.Label(map?"本局历程":"战斗中",23,65,175,38,21,SceneInk.Gold);
                    s.Label("有效时长  24 分 18 秒",194,65,278,38,19,SceneInk.Soft,1);
                    for(int i=0;i<(map?5:4);i++)
                    {
                        int y=109+i*58;
                        s.Row(y,53,i==1?"Event":i==0?"Battle":"");
                        s.Label("◆   "+new[]{"战斗  ·  活性晶簇、吞金兽","商店购买","休整","战斗胜利","进入密林遗址"}[i],28,y,354,53,20);
                        s.Label((24-i*3)+" 分钟",377,y,88,53,18,SceneInk.Soft,1);
                    }
                    s.Footer("History","查看历史");return s;
                }
                return ExampleScore(map);
            }

            static readonly (string Name,int Damage)[] ExampleParty={("乌娜",504),("可可",352),("卡洛琳",240),("阿米莉娅",184)};
            SceneSheet PinnedFieldScore()
            {
                var members=ExampleParty.Take(PartySize).ToArray();
                int total=members.Sum(m=>m.Damage);
                return SceneSheet.PinnedScore("第 4 回合",total.ToString("#,0"),(total/4).ToString(),
                    members.Length==1?"":string.Join("  ",members.Select(m=>m.Name+" "+m.Damage)));
            }
            SceneSheet ExampleScore(bool map)
            {
                bool field=game&&examplePage==8;
                if(field&&scenePin)return PinnedFieldScore();
                if(scenePin)return SceneSheet.PinnedScore("第 4 回合",sceneSample==1?"1,280":"224",sceneSample==1?"320":"56",sceneSample==1?"乌娜  784      奈奈  496":"");
                if(sceneSample==2)
                {
                    var empty=new SceneSheet(468,296,"DPT 统计","Dpt");
                    empty.Label("本场尚未开启统计",20,80,428,48,24,SceneInk.Gold,0);
                    empty.Label("从开启后首个可确认的回合起统计。收起后继续，停止或战斗结束时清除，不写入历史。",32,129,404,77,20,SceneInk.Soft,0);
                    empty.Button("History","查看历史",20,232,194,44);
                    empty.Button("Start","开启本场统计",225,232,223,44,SceneStyle.Primary);return empty;
                }
                if(sceneSample==4)
                {
                    var d=new SceneSheet(492,415,"成员贡献","Dpt",back:true);
                    if(field)
                    {
                        int total=ExampleParty.Take(PartySize).Sum(m=>m.Damage);
                        double pct=504d/total;
                        d.Contribution(74,"","乌娜","504",pct.ToString("0%"),pct,false);
                        d.Label("实扣生命      484\n实际破盾        20\n最高一击        84\n成员 DPT    126",28,143,436,192,22);
                        return d;
                    }
                    d.Contribution(74,"","乌娜","224","100%",1,false);
                    d.Label("实扣生命      204\n实际破盾        20\n最高一击        84\n成员 DPT       56",28,143,436,192,22);
                    d.Label("成员合计含已归属的伙伴伤害。",18,353,456,40,19,SceneInk.Soft,0);return d;
                }
                if(field&&sceneSample is 0 or 1 or 5 or 6)
                {
                    var members=ExampleParty.Take(PartySize).ToArray();
                    int scale=sceneSample==5?12:sceneSample==6?1:4;
                    int total=members.Sum(m=>m.Damage)*scale/4;
                    if(members.Length==1&&sceneSample<2)
                    {
                        var one=new SceneSheet(536,210,"DPT 统计","Dpt",ScenePlace.Side,pin:true);
                        one.Tabs(69,new[]{("Battle","本场"),("Run","本局"),("Round","回合")},"Battle");
                        one.Label("第 4 回合",272,9,135,42,19,SceneInk.Gold,1);
                        one.ScoreLine(113,"504","126");one.Contribution(156,"Member","乌娜","504","100%",1,false);return one;
                    }
                    var panel=new SceneSheet(510,members.Length>2?526:410,"DPT 统计","Dpt",ScenePlace.Normal,pin:sceneSample<2);
                    if(sceneSample<2)panel.Label("第 4 回合",246,9,135,42,19,SceneInk.Gold,1);
                    panel.Label(sceneSample==5?"本局累计":sceneSample==6?"第 3 回合":"本场统计",24,113,340,36,19,SceneInk.Gold);
                    panel.Tabs(69,new[]{("Battle","本场"),("Run","本局"),("Round","回合")},sceneSample==5?"Run":sceneSample==6?"Round":"Battle");
                    panel.ScoreLine(149,total.ToString("#,0"),(total/(sceneSample==6?1:sceneSample==5?12:4)).ToString());
                    for(int i=0;i<members.Length;i++)
                    {
                        int amount=members[i].Damage*scale/4;
                        double part=(double)amount/total;
                        panel.Contribution(192+i*56,i==0&&sceneSample<2?"Member":"",members[i].Name,amount.ToString(),part.ToString("0%"),part,i%2==1);
                    }
                    panel.Footer("History","查看历史");return panel;
                }
                bool solo=!map&&sceneSample==0,temporary=sceneSample==3;
                bool run=sceneSample==5||map&&sceneSample!=1,round=sceneSample==6;
                var sheet=new SceneSheet(solo?536:510,solo?210:410,"DPT 统计","Dpt",solo?ScenePlace.Side:ScenePlace.Normal,pin:!map&&!round&&!run);
                sheet.Tabs(69,temporary?new[]{("Battle","本场"),("Round","回合")}:map?new[]{("Run","本局累计"),("Latest","最近战斗")}:new[]{("Battle","本场"),("Run","本局"),("Round","回合")},
                    map?run?"Run":"Latest":run?"Run":round?"Round":"Battle");
                if(!map&&!round&&!run)sheet.Label(temporary?"已记 2 回合":"第 4 回合",sheet.Width-264,9,135,42,19,SceneInk.Gold,1);
                if(solo){sheet.ScoreLine(113,"224","56");sheet.Contribution(156,"Member","乌娜","224","100%",1,false);return sheet;}
                if(run)sheet.Label("已记 26 回合",362,113,124,37,18,SceneInk.Soft,1);
                if(temporary)sheet.Label("已记 2 回合",362,113,124,37,18,SceneInk.Soft,1);
                sheet.Label(temporary?"临时统计 · 仅含开启后采集的数据":round?"第 3 回合   /   4":run?"本局累计":"本场统计",24,113,temporary?340:405,37,19,SceneInk.Gold);
                sheet.ScoreLine(149,temporary?"176":run?"13,520":round?"328":"1,280",temporary?"88":run?"520":round?"328":"320");
                sheet.Contribution(192,"Member","乌娜",temporary?"176":run?"8,112":round?"212":"784",temporary?"100%":run?"60%":"61%",temporary?1:run?.60:.61,false);
                if(!temporary)sheet.Contribution(248,"","奈奈",run?"5,408":round?"116":"496",run?"40%":"39%",run?.40:.39,true);
                sheet.Label(temporary?"收起后继续统计，战斗结束即清除。":run?"实扣生命 12,800   ·   破盾 720":"成员合计含伙伴伤害。",20,315,470,38,18,SceneInk.Soft,0);
                if(run)
                {
                    sheet.Button("History","查看历史",77,355,123,38);
                    sheet.Button("Refresh","刷新",355,355,124,38);
                }
                else if(temporary)sheet.Button("Stop","停止统计",306,355,127,38);
                else sheet.Footer("History","查看历史");
                return sheet;
            }

            void DrawSceneGallery()
            {
                GameLabel(content,"角色皮肤",132,151,345,52,29);
                ShowSheet("Wardrobe",SceneSheet.Dressing("夏日清凉","试穿中  ·  2 / 2",true,true),132,229,_=>ShowGame(1));
                GameLabel(content,"场景工具",132,584,370,56,29);
                int n=0;
                foreach(string key in new[]{"toolbox","Check","People","Dpt","Book","claim","Cat"})
                    SceneIcon(key,132+n++*85,664,64,key=="Dpt",()=>ShowGame(key=="Check"?3:key=="Dpt"?5:4));
                sceneTool="Check";sceneSample=0;scenePin=false;
                ShowSheet("Local",SceneExample(true,false),650,175,_=>ShowGame(3));
                sceneTool="Dpt";sceneSample=1;
                ShowSheet("DptSheet",ExampleScore(false),1190,175,_=>ShowGame(5));
                ShowSheet("Pinned",SceneSheet.PinnedScore("第 4 回合","224","56"),819,646,_=>ShowGame(5));
                GameButton(content,"前往游戏场景预览",1354,676,345,60,()=>ShowGame(5),true);
            }

            bool SceneSettingsEntry(string id)
            {
                string key=id switch
                {
                    "Open/tool:Core/RoomComparison"=>"Check","Open/tool:Core/LobbyStatus"=>"People",
                    "Open/tool:AuraTools/DamageHistory"=>"History","Open/tool:AuraTools/History"=>"Book",
                    "Open/tool:AuraTools/BattleStatistics"=>"Dpt",_=>""
                };
                if(key.Length==0)return false;
                Remember();ResetScene(0);sceneTool=key;sceneInSettings=true;Draw();return true;
            }
            void DrawSceneSettings()
            {
                var shield=Place(content,"ExampleShield",0,0,1920,1080);
                shield.gameObject.AddComponent<Image>().color=new Color32(4,3,19,146);
                Bind(shield,()=>Back());
                var sheet=SceneExample(sceneTool!="Dpt",false);
                ShowSheet("SceneExample",sheet,(1920-sheet.Width)/2,(1080-sheet.Height)/2,SceneAct);
                GameLabel(content,"场景组件演示    ·    仅使用示例数据",620,817,680,42,21,true);
            }
        }
    }
}
