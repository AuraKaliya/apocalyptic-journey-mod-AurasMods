using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Gui.Preview;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string BagPlay="Aura.GUI.SpiritBag.Check";

        [InitializeOnLoadMethod]
        static void ResumeBagChecks()
        {
            if(!Application.isBatchMode)return;
            EditorApplication.playModeStateChanged+=state=>
            {
                if(SessionState.GetInt(BagPlay,0)==0)return;
                if(state==PlayModeStateChange.EnteredPlayMode)EditorApplication.delayCall+=PlayBag;
                if(state!=PlayModeStateChange.EnteredEditMode)return;
                bool ok=SessionState.GetInt(BagPlay,0)==2;
                SessionState.EraseInt(BagPlay);
                if(ok)Debug.Log("[LibraryGUI] SpiritBag PASS - prefab reload, stage depth, buff icons, scroll, pointer and focus");
                EditorApplication.Exit(ok?0:1);
            };
        }
        static void CheckBagStage(RectTransform root)
        {
            var stage=root.Find("Stage");
            var dial=stage.Find("Garden/Background/Dial").GetComponent<Image>();
            if(dial.raycastTarget||dial.depth<0||dial.depth<=dial.transform.parent.GetComponent<Image>().depth)
                throw new InvalidOperationException("Invalid garden decoration layer");
            foreach(var foreground in new[]{"Portrait","Element","Name","Info","Equipment"})
                foreach(var graphic in stage.Find(foreground).GetComponentsInChildren<Graphic>())
                    if(graphic.isActiveAndEnabled&&graphic.depth<=dial.depth)
                        throw new InvalidOperationException("Background covers "+foreground+"/"+graphic.name);
            Rect BoxOf(Transform r)
            {
                var rect=((RectTransform)r).rect;
                return new Rect(r.TransformPoint(rect.min),r.TransformVector(rect.size));
            }
            for(int i=0;i<5;i++)
            {
                var tile=root.Find("Team/Slot"+i);
                var portrait=BoxOf(tile.Find("Portrait"));
                if(portrait.Overlaps(BoxOf(tile.Find("Element")))||portrait.Overlaps(BoxOf(tile.Find("Badge")))||
                    portrait.Overlaps(BoxOf(tile.Find("Name"))))
                    throw new InvalidOperationException("Roster art overlaps controls on "+tile.name);
                if(!stage.Find("Equipment").gameObject.activeInHierarchy)continue;
                var socket=stage.Find("Equipment/Slot"+i);
                var selection=BoxOf(socket.Find("Selected"));
                var tag=BoxOf(socket.Find("Tag"));
                var actor=BoxOf(stage.Find("Portrait"));
                if(selection.Overlaps(tag)||actor.Overlaps(selection)||actor.Overlaps(tag)||tag.Overlaps(BoxOf(stage.Find("Name"))))
                    throw new InvalidOperationException("Equipment overlaps stage art or text on "+socket.name);
            }
        }
        static async void PlayBag()
        {
            try
            {
                var demo=Object.FindFirstObjectByType<SpiritBagPreview>();
                var system=EventSystem.current;
                var camera=new GameObject("Preview pointer camera").AddComponent<Camera>();
                camera.orthographic=true;camera.orthographicSize=Screen.height*.5f;
                camera.transform.position=Vector3.back*100;
                var canvas=demo.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=100;
                demo.Draw(SpiritBagPreview.View.Attributes);
                var root=demo.window;
                void Point(string path,bool wheel=false,string handler=null)
                {
                    Canvas.ForceUpdateCanvases();camera.Render();
                    CheckBagStage(root);
                    var target=(RectTransform)root.Find(path);
                    var point=RectTransformUtility.WorldToScreenPoint(camera,target.TransformPoint(target.rect.center));
                    var e=new PointerEventData(system){position=point,button=PointerEventData.InputButton.Left};
                    var hits=new List<RaycastResult>();
                    system.RaycastAll(e,hits);
                    var hit=hits.FirstOrDefault().gameObject;
                    if(!hit)throw new InvalidOperationException("No hit at "+path+" "+point);
                    if(wheel)
                    {
                        e.scrollDelta=new Vector2(0,-2);
                        var old=demo.scroll.content.anchoredPosition.y;
                        ExecuteEvents.ExecuteHierarchy(hit,e,ExecuteEvents.scrollHandler);
                        if(demo.scroll.content.anchoredPosition.y<=old)throw new InvalidOperationException("Wheel ignored at "+path);
                        return;
                    }
                    var button=ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
                    if(button!=root.Find(handler??path).gameObject)throw new InvalidOperationException(path+" intercepted by "+hit.name);
                    ExecuteEvents.Execute(button,e,ExecuteEvents.pointerDownHandler);
                    ExecuteEvents.Execute(button,e,ExecuteEvents.pointerUpHandler);
                    ExecuteEvents.Execute(button,e,ExecuteEvents.pointerClickHandler);
                }
                string Read(string path)=>root.Find(path).GetComponentInChildren<Text>().text;
                Point("Pages/Attributes/Scroll/Viewport",true);
                Point("Pages/Attributes/Header/Stat1");
                Point("Pages/Attributes/Actions/Back");
                if(demo.scroll.content.anchoredPosition.y<1)throw new InvalidOperationException("Scroll not restored");
                Point("Pages/Tab1");
                const string abilities="Pages/Abilities/Scroll/Viewport/Content/";
                const string compare="Pages/Comparison/";
                Point(abilities+"Intent0");Point(compare+"Scroll/Viewport/Content/Candidate0");Point(compare+"Actions/Back");
                if(system.currentSelectedGameObject!=root.Find(abilities+"Intent0").gameObject)throw new InvalidOperationException("Ability focus lost");
                Point("Team/Slot1");Point(abilities+"Intent2");Point(compare+"Scroll/Viewport/Content/Candidate0");
                Point(compare+"Actions/Apply");
                if(Read(abilities+"Intent2/Name")!="试探突击"||Read("Pages/Abilities/Header/Element/Name")!="雷元素")
                    throw new InvalidOperationException("Empty slot or innate element changed unexpectedly");
                Point(abilities+"Intent2");
                if(root.Find(compare+"Actions/Apply").gameObject.activeInHierarchy||Read("Footer/Hint")!="已学意图均已装配")
                    throw new InvalidOperationException("No unused learned intents, expected read-only details");
                Point(compare+"Actions/Back");
                const string gear="Pages/Equipment/Scroll/Viewport/Content/";
                Point("Pages/Tab2");Point(gear+"Next");
                if(Read(gear+"Page/Text")!="2 / 2")throw new InvalidOperationException("Gear page did not advance");
                Point(gear+"Previous");
                if(Read(gear+"Page/Text")!="1 / 2")throw new InvalidOperationException("Gear page did not return");
                var actor=root.Find("Stage/Portrait").GetComponent<Image>();
                foreach(int tab in new[]{0,1,2})
                {
                    Point("Pages/Tab"+tab);
                    var first=actor.sprite;
                    double deadline=EditorApplication.timeSinceStartup+2;
                    do
                    {
                        await Awaitable.NextFrameAsync();
                        Canvas.ForceUpdateCanvases();camera.Render();CheckBagStage(root);
                        if(!actor.sprite||actor.sprite.rect!=first.rect||EditorApplication.timeSinceStartup>deadline)
                            throw new InvalidOperationException("Cat idle frame missing, shifted or stalled on tab "+tab);
                    } while(actor.sprite==first);
                }
                foreach(int member in new[]{2,3,4,0})Point("Team/Slot"+member);
                Point("Stage/Equipment/Slot1/Tag",handler:"Stage/Equipment/Slot1");Point("Stage/Equipment/Slot0");
                Point(gear+"Item5");Point("Pages/Equipment/Actions/Jump");Point("Pages/Equipment/Actions/Back");
                if(system.currentSelectedGameObject!=root.Find(gear+"Item5").gameObject||demo.scroll.content.anchoredPosition.y>1)
                    throw new InvalidOperationException("Gear focus lost");
                Point(gear+"Item5");Point("Pages/Equipment/Actions/Apply");
                Point("Pages/Tab0");
                if(Read("Pages/Attributes/Header/Stat0/Value")!="59")throw new InvalidOperationException("Equipment preview not committed");
                Point("Title/Close");
                if(root.gameObject.activeSelf)throw new InvalidOperationException("Close failed");
                CheckBagInput(canvas,demo);
                SessionState.SetInt(BagPlay,2);
            }
            catch(Exception ex){Debug.LogException(ex);}
            finally{EditorApplication.ExitPlaymode();}
        }
    }
}
