using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Aura.Gui.Preview;
using Terrias.Companions;
using TMPro;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        // Reconstruct only the native layers needed to check positioning. No native scripts run in the editor.
        public static void PreviewHouse()
        {
            CheckBook(File.ReadAllBytes(BookPath));
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var canvas=new GameObject("Moonlit Grove",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster)).GetComponent<Canvas>();
            var events=new GameObject("Input",typeof(EventSystem)).GetComponent<EventSystem>();
            var textures=new Dictionary<string,Texture2D>();
            var source=Path.Combine(HostReference.Assets,"Resources/ui/scene/MoonlitGrove.prefab");
            var chunks=Regex.Split(File.ReadAllText(source),@"(?m)^--- !u!");
            string Field(string text,string name)=>Regex.Match(text,@"(?m)^  "+name+@": (.*)").Groups[1].Value.Trim();
            string Id(string text)=>Regex.Match(text,@"&(\d+)").Groups[1].Value;
            string Owner(string text)=>Regex.Match(Field(text,"m_GameObject"),@"\d+").Value;
            var names=chunks.Where(t=>t.StartsWith("1 &")).ToDictionary(Id,t=>Field(t,"m_Name"));
            var rects=chunks.Where(t=>t.StartsWith("224 &")).ToDictionary(Id);
            var layout=rects.Values.GroupBy(t=>names[Owner(t)]).ToDictionary(g=>g.Key,g=>g.First());
            var camera=chunks.Single(t=>t.Contains("  sceneRoot: {fileID:")&&t.Contains("  waterParallax:"));
            float F(string n)=>float.Parse(n,CultureInfo.InvariantCulture);
            Vector2 Pair(string t,string key)
            {
                var m=Regex.Match(Field(t,key),@"x: ([-.\d]+), y: ([-.\d]+)");
                return new Vector2(F(m.Groups[1].Value),F(m.Groups[2].Value));
            }
            Texture2D Texture(string path)
            {
                if(textures.TryGetValue(path,out var result))return result;
                result=new Texture2D(2,2,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
                if(!result.LoadImage(File.ReadAllBytes(path)))throw new InvalidDataException(path);
                textures.Add(path,result);return result;
            }
            var files=Directory.GetFiles(Path.Combine(HostReference.Assets,"Texture2D"),"*.png")
                .Where(x=>Regex.IsMatch(Path.GetFileName(x),@"^(?:\d\d|UI)_")).ToDictionary(x=>Path.GetFileNameWithoutExtension(x).Substring(3));
            var design=SceneSurface.Child(canvas.transform,"Design");
            design.localScale=Vector3.one*Pair(layout["Design"],"m_LocalScale").x;
            design.anchoredPosition=Pair(layout["Design"],"m_AnchoredPosition");
            design.sizeDelta=Pair(layout["Design"],"m_SizeDelta");
            var world=SceneSurface.Child(design,"Layers");world.sizeDelta=design.sizeDelta;
            RectTransform Layer(string name,Transform parent,string art=null)
            {
                var r=SceneSurface.Child(parent,name);
                r.sizeDelta=Pair(layout[name],"m_SizeDelta");
                r.anchoredPosition=Pair(layout[name],"m_AnchoredPosition");
                var image=r.gameObject.AddComponent<RawImage>();image.texture=Texture(files[art??name]);image.raycastTarget=false;
                return r;
            }
            void Check(bool ok,string reason){if(!ok)throw new InvalidDataException(reason);}
            try
            {
                var layers=new List<(RectTransform rect,Vector2 origin,float speed)>();
                var actors=new Dictionary<string,RectTransform>();
                var reflections=new Dictionary<string,Image>();
                var primary=Regex.Matches(camera,@"- source: \{fileID: (\d+)\}\s+reflection: \{fileID: (\d+)\}\s+parallax: ([-.\d]+)");
                foreach(Match link in primary)
                {
                    string name=names[Owner(rects[link.Groups[1].Value])];
                    var r=Layer(name,world);
                    actors.Add(name,r);layers.Add((r,r.anchoredPosition,F(link.Groups[3].Value)));
                }
                var water=SceneSurface.Child(world,"Water");
                float line=F(Field(camera,"waterlineY")),compress=F(Field(camera,"reflectionCompression"));
                water.sizeDelta=new Vector2(3289,600);water.anchoredPosition=new Vector2(0,line-300);
                water.gameObject.AddComponent<RectMask2D>();
                var pool=water.gameObject.AddComponent<Image>();pool.color=new Color32(18,54,124,255);
                foreach(var layer in layers.ToArray())
                {
                    string name=layer.rect.name;
                    if(!layout.ContainsKey(name+"_Reflection"))continue;
                    var r=Layer(name+"_Reflection",water,name);
                    r.localScale=new Vector3(1,-compress,1);
                    r.anchoredPosition=new Vector2(layer.origin.x,300-(layer.origin.y-line)*compress);
                    var ink=new Color(.65f,.82f,1,.44f);
                    r.GetComponent<RawImage>().color=ink;
                    layers.Add((r,r.anchoredPosition,layer.speed));
                    if(name is "CharacterWitch" or "Gate")
                    {
                        var p=SceneSurface.Child(r,"WaterMaterial").gameObject.AddComponent<Image>();
                        p.raycastTarget=false;p.color=ink;p.enabled=false;
                        reflections.Add(name,p);
                    }
                }
                foreach(string name in new[]{"Bank","Waterline","WaterGlow","WaterHalo"})
                {
                    var r=Layer(name,world);layers.Add((r,r.anchoredPosition,F(Field(camera,"waterParallax"))));
                }
                var menu=SceneSurface.Child(design,"HouseMenu");
                menu.sizeDelta=Pair(layout["HouseMenu"],"m_SizeDelta");
                menu.anchoredPosition=Pair(layout["HouseMenu"],"m_AnchoredPosition");
                foreach(string item in new[]{"TopBar","DictionaryTopButton","ShopButton","AchievementButton","StartGameButton","CraftButton","SettingButton","MainMenuButton"})
                {
                    var r=Layer(item,menu,item=="TopBar"?"TopBar":item=="StartGameButton"?"FrameLarge":"FrameSmall");
                    r.anchorMin=r.anchorMax=new Vector2(.5f,1);
                    if(item=="TopBar")continue;
                    string icon=item switch{"DictionaryTopButton"=>"Cards","MainMenuButton"=>"Refresh",_=>item.Replace("Button","")};
                    var pic=SceneSurface.Child(r,"Icon").gameObject.AddComponent<RawImage>();
                    pic.texture=Texture(files["Icon"+icon]);pic.SetNativeSize();
                }
                int clicked=0;
                var font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"},28);
                HouseEntranceView PlaceEntry(string layer,HouseEntrance spec,string caption,int cost)
                {
                    var v=SceneSurface.Child(actors[layer],caption).gameObject.AddComponent<HouseEntranceView>();
                    v.Mount(spec,Texture(Path.Combine(HouseArtRoot,"House",spec.Atlas)),reflections[layer],canvas.gameObject,
                        caption,null,()=>clicked+=cost);
                    var h=v.transform.Find("Caption");
                    h.GetComponent<TMP_Text>().enabled=false;
                    var text=SceneSurface.Child(h,"LocalFont").gameObject.AddComponent<Text>();
                    text.font=font;text.raycastTarget=false;text.fontSize=27;text.fontStyle=FontStyle.Bold;
                    text.alignment=TextAnchor.MiddleCenter;text.alignByGeometry=true;text.color=new Color32(255,234,176,255);
                    text.rectTransform.sizeDelta=new Vector2(166,42);text.text=caption;
                    return v;
                }
                var cat=PlaceEntry("CharacterWitch",CompanionEntrances.Keeper,CompanionEntrances.Warehouse,1);
                var home=PlaceEntry("Gate",CompanionEntrances.House,CompanionEntrances.Cottage,10);
                var gate=HouseEntranceView.PlaceGate(actors["Gate"],canvas.gameObject,null,"特瑞厄斯",()=>clicked+=100);
                var plate=gate.transform.Find("Destination");
                plate.GetComponentInChildren<TMP_Text>(true).enabled=false;
                var title=SceneSurface.Child(plate,"LocalFont").gameObject.AddComponent<Text>();
                title.font=font;title.raycastTarget=false;title.fontSize=28;title.alignment=TextAnchor.MiddleCenter;
                title.rectTransform.sizeDelta=new Vector2(201,54);title.color=new Color32(255,230,172,255);
                title.text="特瑞厄斯";
                var output=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/House"))).FullName;
                void Capture(string file,int width,int height,int offset)
                {
                    Render(canvas,width,height,Path.IsPathRooted(file)?file:"House/"+file,()=>{
                        canvas.scaleFactor=Mathf.Min(width/3289f,height/1734f);
                        foreach(var layer in layers)layer.rect.anchoredPosition=layer.origin+Vector2.right*offset*layer.speed;
                        if(file is "Shore" or "Cottage" or "Terrius")
                        {
                            Canvas.ForceUpdateCanvases();canvas.worldCamera.Render();
                            var target=file=="Shore"?cat:file=="Terrius"?gate:home;
                            var rect=(RectTransform)target.transform;
                            var data=new PointerEventData(events)
                            {
                                position=RectTransformUtility.WorldToScreenPoint(canvas.worldCamera,rect.TransformPoint(rect.rect.center))
                            };
                            var hits=new List<RaycastResult>();
                            canvas.GetComponent<GraphicRaycaster>().Raycast(data,hits);
                            var face=target.targetGraphic;
                            Debug.Log($"[LibraryGUI] {file} hit {data.position} ready={target.IsActive()} depth={face.depth} active={face.isActiveAndEnabled} cull={face.canvasRenderer.cull} in={RectTransformUtility.RectangleContainsScreenPoint(rect,data.position,canvas.worldCamera)} target={face.raycastTarget} graphic={face.Raycast(data.position,canvas.worldCamera)} hits="+string.Join(",",hits.Select(h=>h.gameObject.name)));
                            Check(hits.Count>0&&hits[0].gameObject==target.gameObject,"Missing entrance hit on "+file);
                            if(target==gate)
                            {
                                data.position=RectTransformUtility.WorldToScreenPoint(canvas.worldCamera,plate.position);
                                hits.Clear();canvas.GetComponent<GraphicRaycaster>().Raycast(data,hits);
                                Check(hits.Count>0&&hits[0].gameObject==gate.gameObject,"World caption is not clickable.");
                            }
                        }
                    });
                }
                void Run(float time)
                {
                    for(float t=time;t>.00001f;t-=1f/60)
                    {
                        float step=Mathf.Min(t,1f/60);
                        cat.Advance(step,false,true);home.Advance(step,false,true);
                    }
                }
                if(Environment.GetCommandLineArgs().Contains("-auraHouseMotion"))
                {
                    var folder=Directory.CreateDirectory(Path.Combine(Application.dataPath,"../Library/HouseMotion")).FullName;
                    for(int i=0;i<432;i++)
                    {
                        if(i==300)cat.OnPointerEnter(new PointerEventData(events));
                        if(i==329)cat.OnPointerExit(new PointerEventData(events));
                        if(i==384)home.OnPointerEnter(new PointerEventData(events));
                        float pan=Mathf.SmoothStep(0,1,(i-332)/45f);
                        Capture(Path.Combine(folder,i.ToString("D4")),1280,720,Mathf.RoundToInt(Mathf.Lerp(550,-77,pan)));
                        Run(1f/30);
                    }
                    return;
                }
                Capture("Shore",1440,810,550);
                Run(1.05f);Capture("Jump",1440,810,550);
                var pointer=new PointerEventData(events){button=PointerEventData.InputButton.Left};
                cat.OnPointerEnter(pointer);Run(.5f);
                Capture("Keeper",1440,810,550);
                cat.OnPointerExit(pointer);Run(.12f);
                Check(Math.Abs(cat.transform.Find("Pose").GetComponent<RectTransform>().anchoredPosition.y)<1,"A hovered hop must land.");
                home.OnPointerEnter(pointer);Run(.1f);
                Capture("Cottage",1600,900,-77);
                Check(home.transform.Find("Plate").GetComponent<CanvasRenderer>()?.materialCount>0&&
                    cat.transform.Find("FootShadow").GetComponent<CanvasRenderer>()?.materialCount>0,"Caption or shadow missing.");
                home.OnPointerExit(pointer);Run(.1f);
                Capture("Terrius",1920,1080,0);
                Capture("Home",1600,900,0);Capture("Wide",2520,1080,0);
                gate.gameObject.SetActive(false);
                cat.Advance(0,true,false);home.Advance(0,true,false);
                Check(!cat.gameObject.activeSelf&&!reflections["CharacterWitch"].transform.GetChild(0).gameObject.activeSelf&&
                    !home.IsInteractable()&&!home.targetGraphic.raycastTarget,"Dialogue visibility");
                Capture("Dialogue",1440,810,550);
                cat.Advance(0,false,true,-438);home.Advance(0,false,true);
                gate.gameObject.SetActive(true);
                Check(cat.gameObject.activeSelf&&cat.FootX<=-438-90,"Pending actor clearance");
                float first=cat.FootX,min=first,max=first;
                for(int i=0;i<1200;i++)
                {
                    cat.Advance(1f/60,false,true);
                    min=Math.Min(min,cat.FootX);max=Math.Max(max,cat.FootX);
                }
                Check(min>=-812&&max<=-236&&max-min>520,"Patrol extent");
                cat.OnPointerDown(pointer);cat.OnBeginDrag(pointer);cat.OnPointerUp(pointer);cat.OnPointerClick(pointer);
                Check(clicked==0,"A drag must not open a book.");
                cat.OnPointerDown(pointer);cat.OnPointerUp(pointer);cat.OnPointerClick(pointer);
                Check(clicked==1&&!cat.KeyboardActivation,"Mouse entry");
                home.OnSubmit(new BaseEventData(events));
                Check(clicked==11&&home.KeyboardActivation,"Gamepad entry");
                home.Advance(0,false,false);home.OnSubmit(new BaseEventData(events));Check(clicked==11,"Blocked entry");
                Check(!home.targetGraphic.raycastTarget,"A covered entrance must release the pointer.");
                cat.OnPointerDown(pointer);cat.Advance(0,true,false);cat.Advance(0,false,true);
                cat.OnPointerUp(pointer);cat.OnPointerClick(pointer);Check(clicked==11,"Interrupted old press");
                gate.OnPointerDown(pointer);gate.OnBeginDrag(pointer);gate.OnPointerUp(pointer);gate.OnPointerClick(pointer);
                Check(clicked==11,"Dragging the gate must not trigger world selection.");
                gate.OnPointerDown(pointer);gate.OnPointerUp(pointer);gate.OnPointerClick(pointer);
                Check(clicked==111&&!gate.KeyboardActivation,"World gate pointer activation");
                gate.OnSubmit(new BaseEventData(events));
                Check(clicked==211&&gate.KeyboardActivation,"World gate submit");
                var shield=SceneSurface.Child(canvas.transform,"Book").gameObject.AddComponent<HouseBookShield>();
                var paper=SceneSurface.Child(shield.transform,"Paper");
                Check(ExecuteEvents.GetEventHandler<IDragHandler>(paper.gameObject)==shield.gameObject&&
                    ExecuteEvents.GetEventHandler<IPointerDownHandler>(paper.gameObject)==shield.gameObject,"Book drag shielding");
                Debug.Log("[LibraryGUI] House PASS scene anchors, reflections, patrol, dialogue, gestures and focus. "+output);
            }
            finally
            {
                Object.DestroyImmediate(canvas.gameObject);Object.DestroyImmediate(events.gameObject);
                foreach(var texture in textures.Values)Object.DestroyImmediate(texture);
            }
        }
    }
}
