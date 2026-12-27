using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Gui.Preview;
using Aura.Core.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        const string PlayProbe="Aura.GUI.Showcase.PlayCheck";

        // Only a dedicated batch process may enter Play Mode or exit the Editor.
        public static void CheckShowcasePlay()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Build-Gui.ps1 -Task VerifyShowcase.");
            EditorSceneManager.OpenScene(SettingsPath,OpenSceneMode.Single);
            SessionState.SetInt(PlayProbe,1);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void ResumePlayProbe()
        {
            if(!Application.isBatchMode)return;
            EditorApplication.playModeStateChanged+=state=>
            {
                if(SessionState.GetInt(PlayProbe,0)==0)return;
                if(state==PlayModeStateChange.EnteredPlayMode)EditorApplication.delayCall+=ProbeFrame;
                if(state!=PlayModeStateChange.EnteredEditMode)return;
                bool passed=SessionState.GetInt(PlayProbe,0)==2;
                SessionState.EraseInt(PlayProbe);
                if(passed)Debug.Log("[CoreCommon] Play Mode passed");
                EditorApplication.Exit(passed?0:1);
            };
        }

        static void ProbeFrame()
        {
            try
            {
                var stage=Object.FindFirstObjectByType<ShowcaseStage>();
                Attach(stage);
                stages[stage].ProbeClicks();
                SessionState.SetInt(PlayProbe,2);
            }
            catch(Exception e){Debug.LogException(e);}
            finally{EditorApplication.ExitPlaymode();}
        }

        sealed partial class Showcase
        {
            // Simulate a pointer through the same raycaster and handlers as Play Mode. The inputs are
            // the exported node and row positions, independent of the canvas's private hit-test state.
            static Vector2 StudioScreen(Camera camera,RectTransform diagram,GraphSample graph,Vector2 world)
            {
                var bounds=diagram.rect;
                float scale=Mathf.Min(bounds.width/1184,bounds.height/760);
                var local=new Vector2((world.x-(float)graph.OriginX)*(float)graph.Scale-592,
                    380-(world.y-(float)graph.OriginY)*(float)graph.Scale);
                return RectTransformUtility.WorldToScreenPoint(camera,diagram.TransformPoint(bounds.center+scale*local));
            }

            void PointStudio(Camera camera,EventSystem system,Vector2 start,Vector2 end,bool right=false,
                RectTransform pressed=null,RectTransform released=null)
            {
                var diagram=nodes["Diagram"];
                var graph=studio.Geometry();
                Canvas.ForceUpdateCanvases();
                camera.Render();
                Vector2 ScreenPoint(Vector2 world,RectTransform row)=>row?
                    RectTransformUtility.WorldToScreenPoint(camera,row.TransformPoint(row.rect.center)):StudioScreen(camera,diagram,graph,world);
                var pointer=new PointerEventData(system){position=ScreenPoint(start,pressed),
                    button=right?PointerEventData.InputButton.Right:PointerEventData.InputButton.Left};
                pointer.pressPosition=pointer.position;
                var hits=new List<RaycastResult>();
                system.RaycastAll(pointer,hits);
                var hit=hits.FirstOrDefault();
                if(!hit.gameObject||ExecuteEvents.GetEventHandler<IDragHandler>(hit.gameObject)!=diagram.gameObject)
                    throw new InvalidOperationException("Blueprint drag intercepted by "+hit.gameObject+" at "+pointer.position);
                pointer.pointerPressRaycast=pointer.pointerCurrentRaycast=hit;
                pointer.pointerDrag=diagram.gameObject;
                ExecuteEvents.Execute(diagram.gameObject,pointer,ExecuteEvents.pointerDownHandler);
                if(pressed&&(pendingStudio||!pressed.gameObject.activeInHierarchy))
                    throw new InvalidOperationException("Menu command fired on pointer down");
                ExecuteEvents.Execute(diagram.gameObject,pointer,ExecuteEvents.initializePotentialDrag);
                ExecuteEvents.Execute(diagram.gameObject,pointer,ExecuteEvents.beginDragHandler);
                pointer.position=ScreenPoint(end,released);
                pointer.delta=pointer.position-pointer.pressPosition;
                ExecuteEvents.Execute(diagram.gameObject,pointer,ExecuteEvents.dragHandler);
                ExecuteEvents.Execute(diagram.gameObject,pointer,ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(diagram.gameObject,pointer,ExecuteEvents.endDragHandler);
                StudioFrame();
            }

            enum PaletteRelease { Place, Escape, Rebind, ReplayInvalid }

            void DropStudio(Camera camera,EventSystem system,string key,Vector2 point,
                PaletteRelease release=PaletteRelease.Place,Vector2 replay=default)
            {
                Canvas.ForceUpdateCanvases();camera.Render();
                var owner=studio;
                var before=studio.Geometry();
                var origin=nodes[key];
                var diagram=nodes["Diagram"];
                var ev=new PointerEventData(system){button=PointerEventData.InputButton.Left,eligibleForClick=true,
                    position=RectTransformUtility.WorldToScreenPoint(camera,origin.TransformPoint(origin.rect.center))};
                var hits=new List<RaycastResult>();
                system.RaycastAll(ev,hits);
                ev.pointerPressRaycast=ev.pointerCurrentRaycast=hits.FirstOrDefault();
                ev.pressPosition=ev.position;
                if(!ev.pointerCurrentRaycast.gameObject)throw new InvalidOperationException("Unreachable palette button "+key);
                ev.pointerDrag=ExecuteEvents.GetEventHandler<IDragHandler>(ev.pointerCurrentRaycast.gameObject);
                if(ev.pointerDrag!=origin.gameObject)throw new InvalidOperationException("Palette drag intercepted by "+ev.pointerDrag);
                ev.pointerPress=ExecuteEvents.ExecuteHierarchy(ev.pointerCurrentRaycast.gameObject,ev,ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(ev.pointerDrag,ev,ExecuteEvents.initializePotentialDrag);
                ev.position=StudioScreen(camera,diagram,before,point);
                ev.delta=ev.position-ev.pressPosition;
                system.RaycastAll(ev,hits);
                ev.pointerCurrentRaycast=hits.FirstOrDefault();
                ExecuteEvents.Execute(ev.pointerDrag,ev,ExecuteEvents.beginDragHandler);
                ev.dragging=true;
                ExecuteEvents.Execute(ev.pointerDrag,ev,ExecuteEvents.dragHandler);
                ev.pointerEnter=ev.pointerCurrentRaycast.gameObject;
                ExecuteEvents.ExecuteHierarchy(ev.pointerEnter,ev,ExecuteEvents.pointerMoveHandler);
                // Keep both original GameObjects alive. An old release must be rejected even if
                // neither the source button nor the canvas was destroyed in the meantime.
                if(release==PaletteRelease.Escape)Back();
                if(release==PaletteRelease.Rebind)StudioRuntime.Rebind(diagramView,studio.Diagram(),true);
                if(studio!=owner||!origin||!diagram||diagram!=nodes["Diagram"])throw new InvalidOperationException("Drop cancellation closed the editor");
                ExecuteEvents.Execute(ev.pointerPress,ev,ExecuteEvents.pointerUpHandler);
                void Deliver(bool accepted)
                {
                    ev.Reset();
                    var target=ev.pointerCurrentRaycast.gameObject;
                    if(!target||ExecuteEvents.ExecuteHierarchy(target,ev,ExecuteEvents.dropHandler)!=diagram.gameObject||
                        ev.eligibleForClick||ev.used!=accepted)
                        throw new InvalidOperationException("Unexpected palette drop "+release+" at "+ev.position);
                }
                Deliver(release==PaletteRelease.Place);
                if(release==PaletteRelease.Place)Deliver(false);
                if(release==PaletteRelease.ReplayInvalid)
                {
                    // The first drop was over an occupied node. The same pointer must not retain a
                    // claim to an empty location, even with no accepted edit or intervening refresh.
                    ev.position=StudioScreen(camera,diagram,before,replay);
                    system.RaycastAll(ev,hits);
                    ev.pointerCurrentRaycast=hits.FirstOrDefault();
                    Deliver(false);
                }
                if(release!=PaletteRelease.Place&&(pendingStudio||studio.Geometry().Nodes.Length!=before.Nodes.Length))
                    throw new InvalidOperationException("A rejected palette drop changed the graph "+release);
                ExecuteEvents.Execute(ev.pointerDrag,ev,ExecuteEvents.endDragHandler);
                StudioFrame();
            }

            public void ProbeClicks()
            {
                var system=EventSystem.current;
                if(!system)throw new InvalidOperationException("Missing EventSystem");
                // Overlay canvases do not acquire a draw order in the headless Game view.
                // Render into the editor's display-sized camera before each EventSystem hit test.
                var canvas=stage.GetComponent<Canvas>();
                var camera=new GameObject("PointerCamera").AddComponent<Camera>();
                camera.orthographic=true;
                camera.orthographicSize=Screen.height*.5f;
                camera.transform.position=Vector3.back*100;
                camera.clearFlags=CameraClearFlags.SolidColor;
                canvas.renderMode=RenderMode.ScreenSpaceCamera;
                canvas.worldCamera=camera;canvas.planeDistance=100;
                void Click(Transform target,Transform probe=null)
                {
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    var point=probe?probe:target;
                    var centre=point.TransformPoint(((RectTransform)point).rect.center);
                    var pointer=new PointerEventData(system)
                    {
                        position=RectTransformUtility.WorldToScreenPoint(camera,centre),
                        button=PointerEventData.InputButton.Left
                    };
                    var hits=new List<RaycastResult>();
                    system.RaycastAll(pointer,hits);
                    var go=hits.FirstOrDefault().gameObject;
                    if(!go||!go.transform.IsChildOf(target))
                        throw new InvalidOperationException(target.name+" centre hit "+(go?go.name:"nothing")+" at "+pointer.position+" size "+Screen.width+" x "+Screen.height+
                            " depth "+target.GetComponent<Graphic>().depth+" culled "+target.GetComponent<Graphic>().canvasRenderer.cull);
                    var button=ExecuteEvents.GetEventHandler<IPointerClickHandler>(go);
                    if(probe)
                    {
                        if(button!=target.gameObject)throw new InvalidOperationException("Card action did not own "+probe.name);
                        return;
                    }
                    if(button&&button.TryGetComponent<MarketButton>(out _))
                    {
                        ExecuteEvents.Execute(button,pointer,ExecuteEvents.pointerDownHandler);
                        ExecuteEvents.Execute(button,pointer,ExecuteEvents.pointerUpHandler);
                    }
                    if(!button||!ExecuteEvents.Execute(button,pointer,ExecuteEvents.pointerClickHandler))
                        throw new InvalidOperationException("Blocked control "+target.name);
                }

                Click(nodes["Category/gameplay"]);
                var launch=nodes["Open/tool:AuraTools/Workshop"];
                Click(launch,nodes["Emblem/gameplay/cards"]);
                Click(launch,nodes["ModuleTitle/gameplay/cards/Title"]);
                Click(launch);
                Click(nodes["UseTemplate"]);
                var canvasNode=studio.Geometry().Nodes.Single(n=>n.Id=="n2");
                var title=new Vector2((float)canvasNode.X+94,(float)canvasNode.Y+18);
                PointStudio(camera,system,title,title+new Vector2(22,26));
                var movedNode=studio.Geometry().Nodes.Single(n=>n.Id=="n2");
                if(!movedNode.Selected||Math.Abs(movedNode.X-canvasNode.X-22)>1||Math.Abs(movedNode.Y-canvasNode.Y-26)>1)
                    throw new InvalidOperationException("Dragging the title did not move and select damage");
                Click(nodes["WorkUndo"]);
                if(Math.Abs(studio.Geometry().Nodes.Single(n=>n.Id=="n2").X-canvasNode.X)>1)
                    throw new InvalidOperationException("Undo did not restore the diagram");
                var numeric=new Vector2((float)(canvasNode.X+canvasNode.Width)-72,
                    (float)canvasNode.Y+59+canvasNode.Ports.Single(p=>p.Id=="value"&&!p.Output).Row*36);
                PointStudio(camera,system,numeric,numeric);
                var inline=nodes["Diagram"].GetComponentInChildren<InputField>();
                if(!inline||inline.text!="6")throw new InvalidOperationException("Damage field did not open with its literal");
                inline.text="19";
                Back();
                if(!nodes.ContainsKey("Diagram")||inline&&inline.gameObject.activeInHierarchy||
                    !studio.Geometry().Nodes.Single(n=>n.Id=="n2").Detail.Contains("6"))
                    throw new InvalidOperationException("Escape on a temporary field must cancel only that field");
                var empty=title+new Vector2(-336,277);
                PointStudio(camera,system,empty,empty,true);
                var menuSearch=nodes["Diagram"].GetComponentInChildren<InputField>();
                if(!menuSearch)throw new InvalidOperationException("Context menu did not receive input");
                menuSearch.text="给予护盾";
                if(!nodes["Diagram"].GetComponentsInChildren<Text>().Any(t=>t.name=="PopupLabel"&&t.text=="给予护盾"))
                    throw new InvalidOperationException("Context menu did not filter the node catalog");
                var previousScale=canvas.scaleFactor;
                var ortho=camera.orthographicSize;
                canvas.scaleFactor=1;
                Render(camera,canvas,"SettingsShowcase-StudioMenu");
                canvas.scaleFactor=previousScale;
                camera.orthographicSize=ortho;
                Back();
                if(!nodes.ContainsKey("Diagram")||menuSearch&&menuSearch.gameObject.activeInHierarchy||studio.Geometry().Nodes.Length!=3)
                    throw new InvalidOperationException("Closing the menu changed the blueprint or left the editor");
                PointStudio(camera,system,empty,empty,true);
                var choices=nodes["Diagram"].GetComponentsInChildren<Image>().Where(row=>row.name=="Choice").ToArray();
                if(choices.Length<2)throw new InvalidOperationException("No command rows in the add menu");
                var first=choices[0].rectTransform;
                PointStudio(camera,system,default,default,true,first,first);
                PointStudio(camera,system,default,default,false,first,choices[1].rectTransform);
                if(!first.gameObject.activeInHierarchy||studio.Geometry().Nodes.Length!=3)
                    throw new InvalidOperationException("A right click or a release on another row activated a command");
                nodes["Diagram"].GetComponentInChildren<InputField>().text="给予护盾";
                PointStudio(camera,system,default,default,false,first,first);
                if(studio.Geometry().Nodes.Count(n=>n.TypeId=="effect.Shield")!=2)
                    throw new InvalidOperationException("A same-row left release did not create the requested shield");
                Click(nodes["WorkUndo"]);
                if(studio.Geometry().Nodes.Length!=3)throw new InvalidOperationException("Menu click created multiple nodes");
                const string add="B/Add/effect.Shield";
                DropStudio(camera,system,add,empty,PaletteRelease.Escape);
                DropStudio(camera,system,add,empty,PaletteRelease.Rebind);
                DropStudio(camera,system,add,title,PaletteRelease.ReplayInvalid,empty);
                DropStudio(camera,system,add,empty);
                var added=studio.Geometry();
                if(added.Nodes.Length!=4||added.Nodes.Single(n=>n.Selected).TypeId!="effect.Shield"||added.Links.Length!=2)
                    throw new InvalidOperationException("Dropping from the palette on empty space did not add a single unlinked shield");
                Click(nodes["WorkUndo"]);
                var from=studio.Geometry().Nodes.Single(n=>n.Id=="n1");
                var wireCentre=new Vector2((float)(from.X+from.Width+canvasNode.X)/2,(float)from.Y+59);
                DropStudio(camera,system,add,wireCentre);
                var split=studio.Geometry();
                var middle=split.Nodes.Single(n=>n.Selected);
                if(split.Nodes.Length!=4||split.Links.Length!=3||middle.TypeId!="effect.Shield"||
                    !split.Links.Any(l=>l.From=="n1"&&l.To==middle.Id)||!split.Links.Any(l=>l.From==middle.Id&&l.To=="n2"))
                    throw new InvalidOperationException("Dropping a shield on an execution wire did not insert it into that wire");
                Click(nodes["WorkUndo"]);
                if(studio.Geometry().Nodes.Length!=3||!studio.Geometry().Links.Any(l=>l.From=="n1"&&l.To=="n2"))
                    throw new InvalidOperationException("Undo did not reverse the entire palette insertion");
                var search=nodes["B/Filter"].GetComponentInChildren<InputField>();
                system.SetSelectedGameObject(search.gameObject);
                search.text="给予护盾";
                if(!nodes.ContainsKey("B/Add/effect.Shield")||nodes.ContainsKey("B/Add/effect.Damage")||
                    !search||system.currentSelectedGameObject!=search.gameObject)
                    throw new InvalidOperationException("Editing the palette filter lost focus or showed unrelated nodes");
                Click(nodes["B/Filter"].Find("Clear"));
                Click(nodes["Close"]);
                if(detail!=""||category!="gameplay"||system.currentSelectedGameObject!=nodes[StudioRoute].gameObject)
                    throw new InvalidOperationException("Workshop did not return to the settings entry");
                var commands=sample["Actions/gameplay/start"].Children;
                foreach(var control in commands.Take(2))Click(nodes[control.Key],nodes[control.Key]);
                Click(nodes["Fold/gameplay/refresh"]);
                var row=sample["Stepper/AuraTools/Tools.RefreshLimit"].Children;
                Click(nodes[row[3].Key]);
                var value=nodes[row[1].Key].GetComponentInChildren<InputField>();
                var glyph=value.textComponent.transform.parent.Find("UnlimitedValue");
                if(refresh!=0||!glyph||!glyph.gameObject.activeInHierarchy)throw new InvalidOperationException("Unlimited face");
                system.SetSelectedGameObject(value.gameObject);
                if(glyph.gameObject.activeSelf||value.text!="0")throw new InvalidOperationException("Unlimited field focus");
                system.SetSelectedGameObject(null);
                if(!glyph.gameObject.activeSelf)throw new InvalidOperationException("Unlimited field blur");
                Click(nodes[row[2].Key]);
                if(refresh!=1||glyph.gameObject.activeSelf)throw new InvalidOperationException("Unlimited increment");
                Click(nodes[row[2].Key]);
                if(refresh!=2)throw new InvalidOperationException("Stepper");
                var input=nodes[row[1].Key].GetComponentInChildren<InputField>();
                system.SetSelectedGameObject(input.gameObject);
                input.text="999";
                Click(input.transform.parent.Find("CancelValue"));
                if(refresh!=2||input.text!="2"||!nodes[row[2].Key].gameObject.activeInHierarchy)
                    throw new InvalidOperationException("Numeric cancel did not restore the stepper");
                input.text="128";
                Click(input.transform.parent.Find("ConfirmValue"));
                if(refresh!=128)throw new InvalidOperationException("Numeric confirmation");
                input.text="2";
                input.onSubmit.Invoke("2");
                system.SetSelectedGameObject(input.gameObject);
                input.text="123";
                Switch();
                if(refresh!=2)throw new InvalidOperationException("Unconfirmed number committed on exit");
                var demo=content.Find("ControlSheet");
                Click(demo.Find("Off"));
                if(!demo.Find("Off").GetComponent<CommonSkin>().Selected)throw new InvalidOperationException("Switch");
                Click(demo.Find("Check2"));
                if(demo.Find("Check2").GetComponent<CommonSkin>().Mixed)throw new InvalidOperationException("Mixed selection");
                Click(demo.Find("Options0/Part0"));
                if(!demo.Find("Options0/Part0/Selection").gameObject.activeInHierarchy||
                    demo.Find("Options0/Part1/Selection").gameObject.activeInHierarchy)throw new InvalidOperationException("Segment choice");
                Click(demo.Find("Search/Clear"));
                if(demo.Find("Search/Viewport").GetComponent<InputField>().text!="")throw new InvalidOperationException("Clear search");
                foreach(int index in new[]{1,2,3,4})Click(content.Find("GalleryNavigation/Page"+index));
                if(page!=4)throw new InvalidOperationException("Gallery navigation");
                Click(content.Find("Open"));
                Click(nodes["Registered/HeroBeta"],nodes["RoleImage/HeroBeta"]);
                Click(nodes["Registered/HeroBeta"]);
                Click(nodes["Candidate/PaletteLab/Alt"],nodes["SkinImage/PaletteLab/Alt"]);
                Click(nodes["Pick/PaletteLab/Alt"]);
                Click(nodes["Back"]);
                Click(nodes["Close"]);
                Click(content.Find("Sample-4"));
                Click(content.Find("Open"));
                Click(nodes["Search"].Find("Clear"));
                if(nodes["Search"].Find("Viewport").GetComponent<InputField>().text!="")
                    throw new InvalidOperationException("Opening search did not clear");
                Click(nodes["Pick.0"]);
                Click(nodes["Minus.0"]);
                var beforeInspect=opening.Draft.Get("Wuna").Cards.ToArray();
                var cardInspect=new PointerEventData(system){button=PointerEventData.InputButton.Right};
                var inspectTarget=nodes["Pick.0"].gameObject;
                ExecuteEvents.Execute(inspectTarget,cardInspect,ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(inspectTarget,cardInspect,ExecuteEvents.pointerClickHandler);
                if(!nodes.ContainsKey("Inspector")||nodes.ContainsKey("Apply")||nodes.ContainsKey("Save"))
                    throw new InvalidOperationException("Inspect did not open a read-only card");
                Click(nodes["Back"]);
                if(system.currentSelectedGameObject!=nodes["Pick.0"].gameObject||!beforeInspect.SequenceEqual(opening.Draft.Get("Wuna").Cards))
                    throw new InvalidOperationException("Inspect changed the deck or lost focus");
                var firstCard=opening.Draft.Get("Wuna").Cards[0];
                var movable=nodes["Move.0"].gameObject;
                var destination=nodes["Move.1"].gameObject;
                var gesture=new PointerEventData(system){pointerDrag=movable,eligibleForClick=true};
                if(!ExecuteEvents.Execute(movable,gesture,ExecuteEvents.pointerDownHandler)||
                   !ExecuteEvents.Execute(movable,gesture,ExecuteEvents.beginDragHandler)||gesture.eligibleForClick||
                   !ExecuteEvents.Execute(destination,gesture,ExecuteEvents.dropHandler)||
                   opening.Draft.Get("Wuna").Cards[0]==firstCard)
                    throw new InvalidOperationException("Card reorder did not consume the drag");
                if(movable)ExecuteEvents.Execute(movable,gesture,ExecuteEvents.endDragHandler);
                Click(nodes["Relics"]);
                var preview=nodes["Preview"].Find("InventoryArt").GetComponent<Image>();
                var original=preview.sprite;
                var target=nodes["Pick.1"];
                var expected=target.Find("InventoryArt").GetComponent<Image>().sprite;
                var hover=new PointerEventData(system);
                ExecuteEvents.Execute(target.gameObject,hover,ExecuteEvents.pointerEnterHandler);
                if(!original||original==expected||preview.sprite!=original)throw new InvalidOperationException("Hover replaced the selected relic");
                ExecuteEvents.Execute(target.gameObject,hover,ExecuteEvents.pointerExitHandler);
                if(preview.sprite!=original)throw new InvalidOperationException("Leaving a relic changed its preview");
                int count=opening.Draft.Get("Wuna").Relics.Count;
                var inspect=new PointerEventData(system){button=PointerEventData.InputButton.Right};
                if(!ExecuteEvents.Execute(target.gameObject,inspect,ExecuteEvents.pointerDownHandler)||
                    !ExecuteEvents.Execute(target.gameObject,inspect,ExecuteEvents.pointerClickHandler)||
                    opening.Draft.Get("Wuna").Relics.Count!=count||sample["Preview"].Placement.Art!=sample["Pick.1"].Placement.Art)
                    throw new InvalidOperationException("Read-only inspection changed the draft or did not show the relic");
                Click(nodes["Pick.1"]);Click(nodes["Pick.1"]);
                if(nodes.ContainsKey("Inspector")||nodes.ContainsKey("Inspect")||
                    sample["Preview"].Placement.Art!=sample["Pick.1"].Placement.Art)
                    throw new InvalidOperationException("Repeated relic selection left the editor or lost its preview");
                Click(nodes["Swap"]);
                Click(nodes["Slot.0"]);
                if(opening.Draft.Get("Wuna").Relics[0]!="blazing_crown_heart")throw new InvalidOperationException("Relic swap hit target");
                Click(nodes["Save"]);
                Click(nodes["Back"]);
                Click(nodes["Plans"]);
                Click(nodes["Plan.1"]);
                Click(nodes["Close"]);
                if(detail!=""||!gallery||sampleIndex!=4)throw new InvalidOperationException("Opening did not return to its gallery sample");
                Click(content.Find("GalleryNavigation/Page5"));
                Click(content.Find("Sample-5"));
                Click(content.Find("Open"));
                var broken=studio.Geometry();
                Vector2 SocketAt(string node,string port,bool output)
                {
                    var item=broken.Nodes.Single(n=>n.Id==node);
                    var pin=item.Ports.Single(p=>p.Id==port&&p.Output==output);
                    return new Vector2((float)(item.X+(output?item.Width:0)),(float)item.Y+59+pin.Row*36);
                }
                PointStudio(camera,system,SocketAt("test","result",true),SocketAt("branch","condition",false));
                var fixedDiagram=studio.Geometry();
                if(fixedDiagram.Links.Length!=broken.Links.Length+1||
                    !fixedDiagram.Links.Any(w=>w.From=="test"&&w.Output=="result"&&w.To=="branch"&&w.Input=="condition"))
                    throw new InvalidOperationException("Dragging the condition wire did not repair the branch");
                Click(nodes["Validate"]);
                if(!sample["StudioMessage"].Text.Contains("通过"))throw new InvalidOperationException("Repaired blueprint did not pass validation");
                if(nodes.ContainsKey("B/Back"))Back();
                if(!sample["StudioBack"].Text.Contains("返回组件图鉴"))throw new InvalidOperationException("Wrong blueprint origin");
                Back();
                if(detail!=""||page!=5||sampleIndex!=5||system.currentSelectedGameObject!=content.Find("Open").gameObject)
                    throw new InvalidOperationException("Blueprint did not return to the same gallery example");
                Debug.Log("[CoreCommon] Workshop entry, template, drag, undo, menu release, palette creation and insertion, cancelled, replayed and rebound drops, search, reconnect, validation and return passed.");
                Click(content.Find("GalleryNavigation/Page6"));
                int painting=Array.FindIndex(FinishingExamples,x=>x.sample=="CardStudioPainting");
                Click(content.Find("Sample-"+painting));Click(content.Find("Open"));
                var originalPixels=sample["InkProof"].Card.Rgba;
                void Stroke(string key,float x,float y)
                {
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    var surface=(RectTransform)nodes[key].Find("Pixels");
                    var bounds=surface.rect;
                    var p=surface.TransformPoint(bounds.min+Vector2.Scale(bounds.size,new Vector2(x,y)));
                    var ev=new PointerEventData(system){position=RectTransformUtility.WorldToScreenPoint(camera,p),
                        pointerId=-1,button=PointerEventData.InputButton.Left};
                    ev.pressPosition=ev.position;
                    var hits=new List<RaycastResult>();
                    system.RaycastAll(ev,hits);
                    var hit=hits.FirstOrDefault();
                    if(hit.gameObject!=surface.gameObject)
                        throw new InvalidOperationException(key+" surface intercepted by "+hit.gameObject);
                    ev.pointerPressRaycast=ev.pointerCurrentRaycast=hit;
                    ExecuteEvents.Execute(hit.gameObject,ev,ExecuteEvents.pointerDownHandler);
                    ExecuteEvents.Execute(hit.gameObject,ev,ExecuteEvents.pointerUpHandler);
                    StudioFrame();
                }
                Stroke("Swatches",1.5f/8,.875f);
                Stroke("Paint",.5f,.5f);
                if(sample["InkProof"].Card.Rgba==originalPixels)throw new InvalidOperationException("Paint did not reach live proof");
                Click(nodes["WorkUndo"]);
                if(sample["InkProof"].Card.Rgba!=originalPixels)throw new InvalidOperationException("Undo did not restore the previous picture");
                Click(nodes["ImportImage"]);Click(nodes["Crop128"]);Click(nodes["ZoomIn"]);Click(nodes["ApplyCrop"]);
                if(sample["InkProof"].Card.Width!=128)throw new InvalidOperationException("Crop did not replace ink");
                Click(nodes["Preview"]);Click(nodes["Craft"]);
                if(nodes["ConfirmCraft"].GetComponent<Button>().interactable)throw new InvalidOperationException("Live gallery can craft");
                Click(nodes["CancelCraft"]);Click(nodes["ReturnEditor"]);
                Back();
                if(detail!=""||page!=6||sampleIndex!=painting)throw new InvalidOperationException("Painting did not return to its example");
                Debug.Log("[CoreCommon] Artwork palette, pointer paint, undo, crop, proof and return passed.");
                Click(content.Find("GalleryNavigation/Page3"));
                Click(content.Find("Sample-3"));
                Click(content.Find("Open"));
                var third=sample["ResourceGrid"].Children[2].Children[0].Key;
                Click(nodes[third],nodes["Thumbnail/"+third]);
                Click(nodes[third]);Click(nodes["MaterialBack"]);
                if(detail!="MaterialOverview"||!nodes.ContainsKey(third))throw new InvalidOperationException("Material return");
                Click(nodes["CloseMaterials"]);
                Click(content.Find("GalleryNavigation/Settings"));
                Click(nodes["Category/gameplay"]);
                Click(nodes[StartRoute]);
                Click(nodes["Role.0"]);
                Click(nodes["Back"]);
                Click(nodes["Close"]);
                if(category!="gameplay"||gallery||detail.Length!=0)throw new InvalidOperationException("Return to opening gear");
                Click(nodes["Category/media"]);
                Click(nodes["Open/tool:AuraTools/Media.Scenery"]);
                Click(nodes["FieldTarget/Canopy"]);Click(nodes["Field/ReducedMotion"]);
                if(!FieldFlag("ReducedMotion")||fields.Count!=1||!sample["FieldTarget/Canopy"].Selected)throw new InvalidOperationException("Scenery state");
                Click(nodes["Field/ReducedMotion"]);Back();
                Click(nodes["Open/tool:AuraTools/Media.Skin"]);
                Back();
                Click(nodes["Open/tool:AuraTools/Media.Frame"]);
                Click(nodes["SubSlot.CardMaterial"]);Click(nodes["Area/已应用外观"]);Back();
                foreach(string route in new[]{"Sound","CardSound","Voice","Scene","CardScene"})
                {
                    Click(nodes["Open/tool:AuraTools/Media."+route]);
                    if(!nodes.ContainsKey("Transport"))throw new InvalidOperationException("Missing playback surface "+route);
                    if(route is "Sound" or "Voice")
                    {
                        Click(nodes["ShowOptions"]);
                        if(!nodes.ContainsKey("PlaybackSettings"))throw new InvalidOperationException("Missing playback settings "+route);
                        Click(nodes["ShowOptions"]);
                    }
                    if(route=="CardSound")
                    {
                        Click(nodes["Objects"]);
                        if(!nodes.ContainsKey("Picker/Objects/List"))throw new InvalidOperationException("Missing card picker");
                        Back();
                    }
                    Back();
                }
                // Creation tools follow the eight sound and appearance entries. Use the actual scroll receiver
                // to reveal the last row before testing its centre through the EventSystem.
                Canvas.ForceUpdateCanvases();
                var directoryList=nodes["CategoryItems/all"].GetComponent<ScrollRect>();
                var wheel=new PointerEventData(system){scrollDelta=Vector2.down*5};
                for(int i=0;i<40&&directoryList.verticalNormalizedPosition>.001f;i++)
                    ExecuteEvents.Execute(directoryList.gameObject,wheel,ExecuteEvents.scrollHandler);
                Click(nodes["Open/tool:AuraTools/PixelEmoji"]);
                Click(nodes["ResumeEmoji"]);Click(nodes["Play"]);Click(nodes["SaveFavorite"]);
                Click(nodes["ReplaceFavorite"]);Back();
                if(category!="media"||gallery||detail.Length!=0)throw new InvalidOperationException("Return to settings");
                ShowGame(0);
                Click(content.Find("PreviewTools/战斗场地"));
                Click(content.Find("FieldTools/月之领域"));Click(content.Find("FieldTools/月结晶"));
                if(!content.GetComponentInChildren<BattlefieldBadge>().Single||fields.Count!=1)throw new InvalidOperationException("Field replacement");
                Click(content.Find("FieldTools/密林原景"));
                if(content.GetComponentInChildren<BattlefieldBadge>()||fields.Count!=0)throw new InvalidOperationException("Field exit");
                ShowGame(0);Click(content.Find("PreviewTools/查看原版"));
                if(gameApplied)throw new InvalidOperationException("Game reference comparison did not change");
                Click(content.Find("PreviewTools/备战换装"));
                Click(content.Find("Dress/Scene/Apply"));
                if(!worn||drawerOpen)throw new InvalidOperationException("Outfit apply");
                Click(content.Find("Cape"));Click(content.Find("Dress/Scene/Prev"));
                Click(content.Find("Dress/Scene/Cancel"));
                if(!gameApplied||drawerOpen)throw new InvalidOperationException("Outfit cancellation changed worn selection");
                Click(content.Find("PreviewTools/备战大厅"));
                CheckToolboxGestures();
                Click(content.Find("Reader/Scene/Detail"));Click(content.Find("Reader/Scene/Back"));
                Click(content.Find("PreviewTools/冒险地图"));Click(content.Find("Reader/Scene/Event"));
                Click(content.Find("Reader/Scene/Back"));
                Click(content.Find("PreviewTools/战斗统计"));Click(content.Find("Reader/Scene/Pin"));
                if(!scenePin||content.Find("Rail"))throw new InvalidOperationException("Pinned battle statistics left a second panel.");
                Click(content.Find("Reader/Scene/Pin"));Click(content.Find("Reader/Scene/Round"));
                Click(content.Find("Reader/Scene/Battle"));Click(content.Find("Reader/Scene/Member"));
                Click(content.Find("Reader/Scene/Back"));Click(content.Find("Reader/Scene/Close"));
                Click(content.Find("toolbox"));
                if(sceneRail||sceneOpen)throw new InvalidOperationException("Toolbar failed to collapse.");
                Debug.Log("[CoreCommon] Room differences, timeline, DPT pin, turn, member and return passed");
                ProbeMarket(Click,system);
                Click(content.Find("PreviewTools/表情与气泡"));
                Click(content.Find("EmojiPanelUI/SendPreview"));
                if(!content.Find("Emoji")||!content.Find("EmojiPanelUI/Favorite"))throw new InvalidOperationException("Favorite feedback");
                Debug.Log("[CoreCommon] Game reference, outfit apply/cancel and favorite replay passed");
                Debug.Log("[CoreCommon] Raycasts, input teardown, gallery pages and role return passed at "+Screen.width+" x "+Screen.height);
            }
        }
    }
}
