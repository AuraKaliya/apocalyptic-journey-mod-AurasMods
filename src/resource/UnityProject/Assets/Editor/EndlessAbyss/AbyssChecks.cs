using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Gui.Preview;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;
using View=Aura.Gui.Preview.EndlessAbyssPreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string AbyssPlay="Aura.GUI.EndlessAbyss.Check";
        [InitializeOnLoadMethod]
        static void ResumeAbyssChecks()
        {
            if(!Application.isBatchMode)return;
            EditorApplication.playModeStateChanged+=state=>{
                if(SessionState.GetInt(AbyssPlay,0)==0)return;
                if(state==PlayModeStateChange.EnteredPlayMode)EditorApplication.delayCall+=CheckAbyss;
                if(state!=PlayModeStateChange.EnteredEditMode)return;
                bool ok=SessionState.GetInt(AbyssPlay,0)==2;
                SessionState.EraseInt(AbyssPlay);
                if(ok)Debug.Log("[LibraryGUI] EndlessAbyss PASS - selection, refresh, focus, modal, collapse, guest, cross floor, opening, milestone, individual targets, evacuation");
                EditorApplication.Exit(ok?0:1);
            };
        }
        static void CheckAbyss()
        {
            try
            {
                var demo=Object.FindFirstObjectByType<EndlessAbyssPreview>();
                var cam=new GameObject("Abyss pointer camera").AddComponent<Camera>();
                cam.orthographic=true;cam.orthographicSize=Screen.height*.5f;cam.transform.position=Vector3.back*100;
                var canvas=demo.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=cam;canvas.planeDistance=100;
                demo.Draw(View.Shock);
                var root=demo.window;
                const string body="Shock/Body/",footer=body+"Footer/",confirm=footer+"Confirm",close=body+"Header/Fold",resume="Map/Resume";
                string Slot(int i,string path)=>body+"Slot"+i+"/"+path;
                Transform Locate(string p)=>p.StartsWith("@",StringComparison.Ordinal)?demo.transform.Find("LocalMapReference/"+p.Substring(1)):root.Find(p);
                string Read(string p)=>Locate(p).GetComponentInChildren<Text>(true).text;
                bool Active(string p)=>Locate(p).gameObject.activeInHierarchy;
                bool Enabled(string p)=>Active(p)&&Locate(p).GetComponent<Button>().IsInteractable();
                void Require(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
                GameObject Hit(string path,out PointerEventData pointer)
                {
                    Canvas.ForceUpdateCanvases();cam.Render();
                    var rect=(RectTransform)Locate(path);
                    var point=RectTransformUtility.WorldToScreenPoint(cam,rect.TransformPoint(rect.rect.center));
                    pointer=new PointerEventData(EventSystem.current){position=point,button=PointerEventData.InputButton.Left};
                    var hits=new List<RaycastResult>();
                    EventSystem.current.RaycastAll(pointer,hits);
                    return hits.FirstOrDefault().gameObject;
                }
                void Press(string path)
                {
                    var target=Hit(path,out var e);
                    Require(target&&target==Locate(path).gameObject,"Blocked "+path+" by "+target);
                    ExecuteEvents.Execute(target,e,ExecuteEvents.pointerDownHandler);
                    ExecuteEvents.Execute(target,e,ExecuteEvents.pointerUpHandler);
                    ExecuteEvents.Execute(target,e,ExecuteEvents.pointerClickHandler);
                }
                Require(Hit("Map/Crown",out _)==root.Find("Shock").gameObject,"Missing modal input barrier");
                Require(Read(footer+"GazeNext")=="6"&&Read(footer+"EvolutionNext")=="2","Wrong initial forecast");
                // No click on the card: transferring focus to Fold must still remember the last card.
                foreach(string target in new[]{Slot(1,"Choose"),Slot(2,"Refresh")})
                {
                    EventSystem.current.SetSelectedGameObject(root.Find(target).gameObject);
                    EventSystem.current.SetSelectedGameObject(root.Find(close).gameObject);
                    Press(close);Press(resume);
                    var card=root.Find(target).parent.Find("Choose");
                    Require(EventSystem.current.currentSelectedGameObject==card.gameObject&&
                        card.Find("Focus").gameObject.activeSelf,"Focus-only return from "+target);
                }
                Press(Slot(1,"Choose"));
                Require(Read(footer+"Explanation").Contains("先取消"),"Missing selection limit");
                Press(Slot(0,"Choose"));Require(!Enabled(confirm),"Premature confirmation");
                Press(Slot(1,"Choose"));Press(Slot(2,"Refresh"));
                Require(!Enabled(confirm)&&!Enabled(Slot(2,"Refresh"))&&Active(Slot(1,"Selected"))&&
                    !Active(Slot(2,"Selected"))&&Read(Slot(2,"Name"))=="注视","Reroll state");
                Press(Slot(2,"Choose"));Press(close);
                Require(!Active("Shock")&&Enabled(resume)&&Read("Map/Crown/Gaze")=="5","Stale or committed draft");
                Require(Read(resume+"/Label")=="深渊震荡","Host shock entry");
                Require(!Hit("Map/Crown",out _),"Map trim intercepted input");
                Press(resume);
                Require(!Enabled(Slot(2,"Refresh"))&&EventSystem.current.currentSelectedGameObject==root.Find(Slot(2,"Choose")).gameObject,"Lost focus or refresh");
                Press(confirm);
                Require(!Active(resume)&&!Active("Shock")&&Read("Map/Crown/Gaze")=="6"&&Read("Map/Crown/Evolution")=="1","Confirmation");
                demo.Draw(View.Arrival);Press(Slot(0,"Choose"));Press(Slot(1,"Choose"));
                Require(Enabled(confirm)&&!Active(Slot(0,"Selected"))&&Active(Slot(1,"Selected")),"Single choice");
                demo.Draw(View.Guest);
                Require(!Enabled(confirm)&&!Enabled(Slot(1,"Refresh")),"Guest writes");
                foreach(string path in new[]{confirm+"/Label",Slot(1,"Refresh/Label"),Slot(1,"Refresh/Count")})
                    Require(root.Find(path).GetComponentInChildren<Text>(true).color.r<.8f,"Enabled-looking guest control "+path);
                Press(Slot(1,"Choose"));
                Require(!Active(Slot(1,"Selected"))&&Read(footer+"Explanation").Contains("主牌组"),"Guest inspection");
                Press(close);Require(Read(resume+"/Label")=="深渊震荡","Guest shock entry");
                demo.Draw(View.CrossFloor);
                Require(Read("Map/Crown/Floor")=="第 8 层"&&Read(body+"Header/Source").Contains("第 7 层")&&
                    Read(footer+"GazeNext")=="10","Cross floor ownership");
                Press(Slot(1,"Refresh"));Press(Slot(1,"Choose"));Press(confirm);
                Require(Read("Map/Crown/Gaze")=="11","Passive gaze");
                demo.Draw(View.MissingTargets);Require(Read(footer+"GazeNext")=="7","Fallbacks are per strategy");
                CheckJourney(demo,Press,Read,Active,Enabled,Locate);
                SessionState.SetInt(AbyssPlay,2);
            }
            catch(Exception error){Debug.LogException(error);}
            finally{EditorApplication.ExitPlaymode();}
        }
    }
}
