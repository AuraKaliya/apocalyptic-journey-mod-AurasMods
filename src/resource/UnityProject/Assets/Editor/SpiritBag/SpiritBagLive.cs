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
        [Serializable] sealed class BagFrames {public BoundBag[] frames=Array.Empty<BoundBag>();}
        [Serializable] sealed class BoundBag
        {
            public string name="";
            public string prefab="";
            public PanelSheet.Part[] parts=Array.Empty<PanelSheet.Part>();
            public Pose[] poses=Array.Empty<Pose>();
        }
        [Serializable] sealed class Pose {public string key="",subject="";public bool animated=false;}
        // Pointer ownership requires the running EventSystem. Edit-mode captures exercise the same released template separately.
        static void CheckBagInput(Canvas canvas,SpiritBagPreview demo)
        {
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SpiritBagLive"));
            var views=JsonUtility.FromJson<BagFrames>(File.ReadAllText(Path.Combine(folder,"views.json"))).frames;
            var frame=views.Single(v=>v.name=="Equipment");
            var bundle=AssetBundle.LoadFromMemory(File.ReadAllBytes(BagPackage));
            GameObject instance=null;
            try
            {
                instance=Object.Instantiate(bundle.LoadAsset<GameObject>(BagMaster),canvas.transform,false);
                var palette=bundle.LoadAssetWithSubAssets<Sprite>(BagPalette).ToDictionary(s=>s.name);
                var surface=instance.AddComponent<PanelSurface>();
                foreach(var t in instance.GetComponentsInChildren<TMP_Text>(true))t.enabled=false;
                surface.Initialize(null,_=>{},bundle.LoadAsset<TextAsset>(BagBounds));
                var poses=frame.poses.ToDictionary(p=>p.key);
                string clicked=null;
                void Bind()=>surface.Bind(frame.parts,id=>palette[id],demo.LocalIcon,key=>demo.LocalPose(poses[key].subject,poses[key].animated),(_,key)=>clicked=key);
                Bind();
                var slot=instance.transform.Find("Stage/Equipment/Slot1");
                EventSystem.current.SetSelectedGameObject(slot.gameObject);
                Bind();
                if(EventSystem.current.currentSelectedGameObject!=slot.gameObject)throw new InvalidDataException("Focus lost after rebind.");
                var data=new PointerEventData(EventSystem.current);
                ExecuteEvents.Execute(slot.gameObject,data,ExecuteEvents.pointerDownHandler);
                Bind();clicked=null;
                ExecuteEvents.Execute(slot.gameObject,data,ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(slot.gameObject,data,ExecuteEvents.pointerClickHandler);
                if(clicked!=null)throw new InvalidDataException("A stale press activated a new binding.");
                ExecuteEvents.Execute(slot.gameObject,data,ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(slot.gameObject,data,ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(slot.gameObject,data,ExecuteEvents.pointerClickHandler);
                if(clicked!="Gear1")throw new InvalidDataException("Current binding did not receive its command.");
            }
            finally{if(instance)Object.DestroyImmediate(instance);bundle.Unload(true);}
        }
        static void CheckBagBindings(Canvas canvas,SpiritBagPreview demo)
        {
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SpiritBagLive"));
            var file=Path.Combine(folder,"views.json");
            var views=JsonUtility.FromJson<BagFrames>(File.ReadAllText(file)).frames;
            if(!views.Any(v=>v.name=="CatAbilities")||!views.Any(v=>v.name=="Compare"))throw new InvalidDataException(file);
            var package=File.ReadAllBytes(BagPackage);
            CheckBagPackage(package);
            var bundle=AssetBundle.LoadFromMemory(package);
            GameObject instance=null;
            try
            {
                demo.window.gameObject.SetActive(false);
                instance=Object.Instantiate(bundle.LoadAsset<GameObject>(BagMaster),canvas.transform,false);
                var palette=bundle.LoadAssetWithSubAssets<Sprite>(BagPalette).ToDictionary(s=>s.name);
                demo.LocalLabels(instance.transform);
                var surface=instance.AddComponent<PanelSurface>();
                surface.Initialize(null,_=>{},bundle.LoadAsset<TextAsset>(BagBounds));
                string clicked=null;
                foreach(var frame in views)
                {
                    var poses=frame.poses.ToDictionary(p=>p.key);
                    Sprite Icon(string key)=>demo.LocalIcon(key)??throw new InvalidDataException(key);
                    void Bind()=>surface.Bind(frame.parts,id=>palette[id],Icon,key=>demo.LocalPose(poses[key].subject,poses[key].animated),(_,key)=>clicked=key);
                    void Capture(int w,int h,bool below=false)
                    {
                        string name=frame.name+(below?"-Scroll":"")+(w==1600?"":"-"+w+"x"+h);
                        Render(canvas,w,h,"SpiritBagLive/"+name,()=>{
                            canvas.scaleFactor=Mathf.Min(w/1832f,h/1010f);
                            Canvas.ForceUpdateCanvases();
                            Bind();
                            if(below)surface.ScrollPage(2);
                            Canvas.ForceUpdateCanvases();
                            foreach(var t in instance.GetComponentsInChildren<TMP_Text>(true))
                            {
                                var child=t.transform.Find("LocalFont");
                                if(!child)throw new InvalidDataException("Missing editor caption "+t.name);
                                var label=child.GetComponent<Text>();label.text=t.text;label.color=t.color;
                            }
                            var scroll=instance.GetComponentsInChildren<ScrollRect>();
                            if(scroll.Length!=(frame.name=="Empty"?0:1)||
                               scroll.Any(s=>!s.viewport.GetComponent<RectMask2D>()||Math.Abs(s.viewport.rect.height-436)>1))
                                throw new InvalidDataException("Invalid active viewport "+name);
                            foreach(var area in scroll)
                            {
                                float height=area.content.rect.height;
                                bool overflow=height>area.viewport.rect.height+2;
                                var bar=area.verticalScrollbar;
                                var jump=area.transform.parent.Find("Actions/Jump");
                                if(jump.gameObject.activeSelf!=overflow||bar.gameObject.activeSelf!=overflow||
                                   overflow&&(Math.Abs(bar.value-area.verticalNormalizedPosition)>.01f||
                                    Math.Abs(bar.size-area.viewport.rect.height/height)>.01f||
                                    below&&(bar.value>.01f||!jump.Find("Text").GetComponent<TMP_Text>().text.Contains("返回顶部"))))
                                    throw new InvalidDataException("Scroll and jump state out of sync "+name);
                            }
                            if(frame.name=="CatAbilities")
                            {
                                var el=instance.transform.Find("Pages/Abilities/Header/Element");
                                if(el.GetComponentInChildren<Selectable>(true)||el.GetComponentsInChildren<Graphic>(true).Any(g=>g.raycastTarget)||
                                    el.Find("Icon").GetComponent<Image>().sprite.name!="electro")throw new InvalidDataException("Element binding changed");
                            }
                            var close=instance.transform.Find("Title/Close").GetComponent<Button>();
                            clicked=null;close.onClick.Invoke();
                            if(clicked!="Close")throw new InvalidDataException("Missing bound close");
                        });
                    }
                    Capture(1600,900);
                    if(frame.name is "CatAbilities" or "Compare" or "Equipment" or "Attributes")Capture(1262,704);
                    if(frame.name=="CatAbilities")Capture(2520,1080);
                    if(frame.name=="Attributes")CheckPortraitSlots(surface,"Team/Slot0/Portrait");
                    if(frame.name is "Compare" or "Sources" or "Intent" or "Equipment" or "Passive")Capture(1600,900,true);
                }
                Debug.Log("[LibraryGUI] SpiritBag released bundle and "+views.Length+" real view states passed.");
            }
            finally{if(instance)Object.DestroyImmediate(instance);bundle.Unload(true);}
        }
    }
}
