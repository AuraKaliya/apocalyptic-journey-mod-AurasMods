using System;
using System.Collections.Generic;
using Aura.Core.Presentation;
using TMPro;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            int sampleIndex;
            void CardStates()
            {
                var list=Box(staging,"CardStates",502,0,636,850);
                var samples=new List<Action>();
                var group=list.gameObject.AddComponent<CanvasGroup>();
                group.interactable=false;group.blocksRaycasts=false;
                bool personal=Exists("SettingsPersonalCard");
                void State(int i,string title,string id,int action,bool over=false,bool pressed=false,bool focused=false)
                {
                    float top=382-i*140;
                    var heading=Object.Instantiate(library.Prefab("Section"),list,false);
                    heading.name="StateTitle"+i;
                    var label=heading.GetComponentInChildren<TMP_Text>(true);
                    label.text=title;label.fontSize=26;label.color=Gold;
                    Theme(library).Bind(heading.GetComponent<Image>(),ControlFace.Section);
                    Anchor((RectTransform)heading.transform,0,.5f,1,.5f,0,top-24,0,top+24);
                    heading.SetActive(true);
                    var cells=new Dictionary<string,RectTransform>();
                    var model=i==5&&personal?ReadModel("SettingsPersonalCard",out _):
                        id=="records/data"?ReadModel("SettingsFields",out _):sample;
                    var card=DrawModel(library,list,pageAssets,"ToolCard",model["Module/"+id],model,cells,out _);
                    card.name="State"+i;
                    Anchor(card,0,.5f,1,.5f,0,top-103,0,top-31);
                    var controls=model["Actions/"+id].Children;
                    samples.Add(()=>
                    {
                        if(over)card.GetComponent<ToolCardSurface>().OnPointerEnter(null);
                        if(id=="gameplay/start")cells[controls[1].Key].GetComponent<CommonSkin>().Paint(true,false,false,false,false);
                        var face=cells[controls[action].Key].GetComponent<CommonSkin>();
                        face.Paint(face.Selected,over,pressed,focused,false);
                    });
                }
                State(0,"悬停齿轮","gameplay/start",0,over:true);
                State(1,"按下齿轮","gameplay/start",0,over:true,pressed:true);
                State(2,"键盘焦点","gameplay/random",1,focused:true);
                State(3,"关闭后仍可设置","records/data",0);
                State(4,"悬停单一入口","gameplay/cards",0,over:true);
                if(personal)State(5,"还原个人设置","gameplay/start",2,over:true);
                else State(5,"导航到齿轮","gameplay/start",0,focused:true);
                Skin(list.gameObject,content);
                foreach(var paint in samples)paint();
            }
            void DrawGallery()
            {
                var trim=Box(content,"GalleryNavigation",0,475,1736,64);
                TextAt(Box(trim,"Heading",-726,0,284,64),"组件图鉴",34,TextAnchor.MiddleLeft).fontStyle=FontStyle.Bold;
                float left=-650;
                for(int i=0;i<Chapters.Length;i++)
                {
                    int n=i;
                    var r=Action(trim,"Page"+i,Chapters[i],()=>Choose(n),n==page);
                    float width=Chapters[i].Length*18+10;
                    r.sizeDelta=new Vector2(width,52);r.anchoredPosition=new Vector2(left+width/2,0);
                    foreach(var label in r.GetComponentsInChildren<Text>())label.fontSize=18;
                    left+=width+5;
                }
                var jump=Action(trim,"Settings","查看设置  ›",()=>Show(false));
                jump.anchoredPosition=new Vector2(756,0);jump.sizeDelta=new Vector2(224,52);
                string note;
                if(page==13)
                {
                    DrawFieldGallery();
                    note="悬停或用方向键聚焦徽章查看说明。切换层数或点选月反应可查看对应表现。";
                }
                else if(page==12)
                {
                    DrawMarketGallery();
                    note="点选实物、比较附魔，右键打开快捷操作。示例交易只影响本页，切换示例后重置。";
                }
                else if(page==11)
                {
                    DrawSceneGallery();
                    note="小窗与游戏共用控件。F9 可在备战、地图和战斗画面上试用。";
                }
                else if(page==0)
                {
                    DrawControlSheet();
                    note="试试切换开关、勾选、搜索和调节数值。操作只影响本页。";
                }
                else if(page==2)
                {
                    // Build transient copies with the same recipes as CoreCommon and CoreSettings.
                    // Opening those source scenes activates unbound host TMP labels during Play Mode.
                    var frame=Rect("SourceExamples",staging);
                    Anchor(frame,0,0,1,1);
                    var controls=Rect("Controls",frame);
                    var dialogs=Rect("Dialogs",frame);
                    Anchor(controls,0,0,1,1);
                    Anchor(dialogs,0,0,1,1);
                    library.temporaryExamples=true;
                    try
                    {
                        Examples(library,controls,dialogs);
                        ConfirmationGuide(frame);
                    }
                    finally
                    {
                        library.temporaryExamples=false;
                    }
                    foreach(Transform child in frame)child.gameObject.SetActive(child.name=="Dialogs");
                    Skin(frame.gameObject,content);
                    WireDialogs(dialogs);
                    note="删除确认   /   存档替换   /   单项选择     ·     操作只影响展示";
                }
                else if(page==1)
                {
                    var host=Box(content,"CardExamples",-380,0,962,874);
                    DrawDirectory(host);
                    if(Exists("SettingsFields"))CardStates();
                    note=Exists("SettingsFields")?"在左侧切换、展开或编辑数值。右侧展示同一套卡片的操作反馈。":"仅展示示例布局";
                }
                else
                {
                    var choices=page==3?
                        new[]{("数据记录","Settings-records"),("文件日志","Settings-logs"),("引擎日志","Settings-engine"),("创作素材","MaterialOverview")}:
                        page==5?StudioExamples:page==10?MediaExamples:page>=6?CreationExamples(page):WindowSamples;
                    string name=choices[sampleIndex].Item2;
                    int rowIndex=0;
                    if(page==10)
                    {
                        var groups=new[]{("卡牌视觉","Visual"),("角色皮肤","Role"),("像素表情工坊","Emoji")};
                        for(int g=0;g<groups.Length;g++)
                        {
                            var group=groups[g];
                            int first=Array.FindIndex(choices,x=>x.Item2.StartsWith(group.Item2,StringComparison.Ordinal));
                            var category=Action(content,"MediaGroup-"+g,group.Item1,()=>{sampleIndex=first;Draw();},
                                name.StartsWith(group.Item2,StringComparison.Ordinal));
                            category.sizeDelta=new Vector2(258,54);category.anchoredPosition=new Vector2(-734,373-g*60);
                        }
                    }
                    for(int i=0;i<choices.Length;i++)
                    {
                        if(page==10&&choices[i].Item2[0]!=name[0])continue;
                        int index=i;
                        var link=Action(content,"Sample-"+i,choices[i].Item1,()=>{sampleIndex=index;Draw();},i==sampleIndex);
                        link.sizeDelta=new Vector2(258,page==10?48:page>=6?42:62);
                        link.anchoredPosition=new Vector2(-734,page==10?176-rowIndex++*54:page>=6?378-i*49:350-i*82);
                    }
                    var board=Box(content,"WindowSample",160,0,1430,804);
                    var wall=Pic(board,"Plate",null,new Color32(14,12,38,255));
                    Anchor(wall,0,0,1,1);
                    if(OpeningSample(name)||Finishing(name)||Exists(name))
                    {
                        var reference=Box(board,"DesignCanvas",0,0,1920,1080);
                        reference.localScale=Vector3.one*(804f/1080);
                        DrawWindow(name,reference);
                        var group=board.gameObject.AddComponent<CanvasGroup>();
                        group.interactable=false;group.blocksRaycasts=false;
                        var open=Action(content,"Open",page==5?"编辑此蓝图   ›":page==10?"打开样例   ›":page>=6?"打开工坊   ›":"打开大窗   ›",()=>Launch(name));
                        open.sizeDelta=new Vector2(258,62);open.anchoredPosition=new Vector2(-734,page>=6?-372:300-choices.Length*82);
                        var hit=Box(content,"Inspect",160,0,1430,804);
                        hit.gameObject.AddComponent<Image>().color=Color.clear;
                        Bind(hit,()=>Launch(name));
                    }
                    else TextAt(board,"尚未生成样张",24);
                    note=page==10?"卡牌视觉、角色皮肤与像素表情。F9 可对照游戏原有布局。":page==9?"示例战斗与状态仅供预览。可以逐步执行、调整场景或定位节点，返回后清空示例。":page>=7?"打开工坊可操作独立副本。仅使用示例文件和本地发布记录，退出样例后清空。":
                        page>=6?"打开工坊可修改样例。导入使用示例图片，预览不会写入游戏仓库。":
                        page==5?"点击蓝图进入工坊。可连线、修改参数和试算。退出示例时清除本次编辑。":
                        "点击样张打开详情。灰色操作仅供查看，修改只保留在本次模拟中。";
                }
                TextAt(Box(content,"Notes",0,-485,1740,42),note,21).color=new Color32(213,203,224,255);
            }

            void SegmentButtons(Transform options)
            {
                foreach(Transform part in options)
                {
                    var chosen=part;
                    if(!part.Find("Selection"))continue;
                    Bind(chosen,()=>
                    {
                        foreach(Transform other in options)
                            if(other.TryGetComponent<CommonSkin>(out var skin))skin.Paint(other==chosen,false,false,false,false);
                            else if(other.Find("Selection") is {} layer)layer.gameObject.SetActive(other==chosen);
                    });
                }
            }
            void WireDialogs(Transform area)
            {
                foreach(string key in new[]{"ConfirmDialog","ReplaceDialog"})
                {
                    var dialog=area.Find(key);
                    string message=dialog.Find("Message").GetComponentInChildren<Text>(true).text;
                    foreach(string command in new[]{"Confirm","Cancel"})
                    {
                        var btn=dialog.Find(command);
                        Bind(btn,()=>
                        {
                            var text=dialog.Find("Message").GetComponentInChildren<Text>(true);
                            text.text=text.text==message?btn.Find("Label").GetComponentInChildren<Text>(true).text:message;
                        });
                    }
                }
                var list=area.Find("ChoiceDialog/Body/Options/Viewport/Content");
                if(list)SegmentButtons(list);
            }
            void Picture(Transform parent,string file)
            {
                var t=new Texture2D(2,2,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
                pageAssets.Add(t);
                if(!t.LoadImage(File.ReadAllBytes(file),true))throw new InvalidDataException(file);
                var sprite=Sprite.Create(t,new Rect(0,0,t.width,t.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
                pageAssets.Add(sprite);
                var layer=Rect("PreviewImage",parent);
                Anchor(layer,0,0,1,1);
                var art=layer.gameObject.AddComponent<Image>();
                art.sprite=sprite;art.preserveAspect=true;art.raycastTarget=false;
                parent.GetComponent<DetailPicture>()?.Fit(art);
            }
        }
    }
}
