using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using Aura.Gui.Preview;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static void WriteJourneyAlbum(string output,BoundBag[] frames)
        {
            var catalogue=new System.Text.StringBuilder();
            var pending=frames.Select(f=>f.name).ToHashSet();
            void Group(string title,params (string File,string Title)[] entries)
            {
                catalogue.AppendLine("<optgroup label=\""+title+"\">");
                foreach(var (file,label) in entries)
                {
                    if(!pending.Remove(file)||!File.Exists(Path.Combine(output,file+".png")))throw new InvalidDataException(file);
                    bool sizes=File.Exists(Path.Combine(output,file+"-2520x1080.png"));
                    catalogue.AppendLine("<option value=\""+file+"\""+(sizes?" data-sizes":"")+">"+label+"</option>");
                }
                catalogue.AppendLine("</optgroup>");
            }
            Group("首图",("Opening","预览主题"),("Selected","选定主题"),("CardDetail","主题牌详情"));
            Group("地图与震荡",("Map","深渊震荡"),("Shock","房主选择"),("Guest","队员查看"));
            Group("里程碑",("Milestone","个人奖励"),("Visitor","异界来客"),("Exhausted","无奖励退出"));
            Group("指定实物",("Relic","遗物馈赠"),("RelicDetail","遗物详情"),("Purify","焚毁净化"),("PhysicalDetail","同名牌详情"),
                ("Lost","原目标失效"),("Etch","绝灭铭刻"));
            Group("等待与撤离",("Progress","队伍进度"),("Departure","房主确认撤离"),("GuestExit","队员查看撤离"));
            if(pending.Count!=0)throw new InvalidDataException(string.Join(", ",pending));
            var template=Path.Combine(Application.dataPath,"../../Terrias/GUI/Masters/EndlessAbyss/UnityAlbum.html");
            File.WriteAllText(Path.Combine(output,"index.html"),File.ReadAllText(template).Replace("Unity 母版","正式界面包 · Unity 回读")
                .Replace("{{Options}}",catalogue.ToString()));
        }

        [Serializable] sealed class JourneyFrames
        {
            public BoundBag[] frames=Array.Empty<BoundBag>();
            public BoundBag[] maps=Array.Empty<BoundBag>();
        }
        static void CaptureAbyssPanel(Canvas canvas,EndlessAbyssPreview demo)
        {
            const string folder="EndlessAbyssLive/";
            var file=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui",folder,"views.json"));
            var data=JsonUtility.FromJson<JourneyFrames>(File.ReadAllText(file));
            var frames=data.frames;
            var maps=data.maps.ToDictionary(f=>f.name);
            if(!new[]{"Progress","Departure","GuestExit"}.All(maps.ContainsKey))throw new InvalidDataException("Missing map under a dialog");
            var bundle=AssetBundle.LoadFromMemory(File.ReadAllBytes(AbyssPackage));
            if(!bundle||frames.Length<15)throw new InvalidDataException("Missing journey frames or bundle");
            GameObject view=null,map=null;
            try
            {
                demo.Draw(EndlessAbyssPreview.View.Map);
                demo.window.gameObject.SetActive(false);
                var palette=bundle.LoadAssetWithSubAssets<Sprite>(AbyssPalette).ToDictionary(s=>s.name);
                var master=bundle.LoadAsset<GameObject>(AbyssMaster);
                PanelSurface.ValidatePrefab(master);
                map=Object.Instantiate(master,canvas.transform,false);
                var background=map.AddComponent<PanelSurface>();
                var mapLabels=demo.LocalLabels(map.transform);
                background.Initialize(null,_=>{},null,true,message=>throw new InvalidDataException(message));
                view=Object.Instantiate(master,canvas.transform,false);
                var labels=demo.LocalLabels(view.transform).Concat(mapLabels).ToArray();
                var surface=view.AddComponent<PanelSurface>();
                surface.Initialize(null,_=>{},null,true,message=>throw new InvalidDataException(message));
                foreach(var frame in frames)
                {
                    if(frame.prefab!=AbyssMaster)throw new InvalidDataException(frame.prefab);
                    maps.TryGetValue(frame.name,out var backdrop);
                    if(backdrop==null)map.SetActive(false);
                    string clicked=null;
                    void Capture(int width,int height)
                    {
                        var name=frame.name+(width==1600?"":"-"+width+"x"+height);
                        Render(canvas,width,height,folder+name,()=>{
                            canvas.scaleFactor=Mathf.Min(width/1600f,height/900f);
                            Canvas.ForceUpdateCanvases();
                            if(backdrop!=null)
                            {
                                background.Bind(backdrop.parts,key=>palette[key],demo.ReferenceArt,key=>default,(_,_)=>{});
                                if(!map.transform.Find("Map/Crown").gameObject.activeInHierarchy)
                                    throw new InvalidDataException("Missing crown under "+frame.name);
                            }
                            surface.Bind(frame.parts,key=>palette[key],demo.ReferenceArt,key=>default,
                                (_,key)=>clicked=key,previewed:key=>clicked=key);
                            foreach(var pair in labels)
                            {
                                var t=pair.Key.GetComponent<TMP_Text>();var label=pair.Value;
                                label.alignByGeometry=true;label.text=t.text;label.color=t.color;
                            }
                            Canvas.ForceUpdateCanvases();
                        });
                    }
                    Capture(1600,900);
                    if(frame.name is "Opening" or "Map" or "Shock" or "Milestone" or "Purify" or "Relic" or "Departure")
                    {
                        Capture(1280,720);Capture(1920,1080);Capture(1024,768);Capture(2520,1080);
                    }
                    foreach(var p in frame.parts.Where(p=>p.Type==PanelSheet.Kind.Button&&p.Enabled))
                    {
                        var button=view.transform.Find(p.Path).GetComponent<Button>();
                        if(!button.isActiveAndEnabled||!button.IsInteractable())throw new InvalidDataException(frame.name+" hidden input "+p.Path);
                        button.onClick.Invoke();
                        if(clicked!=p.Key)throw new InvalidDataException(frame.name+" stale input "+p.Path);
                    }
                    if(frame.name=="Opening")
                    {
                        const string key="Journey/Stage/Opening/Book/Theme1";
                        var go=view.transform.Find(key).gameObject;
                        ExecuteEvents.Execute(go,new PointerEventData(EventSystem.current),ExecuteEvents.pointerEnterHandler);
                        if(clicked!="Preview/"+key)throw new InvalidDataException("Pointer preview missing");
                        clicked=null;
                        ExecuteEvents.Execute(go,new BaseEventData(EventSystem.current),ExecuteEvents.selectHandler);
                        if(clicked!="Preview/"+key)throw new InvalidDataException("Focused preview missing");
                        ExecuteEvents.Execute(go,new BaseEventData(EventSystem.current),ExecuteEvents.deselectHandler);
                    }
                }
                WriteJourneyAlbum(Path.GetDirectoryName(file),frames);
                Debug.Log("[LibraryGUI] Abyss panel rebound from Terrias.Runtime and bundle: "+frames.Length);
            }
            finally
            {
                if(view)Object.DestroyImmediate(view);
                if(map)Object.DestroyImmediate(map);
                bundle.Unload(true);
            }
        }
    }
}
