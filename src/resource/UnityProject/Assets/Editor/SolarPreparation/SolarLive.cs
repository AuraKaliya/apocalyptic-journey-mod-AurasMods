using System;
using System.IO;
using System.Linq;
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
        static void CaptureSolarPanel(Canvas canvas,SolarPreparationPreview demo)
        {
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SolarPreparationLive"));
            var frames=JsonUtility.FromJson<BagFrames>(File.ReadAllText(Path.Combine(folder,"views.json"))).frames;
            var bundle=AssetBundle.LoadFromMemory(File.ReadAllBytes(SolarPackage));
            if(!bundle||frames.Length<8)throw new InvalidDataException("Missing opening frames or bundle");
            GameObject view=null;
            try
            {
                demo.window.gameObject.SetActive(false);
                var palette=bundle.LoadAssetWithSubAssets<Sprite>(SolarPalette).ToDictionary(s=>s.name);
                var master=bundle.LoadAsset<GameObject>(SolarMaster);
                PanelSurface.ValidatePrefab(master);
                view=Object.Instantiate(master,canvas.transform,false);
                var labels=demo.LocalLabels(view.transform);
                var surface=view.AddComponent<PanelSurface>();
                surface.Initialize(null,_=>{},null,true,message=>throw new InvalidDataException(message));
                Sprite Resource(string key)
                {
                    var picture=demo.ReferenceArt(key);
                    if(!picture)throw new InvalidDataException("Missing artwork for "+key);
                    return picture;
                }
                foreach(var frame in frames)
                {
                    if(frame.prefab!=SolarMaster)throw new InvalidDataException(frame.prefab);
                    string clicked=null;
                    void Capture(int width,int height)
                    {
                        var name=frame.name+(width==1600?"":"-"+width+"x"+height);
                        Render(canvas,width,height,"SolarPreparationLive/"+name,()=>{
                            canvas.scaleFactor=Mathf.Min(width/1920f,height/1080f);
                            Canvas.ForceUpdateCanvases();
                            surface.Bind(frame.parts,key=>palette[key],Resource,key=>new PanelPose(new[]{Resource(key=="Dialogue"?key:"Portrait")}),
                                (_,key)=>clicked=key,change:(key,value)=>clicked=key);
                            foreach(var pair in labels)
                            {
                                var t=pair.Key.GetComponent<TMP_Text>();
                                var label=pair.Value;
                                label.alignByGeometry=true;label.text=t.text;label.color=t.color;
                                if(t.name=="Description")label.lineSpacing=.92f;
                                if(t.GetComponentInParent<TMP_InputField>(true) is {} field)
                                {
                                    label.resizeTextForBestFit=false;label.fontSize=21;
                                    label.alignment=TextAnchor.MiddleLeft;
                                    label.text=field.textComponent==t?field.text:field.text.Length==0?t.text:"";
                                }
                            }
                            Canvas.ForceUpdateCanvases();
                        });
                    }
                    Capture(1600,900);
                    if(frame.name is "Deck" or "PackPicker" or "Blessings")Capture(1280,720);
                    var root=view.transform;
                    bool Enabled(string slot)=>root.Find(slot).gameObject.activeInHierarchy&&root.Find(slot).GetComponent<Button>().IsInteractable();
                    if(frame.name=="Deck")
                    {
                        var tile=root.Find("Deck/Card0").gameObject;
                        var e=new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Right};
                        ExecuteEvents.Execute(tile,e,ExecuteEvents.pointerDownHandler);
                        ExecuteEvents.Execute(tile,e,ExecuteEvents.pointerUpHandler);
                        ExecuteEvents.Execute(tile,e,ExecuteEvents.pointerClickHandler);
                        if(clicked!="Info/Deck/Card0"||!Enabled("Footer/Next"))throw new InvalidDataException("Secondary card binding");
                    }
                    if(frame.name is "CardDetails" or "PackPicker"&&Enabled("Header/Close"))throw new InvalidDataException("Modal leaked");
                    if(frame.name is "Waiting" or "Recovery"&&(Enabled("Header/Step0")||Enabled("Review/Deck/Edit")||Enabled("Footer/Next")!=(frame.name=="Recovery")))
                        throw new InvalidDataException("Submission not frozen");
                }
                Debug.Log("[LibraryGUI] Solar panel rebound from Terrias.Runtime and bundle");
            }
            finally
            {
                if(view)Object.DestroyImmediate(view);
                bundle.Unload(true);
            }
        }
    }
}
