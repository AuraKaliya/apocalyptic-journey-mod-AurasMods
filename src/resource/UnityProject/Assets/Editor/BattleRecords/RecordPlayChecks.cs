using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Gui.Preview;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string RecordTest="Aura.GUI.BattleRecords.Check";
        [InitializeOnLoadMethod]
        static void ResumeRecordChecks()
        {
            if(!Application.isBatchMode)return;
            EditorApplication.playModeStateChanged+=state=>
            {
                if(SessionState.GetInt(RecordTest,0)==0)return;
                if(state==PlayModeStateChange.EnteredPlayMode)EditorApplication.delayCall+=PlayRecords;
                if(state!=PlayModeStateChange.EnteredEditMode)return;
                bool ok=SessionState.GetInt(RecordTest,0)==2;
                SessionState.EraseInt(RecordTest);
                if(ok)Debug.Log("[LibraryGUI] BattleRecords PASS - masters, camera renders, pointer, replay and navigation");
                EditorApplication.Exit(ok?0:1);
            };
        }
        static void PlayRecords()
        {
            try
            {
                var demo=UnityEngine.Object.FindFirstObjectByType<BattleRecordsPreview>();
                var cam=new GameObject("Pointer camera").AddComponent<Camera>();
                cam.orthographic=true;cam.orthographicSize=Screen.height*.5f;
                cam.transform.position=Vector3.back*100;
                var canvas=demo.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=cam;canvas.planeDistance=100;
                demo.Draw(BattleRecordsPreview.Sample.PlayerDpt);
                var root=demo.window;
                void Expect(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
                string Read(string key)=>root.Find(key).GetComponentInChildren<Text>().text;
                void Tap(string key)
                {
                    Canvas.ForceUpdateCanvases();cam.Render();
                    var target=(RectTransform)root.Find(key);
                    var point=RectTransformUtility.WorldToScreenPoint(cam,target.TransformPoint(target.rect.center));
                    var system=EventSystem.current;
                    var e=new PointerEventData(system){position=point,button=PointerEventData.InputButton.Left};
                    var hits=new List<RaycastResult>();system.RaycastAll(e,hits);
                    var hit=hits.FirstOrDefault().gameObject;
                    Expect(hit&&ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit)==target.gameObject,key+" intercepted by "+hit);
                    ExecuteEvents.Execute(target.gameObject,e,ExecuteEvents.pointerClickHandler);
                }
                const string d="Journal/Dpt/",p="Replay/Playback/",j="Journal/Adventure/";
                Expect(Read(d+"Summary/Value0")=="327.0"&&Read(d+"Summary/Value1")=="4,578","Adventure DPT scope");
                Tap(d+"Standings/Roles");Tap(d+"Standings/Row1");
                Expect(Read(d+"Detail/Hero/Role")=="阿黛拉","Player and role selection");
                foreach(var slot in new[]{"Summary/Peak","Detail/Metric2","Detail/Card0","Detail/Chart/Turn0"})
                    Expect(!root.Find(d+slot).GetComponent<Button>(),"Read-only statistic is interactive "+slot);
                Tap("Journal/Header/Tab2");Tap(p+"Peak");Tap(p+"Previous");
                Expect(Read(p+"Clock").StartsWith("00:38"),"Previous action");
                Tap(p+"Next");Tap(p+"Review");
                Expect(Read("Replay/Review/Result").Contains("844 → 484"),"Hit breakdown");
                Tap("Replay/Review/Move0");Tap("Replay/Review/Collapse");Tap(p+"Peak");
                Tap(p+"Hide");
                Expect(!root.Find(p+"Time").gameObject.activeInHierarchy,"Timeline remained visible");
                Tap("Replay/Reveal");Tap(p+"Speed");Tap(p+"Play");
                Expect(Read(p+"Play/Label")=="Ⅱ","Playback did not start");
                Tap(p+"Play");
                var slider=root.Find(p+"Time").GetComponent<Slider>();
                slider.value=41;
                Canvas.ForceUpdateCanvases();
                Expect(Mathf.Abs(slider.fillRect.rect.width-1506f*41/62)<2&&slider.fillRect.rect.height<=7,"Timeline fill outside track");
                Tap("Replay/Menu/Battle");Tap("Dialog/Panel/Choices/Viewport/Content/Row0");
                Expect(Read(p+"Clock").StartsWith("00:00"),"Battle switch should rewind");
                slider.value=slider.maxValue;
                Expect(Read("Replay/Round")=="战斗胜利","Playback missed end");
                Tap(p+"Play");Tap(p+"Play");Expect(slider.value==0,"Playback did not restart");
                Tap("Replay/Menu/Back");
                Expect(Read(d+"Detail/Hero/Role")=="阿黛拉","Return from replay changed member");
                Tap(d+"Scope/Battle1");
                Expect(!root.Find("Dialog").gameObject.activeInHierarchy&&!root.Find("Replay").gameObject.activeInHierarchy,
                    "Selecting a battle opened a popup or player");
                Tap(d+"Scope/Archive");
                const string entry=j+"Events/Viewport/Content/Entry0/";
                foreach(int filter in new[]{3,2})
                {
                    Tap(j+"Filter"+filter);
                    var first=root.Find(entry+"Icon");
                    Expect(first.Find(filter==3?"Relic":"Card").gameObject.activeInHierarchy,"Wrong journal marker");
                    foreach(string key in new[]{"Stats","Open"})
                    {
                        var command=root.Find(entry+key).GetComponent<Button>();
                        Expect(!command.gameObject.activeSelf&&!command.interactable,"Non-battle command survived row reuse");
                        command.onClick.Invoke();
                        Expect(!root.Find("Dialog").gameObject.activeSelf&&root.Find(j+"Events").gameObject.activeInHierarchy,"Stale journal action");
                    }
                    Expect(Read(entry+"Summary").Contains("→"),"Missing inline gain");
                }
                Tap(j+"Filter4");
                Expect(!root.Find(j+"Growth").GetComponentsInChildren<Button>(true).Any(),"Item details should be passive");
                Expect(Read(j+"Growth/Group1/Pick2/Name")=="飞鸟衔来的花冠","Missing growth record");
                Tap(j+"Filter1");Tap(j+"Events/Viewport/Content/Entry0/Open");
                Expect(Read("Replay/Menu/Back/Label")=="返回场次","Replay opened from wrong page");
                Tap("Replay/Menu/Back");
                Expect(Read(j+"Events/Viewport/Content/Entry1/Name")=="黑桃骑士","Timeline filter lost");
                Tap(j+"Filter0");
                var log=root.Find(j+"Events").GetComponent<ScrollRect>();
                log.verticalNormalizedPosition=0;
                Tap(j+"Events/Viewport/Content/Entry9/Open");Tap("Replay/Menu/Back");
                Expect(log.verticalNormalizedPosition<.01f,"Journal scroll position lost");
                Tap(j+"Run1");Tap("Journal/Header/Tab0");Expect(Read(d+"Summary/Value1")=="372","Another run leaked into solo stats");
                Tap("Journal/Header/Tab2");Expect(root.Find("Journal/Empty").gameObject.activeInHierarchy,"Missing stats-only view");
                // Seek in replay through a teammate's hit and the local cast.
                demo.Draw(BattleRecordsPreview.Sample.PlayerDpt);
                Tap(d+"Scope/Battle3");Tap(d+"Standings/Row1");Tap("Journal/Header/Tab2");slider.value=29;
                const string hand="Replay/Hand/",review="Replay/Review/";
                string[] Cards()=>Enumerable.Range(0,6).Select(i=>hand+"Card"+i)
                    .Where(key=>root.Find(key).gameObject.activeInHierarchy).Select(key=>Read(key+"/Name")).ToArray();
                Expect(Read("Replay/Cast/Name")=="月见　伤害与破盾"&&Read("Replay/Hit/Amount")=="−121"&&Read(p+"Clock").StartsWith("00:29"),
                    "Wrong teammate peak: "+Read("Replay/Cast/Name")+" "+Read(p+"Clock"));
                slider.value=44;
                Expect(Read("Replay/Cast/Name")=="月见　造成伤害"&&Read("Replay/Hit/Amount")=="−93","Private card in public effect");
                Expect(Read("Replay/Player/Health")=="112 / 148"&&Read(hand+"Energy/Cost")=="1 / 3","Player HUD followed the attacker");
                var mine=Cards();
                Expect(mine.SequenceEqual(new[]{"法杖敲头","魔能屏障","覆灭雷枪","魔能电池"}),"Teammate replaced local hand");
                Tap(hand+"Card0");Expect(Read("Dialog/Panel/Heading/Label")=="法杖敲头","Wrong card details");
                Tap("Dialog/Panel/Close");
                Tap(p+"Review");
                Expect(Read(review+"Move2/Name")=="造成伤害"&&!root.Find(review+"Move3").gameObject.activeSelf,
                    "Unplayed or private teammate card in round log");
                Tap(review+"Move1");
                Expect(!root.Find(review+"Move2").gameObject.activeSelf&&Read(review+"Action").Contains("元素爆发"),"Seek reveals future move");
                Tap(review+"Collapse");
                Expect(Cards().Contains("元素爆发"),"Missing local cast after rewind");
                slider.value=42;Expect(Cards().SequenceEqual(mine),"Hand snapshot ignored between actions");
                slider.value=47;Expect(Cards().SequenceEqual(mine)&&Read(hand+"Energy/Cost")=="1 / 3","Ally affected private state");
                Tap("Replay/Menu/Back");Expect(Read(d+"Detail/Hero/Role")=="阿黛拉","Replay lost selected statistic");
                demo.Draw(BattleRecordsPreview.Sample.SecondSeat);
                Expect(Read("Replay/Player/Health")=="180 / 180"&&Read("Replay/Field/Ally1/Name").Contains("我"),"Seat zero owns HUD");
                Expect(Cards().SequenceEqual(new[]{"防御姿态","空间斩","无我一击","法杖敲头"}),"Seat zero owns hand");
                var source=demo.examples;
                foreach(string replacement in new[]{"yuejian",""})
                {
                    var sample=new TextAsset(source.text.Replace("\"owner\": \"qinghe\"","\"owner\": \""+replacement+"\""));
                    try
                    {
                        demo.examples=sample;
                        demo.Draw(BattleRecordsPreview.Sample.TeammateEffect);
                        Expect(!root.Find("Replay/Hand").gameObject.activeSelf&&Cards().Length==0,"Unknown or foreign hand exposed");
                        Tap(p+"Hide");Tap("Replay/Reveal");Tap(p+"Previous");
                        Expect(!root.Find("Replay/Hand").gameObject.activeSelf,"Revealing controls exposed a hand");
                    }
                    finally{demo.examples=source;UnityEngine.Object.DestroyImmediate(sample);}
                }
                var foreign=new TextAsset(source.text.Replace("\"viewer\": \"qinghe\"","\"viewer\": \"yuejian\"")
                    .Replace("\"owner\": \"qinghe\"","\"owner\": \"yuejian\""));
                try
                {
                    demo.examples=foreign;
                    demo.Draw(BattleRecordsPreview.Sample.Playback);
                    Expect(!root.Find("Replay").gameObject.activeInHierarchy&&Read("Journal/Empty/Headline")=="缺少本人视角的回放",
                        "A foreign recording was allowed to change the local profile");
                }
                finally{demo.examples=source;UnityEngine.Object.DestroyImmediate(foreign);}
                SessionState.SetInt(RecordTest,2);
            }
            catch(Exception error){Debug.LogException(error);}
            finally{EditorApplication.ExitPlaymode();}
        }
    }
}
