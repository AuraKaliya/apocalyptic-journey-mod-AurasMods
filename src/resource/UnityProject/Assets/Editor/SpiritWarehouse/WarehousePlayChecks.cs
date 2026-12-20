using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine.Video;
using Aura.Gui.Preview;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;
using View=Aura.Gui.Preview.SpiritWarehousePreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string WarehousePlay="Aura.GUI.SpiritWarehouse.Check";
        [InitializeOnLoadMethod]
        static void ResumeWarehouseChecks()
        {
            if(!Application.isBatchMode)return;
            EditorApplication.playModeStateChanged+=state=>{
                if(SessionState.GetInt(WarehousePlay,0)==0)return;
                if(state==PlayModeStateChange.EnteredPlayMode)EditorApplication.delayCall+=TestWarehousePlay;
                if(state!=PlayModeStateChange.EnteredEditMode)return;
                bool ok=SessionState.GetInt(WarehousePlay,0)==2;
                SessionState.EraseInt(WarehousePlay);
                if(ok)Debug.Log("[LibraryGUI] SpiritWarehouse PASS - reload, clipping, pointer, member identity, formation, gear, video, reveal and confirmation");
                EditorApplication.Exit(ok?0:1);
            };
        }
        static async void TestWarehousePlay()
        {
            int previousRate=Time.captureFramerate;
            try
            {
                var demo=Object.FindFirstObjectByType<SpiritWarehousePreview>();
                var camera=new GameObject("Warehouse pointer camera").AddComponent<Camera>();
                camera.orthographic=true;camera.orthographicSize=Screen.height*.5f;camera.transform.position=Vector3.back*100;
                var canvas=demo.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=100;
                demo.Draw(View.Collection);
                var root=demo.window;
                string Read(string path)=>root.Find(path).GetComponentInChildren<Text>().text;
                void Require(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
                void Point(string path,bool wheel=false,Transform scope=null)
                {
                    Canvas.ForceUpdateCanvases();camera.Render();
                    var target=(RectTransform)(scope?scope:root).Find(path);
                    Require(target&&target.gameObject.activeInHierarchy,"Inactive "+path);
                    var p=RectTransformUtility.WorldToScreenPoint(camera,target.TransformPoint(target.rect.center));
                    var e=new PointerEventData(EventSystem.current){position=p,button=PointerEventData.InputButton.Left};
                    var hits=new List<RaycastResult>();EventSystem.current.RaycastAll(e,hits);
                    var hit=hits.FirstOrDefault().gameObject;
                    Require(hit,"No hit at "+path+" "+p);
                    if(wheel)
                    {
                        var before=demo.scroll.content.anchoredPosition.y;
                        e.scrollDelta=new Vector2(0,-2);ExecuteEvents.ExecuteHierarchy(hit,e,ExecuteEvents.scrollHandler);
                        Require(demo.scroll.content.anchoredPosition.y>before,"Wheel ignored at "+path);return;
                    }
                    var b=ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
                    Require(b==target.gameObject,path+" intercepted by "+hit.name);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerDownHandler);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerUpHandler);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerClickHandler);
                }
                Point("Collection/Item2");Require(Read("Stage/Name")=="使魔猫猫","Wrong member");
                Point("Pages/Tab1");Require(Read("Pages/Abilities/Header/Element/Name")=="雷元素","Wrong element");
                Point("Collection/Squad/Slot0");Point("Pages/Tab2");Point("Stage/Equipment/Slot1");Point("Stage/Equipment/Slot0");
                Point("Pages/Equipment/Scroll/Viewport",true);
                Point("Title/Section1");
                var growth=root.Find("Training/Growth");
                var body=demo.scroll.content;
                Require(!body.Find("Basic")&&!body.Find("Gifts")&&!growth.Find("Actions/Left")&&
                    body.GetComponentsInChildren<Button>(true).Length==0,"Obsolete growth controls are still present");
                Require(Read("Training/Growth/Scroll/Viewport/Content/Lessons/Note")=="3 / 5"&&
                    !demo.scroll.verticalScrollbar.gameObject.activeSelf,"Growth overview should fit without paging");
                for(int i=0;i<5;i++)
                {
                    var item=(RectTransform)body.Find("Lesson"+i);
                    var bounds=RectTransformUtility.CalculateRelativeRectTransformBounds(demo.scroll.viewport,item);
                    Require(bounds.min.y>=demo.scroll.viewport.rect.yMin-1&&bounds.max.y<=demo.scroll.viewport.rect.yMax+1,
                        "Unlock row clipped at "+i);
                }
                Point("Training/Growth/Progress/More");Point("Training/Allocation/Scroll/Viewport/Content/Origin0/Plus");
                Require(Read("Training/Allocation/Budget/Balance")=="1 / 6","Point budget");
                Point("Training/Tab0");Point("Training/Growth/Actions/Right");
                Point("Training/Ascension/Scroll/Viewport/Content/Item0");
                Point("Training/Ascension/Actions/Right");
                Require(!root.Find("Collection/Item0").GetComponent<Button>().IsInteractable(),"Confirmation is not modal");
                Point("Sheet/Pane/Button0");
                Require(Read("Collection/Index/Count")=="28 只","Cancel consumed a donor");
                Point("Title/Section3");Point("Collection/Item4");Point("Formation/Seat1");Point("Formation/Actions/Right");
                Require(Read("Formation/Seat1/Name")=="活性晶簇","Wrong party member");
                Point("Title/Section2");Point("Inventory/Shelf/Item1");
                // Exercise a previously owned fixed-stat piece without introducing a claim action.
                var examples=demo.examples;
                var feather=examples.text.Split('\n').Single(line=>line.Contains("\"id\":46,"));
                var fixedFeather=feather.Replace("\"rolls\":[1,3]","\"fixedStat\":true,\"rolls\":[9,2]");
                var withFixedPiece=new TextAsset(examples.text.Replace(feather,fixedFeather));
                try{demo.examples=withFixedPiece;demo.Draw(View.Vault);}
                finally{demo.examples=examples;Object.DestroyImmediate(withFixedPiece);}
                root.Find("Inventory/Shelf/Search").GetComponent<InputField>().text="昭武翎羽";
                Point("Inventory/Shelf/Item0");
                const string primary="Inventory/Info/Scroll/Viewport/Content/Primary/";
                Require(Read(primary+"Name")=="攻击"&&Read(primary+"Amount")=="+2","Incorrect fixed stat");
                Point("Inventory/Info/Actions/Enhance");Point("Sheet/Pane/Button3");
                Require(Read(primary+"Name")=="攻击"&&Read(primary+"Amount")=="+4","Incorrect upgraded fixed stat");
                Point("Inventory/Relic/Equip");Point("Sheet/Pane/Area/Scroll/Viewport/Content/Option0");
                Point("Sheet/Pane/Button3");Point("Inventory/Relic/Owner");
                Require(Read("Pages/Equipment/Scroll/Viewport/Content/Rolls/Group0/Roll0/Key")=="仅固定属性","Fixed equipment gained a substat");
                demo.Draw(View.Empty);Point("Title/Section2");
                Require(!root.Find("Inventory/Relic/Unequip").GetComponent<Button>().IsInteractable(),"Ghost owner");
                demo.Draw(View.Vault);
                void CheckInventory(int count,int balance)
                {
                    Require(Read("Inventory/Shelf/Index/Count")==count+" 件"&&Read("Inventory/Info/Balances/Counter2")=="真理  "+balance,
                        "Unexpected inventory or truth after wish");
                }
                void Review(){Point("Inventory/Shelf/Action0");Point("Sheet/Pane/Button3");}
                Review();Point("Sheet/Pane/Button0");CheckInventory(64,640);
                Review();Point("Sheet/Pane/Button3");
                var overlay=demo.transform.Find("WishPresentation");
                Require(overlay&&overlay.gameObject.activeSelf&&!root.gameObject.activeSelf,"Wish did not take focus");
                Point("Opening/Skip",scope:overlay);
                Require(overlay.Find("Results").gameObject.activeSelf,"Skip did not reveal results");
                Point("Results/Return",scope:overlay);
                Require(overlay.gameObject.activeSelf,"Double click dismissed results during the flash");
                double guard=EditorApplication.timeSinceStartup+4;
                while(!overlay.Find("Results/Return").GetComponent<Button>().interactable&&EditorApplication.timeSinceStartup<guard)
                    await Task.Yield();
                Point("Results/Return",scope:overlay);CheckInventory(74,480);
                await Task.Yield();
                bool export=Environment.GetCommandLineArgs().Contains("-auraWishMotion");
                if(export)Time.captureFramerate=30;
                Review();Point("Sheet/Pane/Button3");
                var movie=overlay.Find("Opening/Film").GetComponent<VideoPlayer>();
                long lastFrame=-1;
                double deadline=EditorApplication.timeSinceStartup+(export?90:18);
                while(overlay.Find("Opening").gameObject.activeSelf&&EditorApplication.timeSinceStartup<deadline)
                {
                    if(movie&&movie.isPrepared&&movie.frame>lastFrame)
                    {
                        lastFrame=movie.frame;
                        if(export)
                        {
                            string file=Path.GetFullPath(Path.Combine(Application.dataPath,"../Library/WarehouseReveal","opening"+lastFrame.ToString("D3")));
                            float scale=canvas.scaleFactor;
                            try{Render(canvas,1600,900,file,()=>canvas.scaleFactor=1600f/1904);}
                            finally{canvas.worldCamera=camera;canvas.scaleFactor=scale;}
                        }
                    }
                    await Task.Yield();
                }
                Require(lastFrame>=120&&overlay.Find("Results").gameObject.activeSelf,"Opening did not play through, frame "+lastFrame);
                var row=overlay.Find("Results/Cards").GetComponentsInChildren<CanvasGroup>();
                Require(row.Length==10&&row[0].alpha<1&&row[9].alpha==0,"Staggered reveal did not start");
                while(row[9].alpha<1&&EditorApplication.timeSinceStartup<deadline+3)await Task.Yield();
                Require(row.All(c=>c.alpha==1&&c.transform.localScale==Vector3.one)&&!overlay.Find("Results/Flash").GetComponent<Image>().enabled,
                    "Unfinished result animation");
                Debug.Log("[LibraryGUI] Wish opening reached frame "+lastFrame+" with ten revealed cards");
                Point("Results/Return",scope:overlay);CheckInventory(84,320);
                Point("Title/Close");
                Require(!root.gameObject.activeSelf,"Close failed");
                Time.captureFramerate=previousRate;
                await CheckWarehousePlayBindings(canvas);
                SessionState.SetInt(WarehousePlay,2);
            }
            catch(Exception ex){Debug.LogException(ex);}
            finally{Time.captureFramerate=previousRate;EditorApplication.ExitPlaymode();}
        }
    }
}
