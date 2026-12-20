using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine.Video;
using UnityEditor;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using Aura.Gui.Preview;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static async Task CheckWarehousePlayBindings(Canvas canvas)
        {
            var directory=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SpiritWarehouseLive"));
            var samples=JsonUtility.FromJson<BagFrames>(File.ReadAllText(Path.Combine(directory,"views.json"))).frames;
            BoundBag Frame(string name)=>samples.Single(s=>s.name==name);
            var pack=AssetBundle.LoadFromMemory(File.ReadAllBytes(Path.Combine(BagSource,"GUI/Bundles/spiritwarehouse.bundle")));
            GameObject root=null;
            try
            {
                var palette=pack.LoadAssetWithSubAssets<Sprite>("Assets/SpiritWarehousePalette.asset").ToDictionary(s=>s.name);
                PanelSurface Open(string name)
                {
                    if(root)Object.DestroyImmediate(root);
                    root=Object.Instantiate(pack.LoadAsset<GameObject>(Frame(name).prefab),canvas.transform,false);
                    foreach(var t in root.GetComponentsInChildren<TMP_Text>(true))t.enabled=false;
                    var view=root.AddComponent<PanelSurface>();
                    view.Initialize(null,_=>{},null,true);
                    return view;
                }
                string value="";int edits=0,notifications=0;
                var surface=Open("Search");
                void Bind(string name,bool missing=false)=>surface.Bind(Frame(name).parts,k=>palette[k],_=>null,
                    _=>default,(_,_)=>{},change:(k,v)=>{value=k+"/"+v;edits++;},
                    movieFile:k=>missing?null:Path.Combine(BagSource,"GUI/Sources/SpiritWarehouse/WishOpening.mp4"),
                    finished:k=>{if(k!="FilmEnded")throw new InvalidDataException(k);notifications++;return true;});
                Bind("Search");
                var search=root.transform.Find("Collection/Search").GetComponent<TMP_InputField>();
                foreach(var text in new[]{"昭","昭武","昭武翎羽"})search.onValueChanged.Invoke(text);
                await Task.Yield();await Task.Yield();
                if(edits!=1||value!="Search/昭武翎羽")throw new InvalidDataException("Pasted search was truncated: "+value+" / "+edits);
                search.onValueChanged.Invoke("stale");Bind("Formation");
                await Task.Yield();await Task.Yield();
                if(edits!=1)throw new InvalidDataException("Late search replaced the new page");
                surface=Open("Opening");Bind("Opening");
                var movie=root.GetComponentInChildren<VideoPlayer>();
                long highest=-1;double until=EditorApplication.timeSinceStartup+18;
                while(notifications==0&&EditorApplication.timeSinceStartup<until)
                {
                    if(movie&&movie.isPrepared)highest=Math.Max(highest,movie.frame);
                    await Task.Yield();
                }
                await Task.Yield();
                if(notifications!=1||highest<120)throw new InvalidDataException("Release playback failed at "+highest+" / "+notifications);
                Bind("WishResults");
                var cards=root.transform.Find("Results/Cards").GetComponentsInChildren<CanvasGroup>();
                var confirm=root.transform.Find("Results/Return").GetComponent<Button>();
                if(cards.Length!=10||cards[9].alpha!=0||confirm.interactable)throw new InvalidDataException("Release reveal start");
                until=EditorApplication.timeSinceStartup+5;
                while(cards[9].alpha<1&&EditorApplication.timeSinceStartup<until)await Task.Yield();
                if(movie||!confirm.interactable||cards.Any(c=>c.alpha<1||c.transform.localScale!=Vector3.one))
                    throw new InvalidDataException("Release reveal not finished or video retained");
                Bind("Opening",true);
                await Task.Yield();await Task.Yield();await Task.Yield();
                if(notifications!=2)throw new InvalidDataException("Missing movie did not advance once");
                Debug.Log("[LibraryGUI] Release input, movie frame "+highest+", ten items, teardown and fallback passed.");
            }
            finally{if(root)Object.DestroyImmediate(root);pack.Unload(true);}
        }
        static void CheckWarehouseBindings(Canvas canvas,SpiritWarehousePreview demo)
        {
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SpiritWarehouseLive"));
            var frames=JsonUtility.FromJson<BagFrames>(File.ReadAllText(Path.Combine(folder,"views.json"))).frames;
            var bytes=File.ReadAllBytes(Path.Combine(BagSource,"GUI/Bundles/spiritwarehouse.bundle"));
            string main=Bag.Warehouse.PathRoot+"/SpiritWarehouse.prefab";
            const string palettePath="Assets/SpiritWarehousePalette.asset",boundsPath="Assets/SpiritWarehousePalette.bytes";
            CheckSpiritPackage(bytes,main,palettePath,boundsPath,true);
            var pack=AssetBundle.LoadFromMemory(bytes);
            GameObject view=null;
            try
            {
                demo.Draw(SpiritWarehousePreview.View.Collection);
                demo.window.gameObject.SetActive(false);
                var palette=pack.LoadAssetWithSubAssets<Sprite>(palettePath).ToDictionary(s=>s.name);
                var bounds=pack.LoadAsset<TextAsset>(boundsPath);
                string current="";
                PanelSurface surface=null;
                foreach(var frame in frames)
                {
                    if(current!=frame.prefab)
                    {
                        current=frame.prefab;
                        if(view)Object.DestroyImmediate(view);
                        view=Object.Instantiate(pack.LoadAsset<GameObject>(current),canvas.transform,false);
                        demo.LocalLabels(view.transform);
                        surface=view.AddComponent<PanelSurface>();
                        surface.Initialize(null,_=>{},bounds,true);
                    }
                    var poses=frame.poses.ToDictionary(p=>p.key);
                    PanelPose PoseOf(string key)
                    {
                        var pose=demo.LocalPose(poses[key].subject,poses[key].animated);
                        return pose.Frames!=null?pose:new PanelPose(new[]{palette["Glyph8"]});
                    }
                    void Capture(int w,int h,bool bottom=false)
                    {
                        string name=frame.name+(bottom?"-Scroll":"")+(w==1600?"":"-"+w+"x"+h);
                        Render(canvas,w,h,"SpiritWarehouseLive/"+name,()=>{
                            canvas.scaleFactor=Mathf.Min(w/1904f,h/1036f);
                            Canvas.ForceUpdateCanvases();
                            string clicked=null;
                            surface.Bind(frame.parts,id=>palette[id],key=>demo.LocalIcon(key)??throw new InvalidDataException(key),
                                PoseOf,(_,key)=>clicked=key,change:(key,value)=>clicked=key+"/"+value);
                            if(frame.name=="WishResults")
                            {
                                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                                typeof(PanelSurface).GetField("startTime",flags).SetValue(surface,Time.unscaledTime-2f);
                                typeof(PanelSurface).GetMethod("TickEffects",flags).Invoke(surface,null);
                            }
                            if(bottom)surface.ScrollPage(2);
                            Canvas.ForceUpdateCanvases();
                            foreach(var t in view.GetComponentsInChildren<TMP_Text>(true))
                            {
                                var child=t.transform.Find("LocalFont");
                                if(!child)throw new InvalidDataException(name+" missing caption "+t.name);
                                var label=child.GetComponent<Text>();label.text=t.text;label.color=t.color;
                                if(t.GetComponentInParent<TMP_InputField>(true) is {} field)
                                {
                                    label.resizeTextForBestFit=false;label.fontSize=Mathf.RoundToInt(t.fontSize);
                                    label.alignment=TextAnchor.MiddleLeft;label.horizontalOverflow=HorizontalWrapMode.Overflow;
                                    label.text=field.textComponent==t?field.text:field.text.Length==0?t.text:"";
                                }
                            }
                            foreach(var area in view.GetComponentsInChildren<ScrollRect>())
                            {
                                if(!area.viewport.GetComponent<RectMask2D>()||area.content.rect.width>area.viewport.rect.width+1)
                                    throw new InvalidDataException("Viewport overflow "+name+" "+area.name);
                                var bar=area.verticalScrollbar;
                                if(bar&&area.content.rect.height>area.viewport.rect.height+2&&
                                    (!bar.gameObject.activeSelf||Math.Abs(bar.value-area.verticalNormalizedPosition)>.01f||
                                     Math.Abs(bar.size-area.viewport.rect.height/area.content.rect.height)>.01f))
                                    throw new InvalidDataException("Stale scroll handle "+name+" "+area.name);
                            }
                            if(frame.name=="Search")
                            {
                                var field=view.transform.Find("Collection/Search").GetComponent<TMP_InputField>();
                                var clear=field.transform.Find("Clear").GetComponent<Button>();
                                if(!clear||!clear.IsInteractable()||!clear.targetGraphic.raycastTarget)throw new InvalidDataException("Clear search binding");
                                clear.onClick.Invoke();
                                if(clicked!="ClearSearch")throw new InvalidDataException("Clear search did not fire");
                            }
                            if(frame.name=="Filters"&&view.transform.Find("Title/Close").GetComponent<Button>().IsInteractable())
                                throw new InvalidDataException("Sheet did not block parent controls");
                        });
                    }
                    Capture(1600,900);
                    if(frame.name is "Vault" or "Equipment" or "Wishes")Capture(1600,900,true);
                    if(frame.name is "Growth" or "Collection" or "Equipment")Capture(1262,704);
                    if(frame.name=="Formation")Capture(2520,1080);
                    if(frame.name=="Collection")CheckPortraitSlots(surface,"Collection/Item0/Portrait");
                    if(frame.name=="Vault")Capture(1024,768);
                }
                Debug.Log("[LibraryGUI] SpiritWarehouse released bundle and "+frames.Length+" runtime view states passed.");
            }
            finally{if(view)Object.DestroyImmediate(view);pack.Unload(true);}
        }
    }
}
