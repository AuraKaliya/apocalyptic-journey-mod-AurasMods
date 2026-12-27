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
                var art=bundle.LoadAssetWithSubAssets<Sprite>("Assets/RecordsPalette.asset").ToDictionary(s=>s.name);
                PanelSurface surface=null;
                void Mount()
                {
                    view=Object.Instantiate(prefab,canvas.transform,false);
                    demo.LocalLabels(view.transform,new Dictionary<Transform,Text>(),font);
                    surface=view.AddComponent<PanelSurface>();
                    surface.Initialize(null,b=>{},bundle.LoadAsset<TextAsset>("Assets/RecordsPalette.bytes"),fitWindow:true);
                }
                Mount();
                foreach(var frame in frames)
                {
                    const string list="Journal/Dpt/Solo/Battles";
                    if(frame.name=="SoloLast")
                    {
                        var scroll=view.transform.Find(list).GetComponent<ScrollRect>();
                        scroll.OnScroll(new PointerEventData(EventSystem.current){scrollDelta=Vector2.down*12});
                        if(scroll.verticalNormalizedPosition>.01f)throw new InvalidDataException("Wheel cannot reach last battle");
                    }
                    if(frame.name=="SoloReturn")
                    {
                        // The selected fifth row would initially open at the bottom. Restore a different offset.
                        view.transform.Find(list).GetComponent<ScrollRect>().verticalNormalizedPosition=.5f;
                        surface.RememberViewports();
                        var positions=surface.ViewportOffsets;
                        Object.DestroyImmediate(view);Mount();
                        surface.ViewportOffsets=positions;
                    }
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
                        canvas.scaleFactor=canvas.worldCamera&&canvas.worldCamera.targetTexture?
                            canvas.worldCamera.targetTexture.height/900f:1366f/1600;
                        Canvas.ForceUpdateCanvases();
                        foreach(var tag in frame.parts.Where(p=>p.Type==PanelSheet.Kind.Tag))
                            view.transform.Find(tag.Value).GetComponent<TMP_Text>().isOrthographic=false;
                        Bind();
                        foreach(var text in view.GetComponentsInChildren<TMP_Text>(true))
                        {
                            var local=text.transform.Find("PreviewText").GetComponent<Text>();
                            local.text=text.text;local.color=text.color;
                        }
                        Canvas.ForceUpdateCanvases();
                        CheckPanelTags(view,frame.parts);
                        if(view.transform.Find("Dialog").gameObject.activeInHierarchy)
                        {
                            var panel=(RectTransform)view.transform.Find("Dialog/Panel");
                            var rim=(RectTransform)panel.Find("Rim");
                            if((panel.rect.size-rim.rect.size).sqrMagnitude>1||Mathf.Abs(panel.anchoredPosition.y-panel.rect.height/2+450)>1)
                                throw new InvalidDataException("Dialog background is not centered "+frame.name);
                        }
                        if(frame.name is "SoloThree" or "SoloFive" or "SoloLast" or "SoloReturn")
                        {
                            var scroll=view.transform.Find(list).GetComponent<ScrollRect>();
                            float expected=frame.name=="SoloLast"?0:frame.name=="SoloReturn"?.5f:1;
                            bool fits=frame.name=="SoloThree";
                            // With no scroll range uGUI's normalized getter can return either endpoint.
                            bool aligned=fits?Mathf.Abs(scroll.content.rect.height-scroll.viewport.rect.height)<1&&
                                Mathf.Abs(scroll.content.anchoredPosition.y)<1:Mathf.Abs(scroll.verticalNormalizedPosition-expected)<.01f;
                            if(!scroll.vertical||!scroll.GetComponent<Image>().raycastTarget||
                                !scroll.viewport.GetComponent<RectMask2D>()||scroll.verticalScrollbar.gameObject.activeSelf==fits||!aligned)
                                throw new InvalidDataException($"Wrong {frame.name} list {scroll.content.rect.height}/{scroll.viewport.rect.height}, " +
                                    $"offset {scroll.content.anchoredPosition.y}, scrollbar {scroll.verticalScrollbar.gameObject.activeSelf}");
                            if(!fits)
                            {
                                var centers=Enumerable.Range(0,5).Select(i=>surface.NavigationCenter((RectTransform)scroll.content.Find("Battle"+i)))
                                    .Append(surface.NavigationCenter((RectTransform)view.transform.Find("Journal/Dpt/Solo/Fights"))).ToArray();
                                for(int i=1;i<centers.Length;i++)
                                    if(centers[i].y>=centers[i-1].y)throw new InvalidDataException("Footer interrupted vertical navigation");
                            }
                            var row=(RectTransform)scroll.content.Find("Battle"+(4-Mathf.RoundToInt(2*expected)));
                            var bounds=RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport,row);
                            if(bounds.max.y>scroll.viewport.rect.yMax+1||bounds.min.y<scroll.viewport.rect.yMin-1)
                                throw new InvalidDataException("Battle row clipped "+frame.name);
                            row.GetComponent<Button>().onClick.Invoke();
                            if(keyPressed!=row.name)throw new InvalidDataException("Wrong battle after scrolling");
                        }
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
                    else
                    {
                        Render(canvas,1366,768,"RecordsLive/"+frame.name,Capture);
                        if(frame.name is "SoloThree" or "SoloFive" or "SoloLast" or "SoloReturn" or "TeamLast")
                            Render(canvas,1600,900,"RecordsLive/"+frame.name+"-1600x900",Capture);
                    }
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
        static void CheckPanelTags(GameObject view,PanelSheet.Part[] parts)
        {
            foreach(var part in parts.Where(p=>p.Type==PanelSheet.Kind.Tag))
            {
                var label=view.transform.Find(part.Value).GetComponent<TMP_Text>();
                var tag=(RectTransform)view.transform.Find(part.Path);
                var rect=label.rectTransform;
                var sample=label.GetComponentInChildren<Text>(true);
                float width=Mathf.Min(rect.rect.width,Mathf.Ceil(sample.preferredWidth));
                if(!label.isOrthographic||tag.gameObject.activeSelf!=part.Enabled||
                    part.Enabled&&(tag.anchoredPosition.x<rect.anchoredPosition.x+width+7||
                    tag.anchoredPosition.x+tag.rect.width>part.X+part.Width+1))
                    throw new InvalidDataException("Misplaced tag "+part.Path);
            }
        }
    }
}
