using System;
using Aura.Core.Presentation;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using Aura.Gui.Preview;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase : IDisposable
        {
            public static readonly string[] Chapters={"基础控件","功能卡片","弹窗与选择","表单与列表","详情大窗","蓝图编辑器","卡牌创作","作品库","交换与发布","试算与检查","表现资源","场景小窗","物品交易","场地徽章"};
            static readonly string[] Native={"音画","游戏","反馈","键位","妙妙工具"};
            const string Art="Resources/icon/ui_icons/native/";
            const string PanelArt=Art+"设置菜单栏ui/大设置/";
            readonly string local=ReferenceAssets;
            readonly ShowcaseStage stage;
            readonly Library library=Read();
            readonly SettingsMenu directory=Menu();
            readonly List<Object> lifetime=new(),pageAssets=new();
            readonly Dictionary<string,Texture2D> images=new();
            readonly Font font;
            RectTransform root,content,staging;
            bool gallery;
            int page,tab=4;
            string category="all";
            string query="";
            string detail="";
            bool closed;
            public int PageIndex=>game?examplePage:gallery?page:Array.FindIndex(directory.categories,c=>c.id==category);
            public string[] Tabs=>game?GameTabs:gallery?Chapters:directory.categories.Select(c=>c.title).ToArray();
            public string PageName=>game?GameTabs[examplePage]:gallery?Chapters[page]:tab!=4?Native[tab]:category+" "+detail;

            public Showcase(ShowcaseStage owner)
            {
                stage=owner;
                font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"},36);
                lifetime.Add(font);
                if(!font)throw new InvalidDataException("A local Chinese font is required for the gallery.");
                Debug.Log("[Showcase] Text adapter "+font.name+" / "+string.Join(", ",font.fontNames));
                root=Rect("Review",stage.transform);
                root.gameObject.hideFlags=HideFlags.DontSave;
                // A fixed reference surface fits within the Expand canvas, even in free aspect Game views.
                root.sizeDelta=new Vector2(1920,1080);
                var background=Pic(root,"Background",Art+"局外商店/完整背景/Render 3_00000",new Color32(12,10,38,255));
                Anchor(background,0,0,1,1);
                if(!Application.isBatchMode)
                {
                    // Keep the Game view clear of "No cameras rendering" in this standalone UI scene.
                    var camera=Rect("BackdropCamera",root).gameObject.AddComponent<Camera>();
                    camera.clearFlags=CameraClearFlags.SolidColor;
                    camera.backgroundColor=new Color32(7,6,24,255);
                    camera.cullingMask=0;camera.depth=-100;
                }
                staging=Rect("Staging",root);
                Anchor(staging,0,0,1,1);
                staging.gameObject.SetActive(false);
            }

            public void Dispose()
            {
                EndPage();
                ReleaseStudio();
                if(root)Object.DestroyImmediate(root.gameObject);
                Release(pageAssets);
                Release(lifetime);
            }
            static void Release(List<Object> list)
            {
                for(int i=list.Count-1;i>=0;i--)if(list[i])Object.DestroyImmediate(list[i]);
                list.Clear();
            }
            void EndPage()
            {
                diagramView=null;pendingStudio=false;
                foreach(var field in fields)field.Dispose();
                fields.Clear();
                cancelPending=null;confirmation=null;
                if(content)
                {
                    foreach(var field in content.GetComponentsInChildren<InputField>(true))
                    {
                        field.onSubmit.RemoveAllListeners();
                        field.onEndEdit.RemoveAllListeners();
                        field.onValueChanged.RemoveAllListeners();
                    }
                    var system=UnityEngine.EventSystems.EventSystem.current;
                    if(system&&!system.alreadySelecting&&system.currentSelectedGameObject&&
                        system.currentSelectedGameObject.transform.IsChildOf(content))system.SetSelectedGameObject(null);
                    Object.DestroyImmediate(content.gameObject);
                }
                nodes.Clear();sample=null;
                Release(pageAssets);
            }
            void Begin()
            {
                EndPage();
                content=Rect("Surface",root);
                Anchor(content,0,0,1,1);
            }
            public void Show(bool components)
            {
                ExitStudio();
                sceneInSettings=false;game=false;gallery=components;
                ResetDirectory();
                tab=4;detail="";closed=false;
                Draw();
            }
            public void Switch()=>Show(!gallery);
            public void Choose(int index)
            {
                ExitStudio();
                if(game){ShowGame(index);return;}
                if(gallery){page=index;sampleIndex=0;ResetDirectory();}
                else {category=directory.categories[index].id;query="";tab=4;}
                detail="";closed=false;
                Draw();
            }
            public void Back()
            {
                if(sceneInSettings){sceneInSettings=false;Draw();return;}
                if((game&&examplePage==7||gallery&&page==12)&&market)
                {
                    if(sampleShop.Confirm!=null){MarketAction("Close");return;}
                    if(market.Back())return;
                    if(game&&fullView){fullView=false;Draw();return;}
                }
                if(game&&examplePage==8&&fullView){fullView=false;Draw();return;}
                if(game&&examplePage>=3&&sceneOpen){SceneAct("Close");return;}
                if(game){if(drawerOpen){drawerOpen=false;gameApplied=worn;Draw();}else Show(false);return;}
                if(cancelPending!=null){cancelPending();return;}
                if(detail.Length!=0){ReturnDetail();return;}
                if(closed){Show(false);return;}
                if(tab!=4)tab=4;
                else if(query.Length!=0)query="";
                else if(gallery){Show(false);return;}
                else closed=true;
                Draw();
            }
            public void Draw()
            {
                Begin();
                if(game)DrawGame();
                else if(closed)
                {
                    var resume=Action(content,"Reopen","返回设置",()=>Show(false));
                    resume.sizeDelta=new Vector2(260,72);
                }
                else if(detail.Length!=0)DrawDetail();
                else if(gallery)DrawGallery();
                else
                {
                    DrawSettings();
                    if(sceneInSettings)DrawSceneSettings();
                }
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(content);
                Canvas.ForceUpdateCanvases();
                EditorApplication.QueuePlayerLoopUpdate();
            }

            RectTransform Box(Transform parent,string name,float x,float y,float w,float h)
            {
                var r=Rect(name,parent);r.sizeDelta=new Vector2(w,h);
                r.anchoredPosition=new Vector2(x,y);
                return r;
            }
            RectTransform Pic(Transform parent,string name,string file,Color fallback,Rect? slice=null)
            {
                var r=Rect(name,parent);
                var image=r.gameObject.AddComponent<Image>();
                image.raycastTarget=false;
                image.color=fallback;
                if(file==null)return r;
                if(!images.TryGetValue(file,out var t))
                {
                    string path=Path.Combine(local,file+".png");
                    if(!File.Exists(path))return r;
                    t=new Texture2D(2,2,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
                    lifetime.Add(t);
                    if(!t.LoadImage(File.ReadAllBytes(path),true))return r;
                    t.filterMode=FilterMode.Point;t.wrapMode=TextureWrapMode.Clamp;
                    images[file]=t;
                }
                var sprite=Sprite.Create(t,slice??new Rect(0,0,t.width,t.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
                (parent==root?lifetime:pageAssets).Add(sprite);
                image.sprite=sprite;
                image.color=Color.white;
                return r;
            }
            Text TextAt(Transform parent,string value,int size,TextAnchor alignment=TextAnchor.MiddleCenter)
            {
                var r=Rect("Caption",parent);Anchor(r,0,0,1,1);
                var t=r.gameObject.AddComponent<Text>();
                t.text=value;t.font=font;t.fontSize=size;t.alignment=alignment;
                t.color=Gold;t.raycastTarget=false;t.supportRichText=false;
                t.alignByGeometry=true;
                return t;
            }
            Button Bind(Transform target,Action clicked)
            {
                if(!target.TryGetComponent<Graphic>(out var graphic))graphic=target.gameObject.AddComponent<Image>();
                graphic.raycastTarget=true;
                if(!target.TryGetComponent<Button>(out var b))b=target.gameObject.AddComponent<Button>();
                b.targetGraphic=graphic;b.transition=Selectable.Transition.ColorTint;
                var colors=b.colors;
                colors.highlightedColor=new Color(1.14f,1.14f,1.14f);
                colors.pressedColor=new Color(.75f,.71f,.77f);
                colors.disabledColor=new Color(.7f,.68f,.74f,.7f);
                colors.fadeDuration=.08f;b.colors=colors;
                if(target.TryGetComponent<CommonSkin>(out var skin))
                {
                    b.transition=Selectable.Transition.None;
                    var preview=target.GetComponent<ShowcaseFeedback>()??target.gameObject.AddComponent<ShowcaseFeedback>();
                    preview.Link(skin,b);
                }
                b.onClick.AddListener(()=>clicked());
                return b;
            }
            RectTransform Action(Transform parent,string name,string text,Action pressed,bool selected=false)
            {
                var go=Object.Instantiate(library.Prefab("Segment"),staging,false);
                Theme(library).Bind(go.GetComponent<Image>(),ControlFace.Category,selected);
                RemoveHostText(go);
                go.transform.SetParent(parent,false);
                go.name=name;
                var r=(RectTransform)go.transform;
                r.Find("Frame").GetComponent<CanvasGroup>().alpha=selected?1f:.54f;
                r.Find("Selection").gameObject.SetActive(selected);
                r.Find("Label").gameObject.SetActive(false);
                TextAt(r,text,22);
                Bind(r,pressed);go.SetActive(true);
                return r;
            }

            void DrawSettings()
            {
                // SettingUI.prefab, build 25641160. Frame texture already contains its transparent offset.
                var window=Box(content,"Windows",0,0,740,916);
                var plate=Pic(window,"background",PanelArt+"设置底面",new Color32(8,7,42,255));
                if(plate.GetComponent<Image>().sprite)plate.sizeDelta=new Vector2(1920,1080);
                else {plate.anchoredPosition=new Vector2(82,4);plate.sizeDelta=new Vector2(968,896);}
                var bar=Box(window,"Buttons",-178,458,476,51);
                for(int i=0;i<Native.Length;i++)
                {
                    int n=i;
                    bool active=n==tab;
                    float width=n==4?Mathf.Clamp(fontSize(Native[n])+32,150,202):114;
                    var state=Pic(bar,"Tab-"+n,PanelArt+"设置散件 1",new Color32(15,12,48,255),
                        active?new Rect(7,1015,114,58):new Rect(135,1022,114,51));
                    state.sizeDelta=new Vector2(width,active?58:51);
                    state.anchoredPosition=new Vector2(-218+114*n+width*.5f,active?-7.5f:-4);
                    TextAt(state,Native[n],30);
                    Bind(state,()=>{tab=n;Draw();});
                }
                var close=Pic(content,"ExitButton",Art+"局外商店/关闭按钮",Color.black,new Rect(127,0,68,67));
                Anchor(close,1,1,1,1,-94,-92,-26,-25);
                if(!close.GetComponent<Image>().sprite)TextAt(close,"×",36);
                Bind(close,()=>{closed=true;Draw();});
                var slot=Box(window,"setting",82,4,962,874);
                if(tab==4)DrawDirectory(slot);
                else NativeReference(slot);
                float fontSize(string caption)
                {
                    var settings=new TextGenerationSettings{font=font,fontSize=30,scaleFactor=1f,lineSpacing=1f};
                    return Mathf.Ceil(new TextGenerator().GetPreferredWidth(caption,settings));
                }
            }

            // Non-operational neighbouring tabs retain their headings for scale and alignment.
            // Never submit feedback, change input bindings or touch system audio from a preview.
            void NativeReference(RectTransform slot)
            {
                string[][] groups=tab switch
                {
                    0=>new[]{new[]{"画面","模式　　　　无边框　　窗口","低配模式　　　　关闭","窗口大小　　　1920 × 1080","帧率　　　　　　165"},
                        new[]{"声音","角色配音　　　　开启","全局音量　　　　100","背景音乐　　　　100","音效　　　　　　100","旁白音量　　　　100"}},
                    1=>new[]{new[]{"其他","推演剧情　　　　　开启","加速模式　　　　　关闭","指向卡牌自指　　　关闭","语言　　　　　简体中文"},new[]{"返回","返回魔女小镇","退出游戏"}},
                    2=>new[]{new[]{"反馈","请输入文本","","","","发送反馈"}},
                    _=>new[]{new[]{"键位设置","重开战斗","结束回合　　　　　　E"}}
                };
                int y=415;
                foreach(var group in groups)
                {
                    var title=Box(slot,"Section",0,y-32,902,64);
                    title.gameObject.AddComponent<Image>().color=new Color32(15,13,52,255);
                    TextAt(title,"    "+group[0],34,TextAnchor.MiddleLeft);
                    y-=78;
                    foreach(string value in group.Skip(1))
                    {
                        var line=Box(slot,"Reference",0,y-32,902,64);
                        line.gameObject.AddComponent<Image>().color=new Color32(24,21,56,255);
                        TextAt(line,value,26);y-=64;
                    }
                    y-=18;
                }
                TextAt(Box(slot,"Scope",0,-398,902,36),"布局参照    ·    请切换至妙妙工具体验操作",19).color=new Color32(185,175,199,255);
            }
        }
    }
}
