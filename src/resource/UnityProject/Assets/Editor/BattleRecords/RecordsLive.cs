using System;
using System.Collections.Generic;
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
        [Serializable] sealed class RecordsBindings {public RecordsFrame[] frames;}
        [Serializable] sealed class RecordsFrame {public string name;public PanelSheet.Part[] parts;public RecordPose[] poses;}
        [Serializable] sealed class RecordPose {public string key,subject,use;}

        // Read real module slot bindings from the offline records check. Substitute only the host font and borrowed art.
        static void CheckRecordsPackage(Canvas canvas,BattleRecordsPreview demo)
        {
            var path=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/RecordsLive/views.json"));
            var frames=JsonUtility.FromJson<RecordsBindings>(File.ReadAllText(path)).frames;
            if(!frames.Any(f=>f.name=="Review")||!frames.Any(f=>f.name=="Dpt"))throw new InvalidDataException(path);
            var file=Path.GetFullPath(Path.Combine(Application.dataPath,"../../AuraTools/GUI/Bundles/battlerecords.bundle"));
            var bundle=AssetBundle.LoadFromMemory(File.ReadAllBytes(file));
            var font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","Segoe UI Symbol","SimHei","Arial"},36);
            GameObject view=null;
            try
            {
                demo.window.gameObject.SetActive(false);
                var prefab=bundle.LoadAsset<GameObject>(Records.Dir+"BattleRecords.prefab");
                PanelSurface.ValidatePrefab(prefab);
                view=Object.Instantiate(prefab,canvas.transform,false);
                var art=bundle.LoadAssetWithSubAssets<Sprite>("Assets/RecordsPalette.asset").ToDictionary(s=>s.name);
                demo.LocalLabels(view.transform,new Dictionary<Transform,Text>(),font);
                var surface=view.AddComponent<PanelSurface>();
                surface.Initialize(null,b=>{},bundle.LoadAsset<TextAsset>("Assets/RecordsPalette.bytes"),fitWindow:true);
                foreach(var frame in frames)
                {
                    var subjects=frame.poses.ToDictionary(p=>p.key);
                    Sprite[] Portrait(string key)
                    {
                        var p=subjects[key];
                        string name=p.subject=="different"?"阿黛拉":"阿米莉娅";
                        string source=p.use=="SpiritAvatar"?"AnimationLib/红心女仆/Idle/红心女仆1":
                            (p.use=="Avatar"?"Images/Avatar/":"Images/CareerImage/")+name;
                        var sprite=demo.Asset(source)??throw new InvalidDataException(source);
                        sprite.name=Path.GetFileName(source);
                        return new[]{sprite};
                    }
                    bool playing=frame.name is "Replay" or "Review";
                    string keyPressed="";
                    int sought=-1;
                    void Bind()=>surface.Bind(frame.parts,id=>art[id],demo.Asset,key=>new PanelPose(Portrait(key)),
                        (_,id)=>keyPressed=id,(_,n)=>sought=n,playing?"active":"");
                    void Capture()
                    {
                        canvas.scaleFactor=1366f/1600;
                        Canvas.ForceUpdateCanvases();
                        Bind();
                        foreach(var text in view.GetComponentsInChildren<TMP_Text>(true))
                        {
                            var local=text.transform.Find("PreviewText").GetComponent<Text>();
                            local.text=text.text;local.color=text.color;
                        }
                        Canvas.ForceUpdateCanvases();
                        foreach(var slot in frame.parts.Where(p=>p.Type==PanelSheet.Kind.Button))
                        {
                            var button=view.transform.Find(slot.Path).GetComponent<Button>();
                            if(!button.interactable)throw new InvalidDataException("Unbound "+slot.Path);
                        }
                        if(frame.name=="Review")
                        {
                            var control=view.transform.Find("Replay/Review/Move0").GetComponent<Button>();
                            control.onClick.Invoke();
                            if(keyPressed!="Move0")throw new InvalidDataException("Missing replay action");
                        }
                        if(frame.name=="Replay")
                        {
                            var rail=view.transform.Find("Replay/Playback/Time").GetComponent<Slider>();
                            var data=new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left};
                            ExecuteEvents.Execute(rail.gameObject,data,ExecuteEvents.pointerDownHandler);
                            rail.normalizedValue=.42f;
                            Bind();
                            ExecuteEvents.Execute(rail.gameObject,data,ExecuteEvents.pointerUpHandler);
                            if(sought!=4200)throw new InvalidDataException("Playback progress overwrote a drag "+sought);
                        }
                    }
                    if(playing)Capture();
                    else Render(canvas,1366,768,"RecordsLive/"+frame.name,Capture);
                }
                Debug.Log("[LibraryGUI] Verified released records panel bindings "+frames.Length);
            }
            finally
            {
                if(view)Object.DestroyImmediate(view);
                Object.DestroyImmediate(font);
                bundle.Unload(true);
            }
        }
    }
}
