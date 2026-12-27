using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.GUI;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            // Build 27493125. Each rectangle comes from the corresponding Sprite.textureRect.
            // The exported game project stays outside Assets, including during bundle builds.
            static readonly Dictionary<string,(string path,Rect crop)> GameArt=new()
            {
                ["Hall"]=("Resources/icon/ui_icons/native/战备/战备场景/战备场景效果图",new Rect(0f,0f,1920f,1080f)),
                ["Background"]=("Resources/icon/ui_icons/native/深色滤镜",new Rect(0f,0f,1920f,1080f)),
                ["CenterBack"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件2",new Rect(0f,964f,1920f,64f)),
                ["Back"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1",new Rect(83f,0f,86f,1080f)),
                ["Content/Top/SkillList/Prefab1"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1",new Rect(1296f,836.08f,543f,228.92f)),
                ["Content/Top/SkillList/Prefab1/Text/Action"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1",new Rect(605f,1030f,136f,38f)),
                ["Content/Top/SkillList/Prefab1/Text/Passive"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1",new Rect(220f,1030f,136f,38f)),
                ["Content/Top/SkillList/Prefab1/Text/Name"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1",new Rect(414f,1030f,136f,38f)),
                ["Content/Middle/Left/Normal/Icon"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1",new Rect(232f,593f,48f,76f)),
                ["Content/Middle/Right/Normal/Icon"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1",new Rect(360f,593f,48f,76f)),
                ["Content/Middle/View/Content/Prefab/Back"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1",new Rect(654f,832f,165f,180f)),
                ["阿米莉娅"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1/阿米莉娅",new Rect(0f,0f,148f,162f)),
                ["奈奈"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1/奈奈",new Rect(0f,0f,148f,162f)),
                ["厄米娅"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1/厄米娅",new Rect(0f,0f,148f,162f)),
                ["可可"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1/可可",new Rect(0f,0f,148f,162f)),
                ["卡洛琳"]=("Resources/icon/ui_icons/native/战备/战备3.0/战备3.0/散件1/卡洛琳",new Rect(0f,0f,148f,162f)),
                ["List View Custom/Background"]=("Resources/icon/ui_icons/native/战备/战备场景/战备UI补充",new Rect(97f,247f,447f,278f)),
                ["Scrollbar/Background"]=("Resources/icon/ui_icons/native/战备/战备场景/战备UI补充",new Rect(604f,247f,7f,253f)),
                ["Sliding Area/Handle"]=("Resources/icon/ui_icons/native/战备/战备场景/战备UI补充",new Rect(668f,439f,7f,49f)),
                ["List/Item/Background"]=("Resources/icon/ui_icons/native/战备/战备场景/战备UI补充",new Rect(527f,887f,98f,98f)),
                ["List/Item/Highlighted/Frame"]=("Resources/icon/ui_icons/native/战备/战备场景/战备UI补充",new Rect(271f,887f,98f,98f)),
                ["List/Item/Normal/Frame"]=("Resources/icon/ui_icons/native/战备/战备场景/战备UI补充",new Rect(399f,887f,98f,98f)),
                ["摸鱼"]=("Texture2D/Texture2D_45",new Rect(0f,0f,192f,192f)),
                ["去世"]=("Texture2D/Texture2D_2075",new Rect(0f,0f,192f,192f)),
                ["让我看看"]=("Texture2D/Texture2D_982",new Rect(0f,0f,192f,192f)),
                ["社畜"]=("Texture2D/Texture2D_1280",new Rect(0f,0f,192f,192f)),
                ["头大"]=("Texture2D/Texture2D_1318",new Rect(0f,0f,192f,192f)),
                ["土味玫瑰"]=("Texture2D/Texture2D_1720",new Rect(0f,0f,192f,192f)),
                ["问号"]=("Texture2D/Texture2D_1778",new Rect(0f,0f,192f,192f)),
                ["撞大运"]=("Texture2D/Texture2D_491",new Rect(0f,0f,192f,192f)),
                ["Bubble"]=("Resources/icon/ui_icons/native/战备/战备场景/战备UI补充",new Rect(397f,631f,102f,121f)),
                ["底面"]=("Resources/icon/cardtemplate/newtemplate/底面",new Rect(79.08f,28.08f,218.85f,337.87f)),
                ["彩卡"]=("Resources/icon/cardtemplate/newtemplate/彩卡",new Rect(79.08f,28.08f,218.85f,337.85f)),
            };
            static readonly string[] GameTabs={"卡牌展示","备战换装","表情与气泡","备战大厅","冒险地图","战斗统计","长名换装","次元商店","战斗场地"};
            bool game,gameApplied,drawerOpen,fullView,worn;
            bool standaloneWardrobe;
            int examplePage;
            public void ShowGame(int index=0)
            {
                ExitStudio();gallery=false;game=true;closed=false;detail="";examplePage=index;
                drawerOpen=index==1;worn=false;gameApplied=true;fullView=false;ResetScene(index);marketStep=0;ResetFieldPreview();
                if(index==7||index==8)sceneOpen=sceneRail=false;
                if(index==3)sceneSample=1;Draw();
            }
            RectTransform Place(Transform host,string id,float x,float y,float width,float height)
            {
                var item=Rect(id,host);Anchor(item,0,1,0,1,x,-y-height,x+width,-y);return item;
            }
            RectTransform Host(Transform parent,string id,float x,float y,float width,float height)
            {
                var entry=GameArt[id];var image=Pic(parent,id.Replace('/','.'),entry.path,Color.clear,entry.crop);
                Anchor(image,0,1,0,1,x,-y-height,x+width,-y);return image;
            }
            RectTransform CostumePart(Transform parent,string path,float x,float y,float w,float h)
            {
                var r=Place(parent,Path.GetFileName(path),x,y,w,h);
                var image=r.gameObject.AddComponent<Image>();image.preserveAspect=true;image.raycastTarget=false;
                image.sprite=ProjectImage(path,pageAssets);
                return r;
            }
            void GameLabel(Transform parent,string label,float x,float y,float width,float height,int size,bool center=false)
            {
                var text=TextAt(Place(parent,"Text",x,y,width,height),label,size,center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft);
                text.color=size>28?Gold:new Color32(255,247,232,255);
            }
            void GameButton(Transform parent,string title,float x,float y,float w,float h,Action action,bool active=false)
            {
                var button=Action(parent,title,title,action,active);
                Anchor(button,0,1,0,1,x,-y-h,x+w,-y);
            }
            void DrawGame()
            {
                if(!Directory.Exists(local))
                {
                    GameLabel(content,"当前缺少游戏解包资源，无法还原宿主场景。",300,480,1320,68,32,true);return;
                }
                if(examplePage==8)DrawFieldExample();
                else if(examplePage==7)
                {
                    var panel=Rect("Market",content);
                    Anchor(panel,0,0,1,1,0,fullView?0:104,0,0);
                    DisplayMarket(panel,marketStep);
                }
                else Host(content,"Hall",0,0,1920,1080);
                if(examplePage==0)GameCards();
                if(examplePage==1||examplePage==6)GameRole();
                if(examplePage>=3&&examplePage<=5)DrawSceneTools();
                if(examplePage==2)GameEmoji();
                if(!fullView)
                {
                    if(examplePage==8)FieldToolbar();
                    var dock=Pic(content,"PreviewTools",null,new Color32(13,10,32,239));
                    Anchor(dock,0,1,0,1,60,-1066,1860,-985);
                    GameLabel(dock,"场景预览",26,10,144,60,23);
                    for(int i=0;i<GameTabs.Length;i++)
                    {
                        int target=i;
                        GameButton(dock,GameTabs[i],151+i*123,14,118,54,()=>ShowGame(target),target==examplePage);
                    }
                    GameButton(dock,examplePage>=3&&examplePage!=6?"切换示例":gameApplied?"查看原版":"查看效果",1268,14,175,54,()=>
                    {
                        if(examplePage==8)
                        {
                            int next=(fieldSample+1)%FieldCases.Length;
                            ResetFieldPreview();fieldSample=next;sceneOpen=scenePin=sceneRail=false;Draw();
                        }
                        else if(examplePage==7){marketStep=(marketStep+1)%7;Draw();}
                        else if(examplePage>=3&&examplePage<=5)CycleScene();
                        else {gameApplied=!gameApplied;drawerOpen=gameApplied&&examplePage==1;Draw();}
                    });
                    GameButton(dock,"重置",1454,14,140,54,()=>ShowGame(examplePage));
                    GameButton(dock,"完整画面",1604,14,170,54,()=>{fullView=true;Draw();});
                }
                else
                {
                    if(examplePage==7)return;
                    var hit=Place(content,"ShowTools",0,0,1920,1080);
                    hit.gameObject.AddComponent<Image>().color=Color.clear;Bind(hit,()=>{fullView=false;Draw();});
                    hit.SetSiblingIndex(Math.Min(examplePage==8?1:2,content.childCount-1));
                }
            }
            void GameRole()
            {
                if(!standaloneWardrobe&&DrawHostPlate(examplePage==6?"long":gameApplied?"summer":"default")){DrawWardrobe();return;}
                Host(content,"Background",0,0,1920,1080);Host(content,"CenterBack",0,756,1920,64);Host(content,"Back",80,0,86,1080);
                if(standaloneWardrobe&&gameApplied)
                {
                    // Static preview of the shipped poster with the same page crop as the live view.
                    const string skin="Terrias/Resources/Characters/Wuna/Skins/WhiteSun/Live2D/";
                    var layout=JsonUtility.FromJson<CareerLayout>(File.ReadAllText(SourceFile(skin+"Layouts/GameEntry.json")));
                    var large=CostumePart(content,skin+"Poster.png",0,0,1920,1080);
                    var src=large.GetComponent<Image>().sprite.rect;
                    float x=960+layout.OffsetX,y=-540+layout.OffsetY,w=src.width*layout.Scale/2,h=src.height*layout.Scale/2;
                    Anchor(large,0,1,0,1,x-w,y-h,x+w,y+h);
                }
                else
                {
                    string portrait=gameApplied?Costume+"Character.png":"Terrias/Resources/Characters/Wuna/CareerPortrait.png";
                    var large=CostumePart(content,portrait,230,gameApplied?118:0,1260,1080);
                    var src=large.GetComponent<Image>().sprite.rect;
                    float height=Mathf.Min(1080,1260*src.height/src.width);
                    Anchor(large,0,1,0,1,230,-(gameApplied?118:0)-height,1490,-(gameApplied?118:0));
                }
                if(gameApplied&&standaloneWardrobe)
                    CostumePart(content,WhiteSun+"Idle/001.png",60.75f,729.75f,355.5f,355.5f);
                else CostumePart(content,gameApplied?Costume+"Idle/Idle_00.png":"Terrias/ModResource/AnimationLib/WuNa/Idle/frame_0001.png",120,789,237,237);
                const string path="Content/Top/SkillList/Prefab1";
                GameLabel(content,"乌\n娜",1180,32,72,147,48,true);
                string[] titles={"于灰烬中重生","白曜圣祷","圣庭墓曲"};
                string[] skills={"敌方灼烧总层数增加时，获得 1 层日耀。\n每回合一次，日耀上限扩展至 15 层。","获得一张 0 费的「日耀：授冕」。\n给己方全体的手牌添加焚毁和白曜。","余烬大于 30 时可用。消耗所有余烬，\n使全体获得灼烧，自身获得烬衣。"};
                for(int i=0;i<3;i++)
                {
                    int y=125+i*164;Host(content,path,1258,y,587,148);
                    Host(content,path+"/Text/"+(i==0?"Passive":"Action"),1276,y+14,129,35);
                    Host(content,path+"/Text/Name",1418,y+14,220,35);
                    GameLabel(content,i==0?"魔女天赋":"魔女技能",1282,y+12,119,39,22,true);
                    GameLabel(content,titles[i],1432,y+12,203,39,22);
                    GameLabel(content,skills[i],1279,y+55,547,81,22);
                }
                const string middle="Content/Middle/";
                Host(content,middle+"Left/Normal/Icon",333,749,48,76);Host(content,middle+"Right/Normal/Icon",1539,749,48,76);
                var choices=new[]{"阿米莉娅","奈奈","乌娜","厄米娅","可可","卡洛琳"};
                for(int i=0;i<choices.Length;i++)
                {
                    int x=423+i*181;
                    if(i==2)
                    {
                        Host(content,middle+"View/Content/Prefab/Back",x,698,165,180);
                        CostumePart(content,standaloneWardrobe&&worn?WhiteSun+"ChoiceIcon.png":"Terrias/Resources/Characters/Wuna/ChoiceIcon.png",x+9,706,148,162);
                    }
                    else Host(content,choices[i],x+9,706,148,162);
                }
                DrawWardrobe();
            }
            void GameCards()
            {
                Host(content,"Background",0,0,1920,1080);
                GameLabel(content,"图鉴与商店    ·    卡牌外观",450,145,1020,68,38,true);
                var titles=new[]{"原生彩卡","日耀","辉月"};
                for(int i=0;i<3;i++)
                {
                    var face=Place(content,"DisplayCard."+i,248+i*472,235,384,384);
                    face.pivot=new Vector2(0,1);face.anchoredPosition=new Vector2(248+i*472,-235);face.localScale=Vector3.one*1.34f;
                    int idx=gameApplied?i:0;
                    const string frames="Terrias/Resources/Media/Cards/Frames/";
                    if(idx==1)CostumePart(face,frames+"solar/background.png",0,0,384,384);
                    else Host(face,"底面",79,28,219,338);
                    CostumePart(face,"Terrias/ModResource/Images/Card/Terrias/solar_coronation.png",82,48,212,212);
                    if(idx==0)Host(face,"彩卡",79,28,219,338);
                    else CostumePart(face,frames+(idx==1?"solar":"radiant-moon")+"/frame.png",0,0,384,384);
                    GameLabel(face,"2",83,29,40,32,23,true);GameLabel(face,"日耀：授冕",126,28,141,30,20,true);
                    GameLabel(face,"♦ ♦ ♦",95,65,110,25,17);
                    GameLabel(face,"获得 3 层日耀\n和 2 层圣冕显化。\n白曜",83,269,212,80,18,true);
                    GameLabel(content,titles[idx],270+472*i,778,450,62,28,true);
                }
            }
            void GameEmoji()
            {
                var source=ReadModel("EmojiPlayback",out _);
                var wave=source["EmojiList"].Bitmap;
                var panel=Place(content,"EmojiPanelUI",1190,93,424,253);
                Host(panel,"List View Custom/Background",-5,-5,434,263);
                Host(panel,"Scrollbar/Background",404,5,10,243);Host(panel,"Sliding Area/Handle",404,104,10,144);
                var icons=new[]{"摸鱼","去世","让我看看","社畜","头大","土味玫瑰" ,"问号"};
                void Play(Transform host,int ms)=>host.gameObject.AddComponent<FrameStrip>().Bind(wave.Width,wave.Height,
                    wave.Frames.Select(Convert.FromBase64String).ToArray(),wave.Ms,true,false,ms);
                for(int i=0;i<icons.Length+(gameApplied?1:0);i++)
                {
                    int x=15+i%4*100,y=15+i/4*100;
                    bool custom=i==icons.Length;
                    Host(panel,"List/Item/Background",x-6.5f,y-6.5f,98,98);
                    Host(panel,"List/Item/"+(custom?"Highlighted":"Normal")+"/Frame",x-6.5f,y-6.5f,98,98);
                    if(custom){Play(Place(panel,"Favorite",x,y,85,85),0);var hit=Place(panel,"SendPreview",x,y,85,85);hit.gameObject.AddComponent<Image>().color=Color.clear;Bind(hit,()=>Draw());}else Host(panel,icons[i],x,y,85,85);
                }
                var bubble=Host(content,"Bubble",513,364,102,121);bubble.localScale=new Vector3(-1,1,1);
                if(gameApplied)
                {
                    var icon=Place(content,"Emoji",513,364,96,96);Play(icon,2000);
                    icon.GetComponent<FrameStrip>().Finished=()=>{if(bubble)bubble.gameObject.SetActive(false);};
                }
                else Host(content,icons[0],513,364,96,96);
            }
            [Serializable] sealed class CareerLayout
            {
                public float OffsetX=0,OffsetY=0,Scale=1;
            }
            const string WhiteSun="Terrias/Resources/Characters/Wuna/Skins/WhiteSun/";
            const string WhiteSunTitle="碎镜烛火";
            void CaptureWhiteSun(Canvas canvas,Camera camera)
            {
                var board=Place(content,"WhiteSunArt",0,0,1920,1080);
                void Panel(string key,float x,float y,float w,float h,Color32 color)=>
                    Place(board,key,x,y,w,h).gameObject.AddComponent<Image>().color=color;
                Panel("Background",0,0,1920,1080,new Color32(23,24,36,255));
                Panel("Top",48,112,1824,2,new Color32(154,129,88,255));
                GameLabel(board,"乌娜    /    "+WhiteSunTitle,60,23,1000,80,42);
                GameLabel(board,"冒险待机    6 秒循环     ·     12 帧 / 秒",1302,31,566,68,26,true);
                Panel("Status",48,144,728,888,new Color32(51,48,62,255));
                CostumePart(board,WhiteSun+"Status.png",24,181,776,720);
                GameLabel(board,"状态立绘",48,917,728,60,30,true);
                var poses=new[]{"Idle/001","Attack","Skill","Defend","Hit"};
                var captions=new[]{"待机","攻击    ·    K03","技能","防御    ·    暂用","受击","选角与头像"};
                for(int i=0;i<6;i++)
                {
                    int x=800+362*(i%3),y=144+456*(i/3);
                    Panel("Plate"+i,x,y,348,432,new Color32(49,51,68,255));
                    if(i<5)CostumePart(board,WhiteSun+poses[i]+".png",x-42,y-38,432,432);
                    else
                    {
                        CostumePart(board,WhiteSun+"ChoiceIcon.png",x+25,y+80,192,192);
                        CostumePart(board,WhiteSun+"Avatar.png",x+234,y+134,84,84);
                    }
                    GameLabel(board,captions[i],x,y+346,348,58,27,true);
                }
                Render(camera,canvas,"Wuna-WhiteSun-Artwork");
            }
            void CheckToolboxGestures()
            {
                var target=Place(content,"GestureCheck",0,0,80,80).gameObject;
                var graphic=target.AddComponent<Image>();
                var main=target.AddComponent<MovableToolboxButton>();
                main.targetGraphic=graphic;
                int moves=0,commits=0,restores=0,clicks=0;
                bool available=true;
                main.CanPress=()=>available;
                main.Move=(e,end)=>{if(!available)return false;if(end)commits++;else moves++;return true;};
                main.RestoreDock=()=>restores++;
                main.onClick.AddListener(()=>clicks++);
                var p=new PointerEventData(EventSystem.current){pointerId=1,eligibleForClick=true};
                var other=new PointerEventData(EventSystem.current){pointerId=2,eligibleForClick=true};
                void Finish(PointerEventData e)
                {main.OnDrag(e);main.OnPointerUp(e);main.OnEndDrag(e);main.OnPointerClick(e);}
                try
                {
                    main.OnPointerDown(p);
                    if(!main.Pressed)throw new InvalidDataException("Toolbar press was not applied.");
                    p.button=PointerEventData.InputButton.Middle;
                    main.CancelGesture();
                    if(p.button!=PointerEventData.InputButton.Middle)throw new InvalidDataException("Toolbar modified the shared input event.");
                    p.button=PointerEventData.InputButton.Left;
                    main.OnBeginDrag(p);Finish(p);
                    if(main.Pressed)throw new InvalidDataException("Toolbar retained pressed feedback after rebind.");
                    if(moves+commits+clicks!=0)throw new InvalidDataException("A press survived toolbox rebind.");
                    main.OnPointerDown(p);main.OnBeginDrag(other);Finish(other);
                    main.OnBeginDrag(p);Finish(other);Finish(p);
                    if(moves!=2||commits!=1||clicks!=0)throw new InvalidDataException($"Toolbox pointer ownership failed: moves={moves} commits={commits} clicks={clicks} active={main.IsActive()}");
                    main.OnPointerDown(p);main.OnBeginDrag(p);target.SetActive(false);target.SetActive(true);Finish(p);
                    main.OnPointerDown(p);main.OnBeginDrag(p);available=false;main.OnDrag(p);available=true;Finish(p);
                    main.OnPointerDown(p);main.OnBeginDrag(p);target.SendMessage("OnApplicationFocus",false);Finish(p);
                    if(restores!=3||moves!=5||commits!=1||clicks!=0||main.Pressed)
                        throw new InvalidDataException($"Interrupted drag was committed: moves={moves} commits={commits} restores={restores}");
                    main.OnPointerDown(p);main.OnPointerUp(p);main.CancelGesture();main.OnPointerClick(p);
                    main.OnPointerDown(p);main.OnPointerUp(p);main.OnPointerClick(other);main.OnPointerClick(p);main.OnPointerClick(p);
                    if(clicks!=1)throw new InvalidDataException("Expired click or duplicate toolbar activation.");
                    Debug.Log("[Toolbox] PASS press rebind and feedback, pointer isolation, drag cancellation, focus loss and fresh click");
                }
                finally{UnityEngine.Object.DestroyImmediate(target);}
            }

            void CaptureToolboxClearance(Canvas canvas,Camera camera,bool hall)
            {
                // Hit targets measured on the 1600 x 900 host plates, in 1920 x 1080 canvas units.
                void Check(string name,float height,SceneSheet sheet)
                {
                    Draw();
                    foreach(Transform child in content)
                        if(child.name!="HostPlate"&&child.name!="Hall")child.gameObject.SetActive(false);
                    var native=Place(content,"Native",0,0,1920,1080);
                    var actions=new List<RectTransform>();
                    void ActionArea(Transform parent,string id,int x,int y,int w,int h)
                    {
                        var target=Place(parent,id,x,y,w,h);
                        target.gameObject.AddComponent<Image>().color=Color.clear;
                        actions.Add(target);
                    }
                    if(hall)
                    {
                        ActionArea(native,"ExitGame",1778,112,87,84);
                        ActionArea(Place(native,"ForeBack",0,0,1920,1080),"Button",1568,896,352,64);
                    }
                    else ActionArea(Place(native,"ClockBoard",0,0,1920,1080),"结束回合",1670,832,184,184);
                    Canvas.ForceUpdateCanvases();
                    var clear=ToolboxLayout.Measure(native,native,hall);
                    if(hall?Mathf.Abs(clear.Upper.Y-884)>1||Mathf.Abs(clear.Lower.Y-184)>1:Mathf.Abs(clear.Lower.Y-248)>1)
                        throw new InvalidDataException("Incorrect native action bounds on "+name);
                    DrawToolbox(hall,false,height,clear,sheet);
                    Render(camera,canvas,"Toolbox-"+name,1600,900,_=>
                    {
                        var scene=(RectTransform)content.GetComponentInChildren<SceneSurface>().transform;
                        var corners=new Vector3[4];scene.GetWorldCorners(corners);
                        var readerMin=native.InverseTransformPoint(corners[0])-(Vector3)native.rect.min;
                        var readerMax=native.InverseTransformPoint(corners[2])-(Vector3)native.rect.min;
                        var launcher=content.GetComponentsInChildren<Button>().Single(b=>b.name=="toolbox");
                        ((RectTransform)launcher.transform).GetWorldCorners(corners);
                        var barMin=native.InverseTransformPoint(corners[0])-(Vector3)native.rect.min;
                        var barMax=native.InverseTransformPoint(corners[2])-(Vector3)native.rect.min;
                        if(Mathf.Abs(readerMax.x-barMax.x)>1||readerMin.y<barMax.y+8&&readerMax.y>barMin.y-8||
                            readerMin.x<0||readerMax.x>1920||readerMin.y<0||readerMax.y>1080)
                            throw new InvalidDataException(name+" reader detached from toolbar or cropped");
                        var raycaster=canvas.GetComponent<GraphicRaycaster>();
                        var pointer=new PointerEventData(canvas.transform.root.GetComponentInChildren<EventSystem>());
                        foreach(var target in actions)
                        {
                            foreach(var offset in new[]{Vector2.zero,new Vector2(-.48f,.48f),new Vector2(.48f,.48f),
                                new Vector2(-.48f,-.48f),new Vector2(.48f,-.48f)})
                            {
                                pointer.position=RectTransformUtility.WorldToScreenPoint(camera,
                                    target.TransformPoint(target.rect.center+Vector2.Scale(target.rect.size,offset)));
                                var hits=new List<RaycastResult>();raycaster.Raycast(pointer,hits);
                                if(hits.Count==0||hits[0].gameObject!=target.gameObject)
                                    throw new InvalidDataException(name+" blocked "+target.name+" at "+pointer.position+" by "+
                                        (hits.Count==0?"none":hits[0].gameObject.name));
                            }
                            Debug.Log("[Toolbox] PASS "+name+" "+target.name+" center and four corners");
                        }
                        var other=new GameObject("NativeCanvas",typeof(RectTransform),typeof(Canvas));
                        try
                        {
                            var source=other.GetComponent<Canvas>();
                            source.renderMode=RenderMode.WorldSpace;source.worldCamera=camera;
                            var overlay=Place(content,"Overlay",0,0,1920,1080);
                            native.SetParent(source.transform,true);
                            var projected=ToolboxLayout.Measure(overlay,native,hall);
                            if(hall&&(Mathf.Abs(projected.Upper.X-1778)>1||Mathf.Abs(projected.Upper.Y-884)>1)||
                                Mathf.Abs(projected.Lower.X-(hall?1568:1670))>1||Mathf.Abs(projected.Lower.Y-(hall?184:248))>1)
                                throw new InvalidDataException(name+" native controls shifted across canvases");
                            Debug.Log("[Toolbox] PASS "+name+" cross-canvas bounds");
                        }
                        finally{native.SetParent(content,true);UnityEngine.Object.DestroyImmediate(other);}
                    });
                }
                var team=new SceneSheet(510,526,"DPT 统计","Dpt",back:hall,pin:!hall);
                if(!hall)team.Tabs(69,new[]{("Battle","本场"),("Run","本局"),("Round","回合")},"Battle");
                int y=hall?77:113;
                team.Label(hall?"历史冒险":"本场统计",24,y,290,37,19,SceneInk.Gold);
                team.Label("已记 4 回合",362,y,124,37,18,SceneInk.Soft,1);
                team.ScoreLine(y+36,"1,280","320");y+=79;
                foreach(var member in ExampleParty)
                {
                    double part=member.Damage/1280d;
                    team.Contribution(y,"",member.Name,member.Damage.ToString(),part.ToString("0%"),part,false);y+=56;
                }
                team.Label("实扣生命 1,200   ·   破盾 80",20,431,470,38,18,SceneInk.Soft,0);
                team.Button(hall?"Details":"History",hall?"完整记录":"查看历史",77,471,123,38);
                team.Button("Refresh","刷新",355,471,124,38);
                if(hall)
                {
                    Check("LobbyList",ToolboxLayout.DefaultHeight,SceneExample(true,false));
                    Check("LobbyTeam",ToolboxLayout.DefaultHeight,team);
                }
                else
                {
                    Check("BattleDefault",ToolboxLayout.DefaultHeight,ExampleScore(false));
                    Check("Battle52",.52f,ExampleScore(false));
                    Check("BattleTeam52",.52f,team);
                    sceneSample=3;Check("BattleTemp",ToolboxLayout.DefaultHeight,ExampleScore(false));
                }
            }

            public void CaptureGame(Canvas canvas,Camera camera)
            {
                if(Directory.Exists(local))CaptureWorld(canvas,camera);
                for(int i=0;i<GameTabs.Length;i++)
                {
                    ShowGame(i);
                    if(i==8){if(Directory.Exists(local))CaptureBattlefields(canvas,camera);continue;}
                    if(i==7){if(Directory.Exists(local))CaptureMarket(canvas,camera);continue;}
                    if(Directory.Exists(local)&&content.childCount<(i==0||i==2?5:3))throw new InvalidDataException("No scene content for "+GameTabs[i]);
                    string name="GameShowcase-"+new[]{"Cards","Skin","Emoji","Lobby","Map","Battle","LongName"}[i];
                    Render(camera,canvas,name);
                    if((i==3||i==5)&&Directory.Exists(local))CaptureTravel(canvas,camera,i==3);
                    foreach(var frame in content.GetComponentsInChildren<SceneFrame>())
                    {
                        if(!frame.TryGetComponent<CanvasRenderer>(out var renderer)||renderer.materialCount==0)
                            throw new InvalidDataException("Missing scene geometry in "+name+" / "+frame.name);
                    }
                    if(i>=3&&i<=5&&Directory.Exists(local))
                    {
                        if(i==5)content.Find("Reader/Scene/Run").GetComponent<Button>().onClick.Invoke();
                        else content.Find("Dpt").GetComponent<Button>().onClick.Invoke();
                        fullView=true;Draw();
                        canvas.scaleFactor=1600f/1920;
                        Render(camera,canvas,"Toolbox-"+new[]{"Lobby","Map","Battle"}[i-3],1600,900);
                        var corners=new Vector3[4];
                        content.Find("toolbox").GetComponent<RectTransform>().GetWorldCorners(corners);
                        Vector3 upperRight=corners[2];
                        content.Find("Reader").GetComponent<RectTransform>().GetWorldCorners(corners);
                        if(Mathf.Abs(upperRight.x-corners[3].x)>1||corners[3].y<=upperRight.y||
                            corners[3].y-upperRight.y>12)
                            throw new InvalidDataException("Reader detached from the active dock on "+name);
                        if(i==3||i==5)CaptureToolboxClearance(canvas,camera,i==3);
                        canvas.scaleFactor=1;
                        ShowGame(i);
                    }
                    if(i==5)
                    {
                        content.Find("Reader/Scene/Pin").GetComponent<Button>().onClick.Invoke();
                        if(!scenePin)throw new InvalidDataException("DPT pin lost its binding.");
                        Render(camera,canvas,"GameShowcase-Pinned");
                        SceneAct("Pin");
                        SceneAct("Team");
                        Render(camera,canvas,"GameShowcase-Team");
                        ShowGame(i);
                    }
                    canvas.scaleFactor=2f/3;Render(camera,canvas,name+"-Small",1280,720);
                    canvas.scaleFactor=1;Render(camera,canvas,name+"-Wide",2520,1080);
                    if(i==1&&Directory.Exists(local))
                    {
                        standaloneWardrobe=true;fullView=true;gameApplied=false;
                        Draw();Render(camera,canvas,"Wuna-Original");
                        content.Find("Dress/Scene/Next").GetComponent<Button>().onClick.Invoke();
                        if(!gameApplied||worn||!drawerOpen)throw new InvalidDataException("Expected an unsaved costume preview.");
                        Render(camera,canvas,"Wuna-WhiteSun");
                        content.Find("Dress/Scene/Apply").GetComponent<Button>().onClick.Invoke();
                        if(!worn||drawerOpen)throw new InvalidDataException("Expected the wardrobe to close after applying.");
                        Render(camera,canvas,"Wuna-WhiteSun-Applied");
                        CaptureWhiteSun(canvas,camera);
                        standaloneWardrobe=false;
                    }
                }
            }
        }
    }
}
