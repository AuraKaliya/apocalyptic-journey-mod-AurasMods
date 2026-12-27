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
using Sample=Aura.Gui.Preview.SolarPreparationPreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string SolarPlay="Aura.GUI.SolarPreparation.Check";
        [InitializeOnLoadMethod]
        static void ResumeSolarChecks()
        {
            if(!Application.isBatchMode)return;
            EditorApplication.playModeStateChanged+=state=>{
                if(SessionState.GetInt(SolarPlay,0)==0)return;
                if(state==PlayModeStateChange.EnteredPlayMode)EditorApplication.delayCall+=CheckSolar;
                if(state!=PlayModeStateChange.EnteredEditMode)return;
                bool ok=SessionState.GetInt(SolarPlay,0)==2;
                SessionState.EraseInt(SolarPlay);
                if(ok)Debug.Log("[LibraryGUI] SolarPreparation PASS - preview, selection, thresholds, modal, resume, review and recovery");
                EditorApplication.Exit(ok?0:1);
            };
        }
        static void CheckSolar()
        {
            try
            {
                var demo=Object.FindFirstObjectByType<SolarPreparationPreview>();
                var camera=new GameObject("Solar pointer camera").AddComponent<Camera>();
                camera.orthographic=true;camera.orthographicSize=Screen.height*.5f;camera.transform.position=Vector3.back*100;
                var canvas=demo.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=100;
                demo.Draw(Sample.Partial);
                var r=demo.window;
                void Require(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
                string Read(string path)=>r.Find(path).GetComponentInChildren<Text>(true).text;
                bool Active(string path)=>r.Find(path).gameObject.activeInHierarchy;
                bool Enabled(string path)=>Active(path)&&r.Find(path).GetComponent<Button>().IsInteractable();
                void Press(string path,bool right=false)
                {
                    Canvas.ForceUpdateCanvases();camera.Render();
                    var target=(RectTransform)(path=="ResumeButton"?demo.transform:r).Find(path);
                    Require(target&&target.gameObject.activeInHierarchy,"Inactive "+path);
                    var p=RectTransformUtility.WorldToScreenPoint(camera,target.TransformPoint(target.rect.center));
                    var e=new PointerEventData(EventSystem.current){position=p,
                        button=right?PointerEventData.InputButton.Right:PointerEventData.InputButton.Left};
                    var hits=new List<RaycastResult>();EventSystem.current.RaycastAll(e,hits);
                    var hit=hits.FirstOrDefault().gameObject;
                    Require(hit,"No hit at "+path+" "+p);
                    var b=ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
                    Require(b==target.gameObject,path+" intercepted by "+hit.name);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerDownHandler);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerUpHandler);
                    ExecuteEvents.Execute(b,e,ExecuteEvents.pointerClickHandler);
                }
                void Frozen()
                {
                    Require(demo.Step==3&&!Active("Footer/Back")&&!Enabled("Header/Step0")
                        &&!Active("Review/Deck/Edit")&&!Active("Review/Blessings/Edit")&&!Active("Review/Origins/Edit"),"Editable during submission");
                }
                const string next="Footer/Next",row="Origins/Distribution/Row0/",bonus="Origins/Distribution/Rewards/Bonus2/Condition";
                const string solar="Terrias_terrias_cardpack_solar_ember_crown_canopy",picker="PackPicker/Dialog/";
                const string total="Deck/Pages/Total",source="Deck/Pack",basket="Deck/Selection/Row0/Info/Name";
                var input=r.Find("Deck/Search").GetComponent<InputField>();
                demo.Draw(Sample.Review,Array.Empty<string>());
                Require(demo.Step==0&&demo.Cards==7&&!Enabled(next)&&Read(total)=="共 20 种卡牌","Incomplete draft accepted");
                demo.Draw(Sample.Empty,new[]{solar,solar,"cardpack_1","cardpack_1","missing-pack"});
                Require(Read(total)=="共 25 种卡牌","Duplicate or unavailable pack");
                input.text="招架";Require(Active("Deck/Empty"),"Unselected pack offered");
                input.text="圣疗术";Press("Deck/Card0");
                Require(demo.Cards==1&&Read(basket)=="圣疗术","Unable to select a prepared card");
                Press("Deck/Search/Clear");Press(source);
                Require(Active("PackPicker")&&!Enabled("Header/Close")&&!Active(picker+"Item3"),"Pack picker isolation");
                Press(picker+"Item1");
                Require(Read(total)=="共 20 种卡牌"&&Read(basket)=="圣疗术","Filtering changed draft");
                Press("Deck/Card0");Require(demo.Cards==2,"Mixed deck");
                Press("Deck/Selection/Row1/Info");Require(Read("Detail/Dialog/Kind").StartsWith("基础卡包"),"Incorrect origin");
                Press("Detail/Dialog/Close");Press(source);Press(picker+"Item0");
                Require(demo.Cards==2&&Read(total)=="共 25 种卡牌","All packs changed draft");
                demo.Draw(Sample.Partial);
                Require(demo.Cards==5&&!Enabled(next),"Partial deck");
                Press("Deck/Card0");Require(demo.Cards==6,"Add card");
                Press("Deck/Selection/Row0/Minus");Require(demo.Cards==5,"Remove card");
                Press("Deck/Pages/Next");Require(Read("Deck/Pages/Number")=="2 / 4","Next page");
                Press(source);
                for(int i=0;i<8;i++)Require(r.Find(picker+"Item"+i+"/Cover").GetComponent<Image>().sprite,"Missing cover "+i);
                Press(picker+"Item2");
                Require(Read(source+"/Label")=="基础卡包"&&Read(total)=="共 5 种卡牌","Source filter");
                Press("Deck/Costs/Item1");input.text="圣疗术";
                Require(Read(total)=="共 1 种卡牌"&&Read("Deck/Card0/Name")=="圣疗术","Combined filters");
                Press(source);Press(picker+"Item1");
                Require(Active("Deck/Empty")&&input.text=="圣疗术"&&demo.Cards==5,"Filter reset draft or search");
                Press(source);Press(picker+"Item0");Press("Deck/Search/Clear");
                Press("Deck/Costs/Item1");Require(!Active("Deck/Pages/Next")&&Read("Deck/Card0/Cost")=="0","Cost filter");
                Press("Deck/Costs/Item0");
                input.text="星火";Require(Active("Deck/Card0")&&!Active("Deck/Card1"),"Filter");
                input.text="无匹配";Require(Active("Deck/Empty")&&!Active("Deck/Card0"),"Empty result");
                Press("Deck/Search/Clear");Require(Active("Deck/Card1")&&input.text=="","Clear");
                Press("Deck/Card0",true);
                Require(Active("Detail")&&!Enabled("Header/Close")&&demo.Cards==5,"Modal isolation");
                Press("Detail/Dialog/Close");
                Require(Enabled("Header/Close")&&EventSystem.current.currentSelectedGameObject==r.Find("Deck/Card0").gameObject,"Modal focus");
                Press("Header/Close");Press("ResumeButton");
                Require(Active("Deck")&&demo.Cards==5,"Collapsed draft");
                demo.Draw(Sample.Deck);
                Require(demo.Cards==11&&!Enabled("Deck/Selection/Row0/Plus"),"Deck limit");
                Press(next);Press(row+"Minus");
                Require(demo.Points==49&&!Enabled(next)&&Read(bonus).Contains("未达到"),"Missed threshold");
                Press(row+"More");
                Require(demo.Points==50&&Enabled(next)&&Read(bonus).Contains("已达到"),"Clamped increment");
                Press("Footer/Back");Require(demo.Step==0&&demo.Points==50,"Back lost points");
                Press(next);Press(next);
                Press("Blessings/Selection/Tier0/Slot0");
                Require(demo.Gifts==14&&!Enabled(next),"Lost blessing budget");
                Press("Blessings/Tiers/Item3");
                Require(Read("Footer/Tip").Contains("本阶已满")&&!Enabled(next),"Stale tier hint");
                Press("Blessings/Tiers/Item0");Press("Blessings/Gift0");
                Require(demo.Gifts==15&&Enabled(next),"Return to blessing tier");
                Press("Blessings/Gift1",true);
                Require(Active("Detail")&&Read("Detail/Dialog/Title")=="月亮"&&!Enabled(next),"Blessing detail");
                Press("Detail/Dialog/Close");
                Press(next);Press("Review/Deck/Edit");
                Require(demo.Step==0&&demo.Cards==11&&demo.Gifts==15,"Edit from review");
                Press("Header/Step3");Press(next);Frozen();
                Require(!Enabled(next),"Duplicate submission");
                demo.Draw(Sample.Recovery);Frozen();
                Press("Header/Close");Press("ResumeButton");Frozen();
                Require(Enabled(next)&&Read(next+"/Label")=="查询结果","Lost query");
                Press(next);Frozen();Require(!Enabled(next),"Query did not wait");
                demo.Draw(Sample.Threshold);Press("Origins/Distribution/Reset");
                Require(demo.Points==0&&!Enabled(next)&&demo.Cards==11&&demo.Gifts==15,"Reset scope");
                SessionState.SetInt(SolarPlay,2);
            }
            catch(Exception e){Debug.LogException(e);}
            finally{EditorApplication.ExitPlaymode();}
        }
    }
}
