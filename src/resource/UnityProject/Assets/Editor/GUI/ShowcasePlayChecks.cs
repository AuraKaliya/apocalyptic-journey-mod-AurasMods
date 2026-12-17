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
                    if(!button||!ExecuteEvents.Execute(button,pointer,ExecuteEvents.pointerClickHandler))
                        throw new InvalidOperationException("Blocked control "+target.name);
                }

                Click(nodes["Category/gameplay"]);
                var launch=nodes["Open/tool:AuraTools/Workshop"];
                Click(launch,nodes["Emblem/gameplay/cards"]);
                Click(launch,nodes["ModuleTitle/gameplay/cards/Title"]);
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
                Click(nodes["Pick/AuraTools/Alt"],nodes["SkinImage/AuraTools/Alt"]);
                Click(nodes["Pick/AuraTools/Alt"]);
                Click(nodes["Back"]);
                Click(nodes["Close"]);
                Click(content.Find("GalleryNavigation/Page3"));
                Click(content.Find("Sample-3"));
                Click(content.Find("Open"));
                var third=sample["ResourceGrid"].Children[2].Children[0].Key;
                Click(nodes[third],nodes["Thumbnail/"+third]);
                Click(nodes[third]);Click(nodes["MaterialBack"]);
                if(detail!="MaterialOverview"||!nodes.ContainsKey(third))throw new InvalidOperationException("Material return");
                Click(nodes["CloseMaterials"]);
                Click(content.Find("GalleryNavigation/Settings"));
                Click(nodes["Category/media"]);
                Click(nodes["Open/tool:AuraTools/Media.Skin"]);
                Back();
                if(category!="media"||gallery||detail.Length!=0)throw new InvalidOperationException("Return to settings");
                Debug.Log("[CoreCommon] Raycasts, input teardown, gallery pages and role return passed at "+Screen.width+" x "+Screen.height);
            }
        }
    }
}
