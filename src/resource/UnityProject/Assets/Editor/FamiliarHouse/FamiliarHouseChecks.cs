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
using View=Aura.Gui.Preview.FamiliarHousePreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string CottagePlay="Aura.GUI.FamiliarHouse.Check";
        [InitializeOnLoadMethod]
        static void ResumeCottageChecks()
        {
            if(!Application.isBatchMode)return;
            EditorApplication.playModeStateChanged+=state=>{
                if(SessionState.GetInt(CottagePlay,0)==0)return;
                if(state==PlayModeStateChange.EnteredPlayMode)EditorApplication.delayCall+=CheckCottage;
                if(state!=PlayModeStateChange.EnteredEditMode)return;
                bool ok=SessionState.GetInt(CottagePlay,0)==2;
                SessionState.EraseInt(CottagePlay);
                if(ok)Debug.Log("[LibraryGUI] FamiliarHouse PASS - reload, 8 portraits, book, choice, rename, history and rebirth");
                EditorApplication.Exit(ok?0:1);
            };
        }
        static void CheckCottage()
        {
            try
            {
                var demo=Object.FindFirstObjectByType<FamiliarHousePreview>();
                var camera=new GameObject("House pointer camera").AddComponent<Camera>();
                camera.orthographic=true;camera.orthographicSize=Screen.height*.5f;camera.transform.position=Vector3.back*100;
                var canvas=demo.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=100;
                demo.Draw(View.Home);
                var r=demo.window;
                const string body="Detail/Scroll/Viewport/Content/",room="Selection/Room/Resident",sheet="Overlay/";
                void Require(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
                string Read(string path)=>r.Find(path).GetComponentInChildren<Text>(true).text;
                void Press(string path,bool wheel=false)
                {
                    Canvas.ForceUpdateCanvases();camera.Render();
                    var target=(RectTransform)r.Find(path);
                    Require(target&&target.gameObject.activeInHierarchy,"Inactive "+path);
                    var p=RectTransformUtility.WorldToScreenPoint(camera,target.TransformPoint(target.rect.center));
                    var e=new PointerEventData(EventSystem.current){position=p,button=PointerEventData.InputButton.Left};
                    var hits=new List<RaycastResult>();EventSystem.current.RaycastAll(e,hits);
                    var hit=hits.FirstOrDefault().gameObject;
                    Require(hit,"No hit at "+path+" "+p);
                    if(wheel)
                    {
                        var view=target.GetComponent<ScrollRect>();float before=view.content.anchoredPosition.y;
                        e.scrollDelta=new Vector2(0,-2);ExecuteEvents.ExecuteHierarchy(hit,e,ExecuteEvents.scrollHandler);
                        Require(view.content.anchoredPosition.y>before,"Wheel ignored at "+path);return;
                    }
                    var b=ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
                    Require(b==target.gameObject,path+" intercepted by "+hit.name);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerDownHandler);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerUpHandler);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerClickHandler);
                }
                for(int i=0;i<8;i++)
                {
                    Press(room+i);
                    var a=r.Find(room+i+"/Portrait").GetComponent<Image>();
                    var b=r.Find(body+"Profile/Portrait/Art").GetComponent<Image>();
                    Require(a.sprite&&a.sprite==b.sprite&&a.preserveAspect&&b.preserveAspect,"Portrait mismatch "+i);
                    Require(a.rectTransform.pivot==new Vector2(.5f,0)&&b.rectTransform.pivot==Vector2.one*.5f,"Portrait alignment "+i);
                    Require(Read(room+i+"/Name")==Read(body+"Profile/Name"),"Changed member "+i);
                }
                Require(!demo.scroll.verticalScrollbar.gameObject.activeSelf,"Unexpected scroll thumb");
                Press(room+6);Press("Title/Tab2");
                Require(!r.Find(body+"Blessings/Choice2").gameObject.activeSelf,"Two-way choice has stale third option");
                Press(body+"Blessings/Choice0");Press("Detail/Actions/Primary");Press(sheet+"Prompt/Cancel");
                Press("Title/Tab0");
                Press(room+1);Press("Selection/Switch");Press("Selection/Roster/Member1");
                Press(body+"Profile/Portrait");Press(sheet+"Portrait/Close");
                Press("Title/Tab1");Press(body+"Growth/Route/Node1");
                Require(Read(body+"Growth/Info/Title").Contains("4"),"Wrong level");
                Press("Title/Tab2");Press(body+"Blessings/Choice0");Press("Detail/Actions/Primary");
                Press(sheet+"Prompt/Cancel");
                Require(Read(body+"Blessings/Current/Note")=="3 / 4","Cancel changed choices");
                Press("Detail/Actions/Primary");Press(sheet+"Prompt/Apply");
                Require(Read(body+"Blessings/Owned3/Name")=="不落日魂","Wrong final blessing");
                Press("Detail/Actions/Guide");Press(sheet+"Guide/List/Scroll",true);
                Press(sheet+"Guide/Kind2");Press(sheet+"Guide/Species");
                var q=r.Find(sheet+"Guide/Search").GetComponent<InputField>();q.text="不落日魂";
                Require(Read(sheet+"Guide/Info/Heading/Note")=="共 1 项","Guide count");
                Press(sheet+"Guide/Close");Press("Title/Tab3");
                Require(!r.Find("Detail/Actions/Primary").GetComponent<Button>().interactable,"Early rebirth");
                Press("Selection/Switch");Press(room+4);Press(body+"Summary/Edit");
                var input=r.Find(sheet+"Prompt/Input").GetComponent<InputField>();
                input.text="   ";Require(!r.Find(sheet+"Prompt/Apply").GetComponent<Button>().interactable,"Empty name");
                input.text="未保存";Press(sheet+"Prompt/Cancel");
                Require(Read(body+"Summary/Name")=="匣上黑猫","Cancelled nickname was saved");
                Press(body+"Summary/Edit");
                input.text="小黑";Press(sheet+"Prompt/Apply");
                Press("Detail/Actions/Primary");Press(sheet+"Restart/Cancel");
                Require(Read(body+"Summary/Level")=="Lv. 10","Cancel changed level");
                Press("Detail/Actions/Primary");Press(sheet+"Restart/Apply");
                Require(Read(body+"Profile/Name")=="小黑"&&Read(body+"Profile/Level")=="Lv. 1","Rebirth failed");
                Press("Detail/Actions/History");
                Require(Read(sheet+"History/Record/Entry3/Name")=="九命","Missing previous round");
                Press(sheet+"History/Rounds/Scroll/Viewport/Content/Round1");
                Require(Read(sheet+"History/Record/Entry3/Name")=="匣中秘宝","Wrong past round");
                Press(sheet+"History/Close");
                var search=r.Find("Selection/Search").GetComponent<InputField>();search.text="不存在";
                Require(!r.Find("Detail").gameObject.activeSelf,"Stale detail");
                Press("Selection/Empty/Clear");Press("Title/Close");
                Require(!r.gameObject.activeSelf,"Window still open");
                demo.Draw(View.Home);
                Press("Selection/Filter");Press(sheet+"Options/Option2");
                Require(Read(body+"Profile/Name")=="匣上黑猫"&&Read(body+"Profile/Level")=="Lv. 10",
                    "Switching samples retained a simulated edit");
                Require(!r.Find(room+1).gameObject.activeSelf,"Unexpected second rebirth candidate");
                Press("Selection/Filter");Press(sheet+"Options/Option0");
                Press("Selection/Sort");Press(sheet+"Options/Option1");
                Require(Read(room+"0/Name")=="匣上黑猫","Level sorting failed");
                Press("Detail/Actions/Guide");
                var tiles=r.Find(sheet+"Guide/List/Scroll/Viewport/Content");
                Require(tiles.childCount==47,"Guide capacity differs from the reviewed catalog");
                foreach(Transform tile in tiles)
                    Require(tile.gameObject.activeInHierarchy&&tile.Find("Icon").GetComponent<Image>().sprite,
                        "Missing guide entry "+tile.name);
                Press(sheet+"Guide/Close");
                SessionState.SetInt(CottagePlay,2);
            }
            catch(Exception e){Debug.LogException(e);}
            finally{EditorApplication.ExitPlaymode();}
        }
    }
}
