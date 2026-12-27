using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
#pragma warning disable 649
        [Serializable] sealed class DialogReading
        {
            public string Label;
            public int Before,After;
            public ConversationSheet.Mark Icon;
        }
        [Serializable] sealed class DialogItem
        {
            public string Text,Key,Action,ObjectKey,ObjectName,ObjectDetail,Subject,Detail;
            public bool Own,Dim;
            public ConversationSheet.Mark Icon;
            public DialogReading[] Readings;
            public ConversationSheet.Item Copy()=>new ConversationSheet.Item(Text,Key,Action,Own,Dim).WithObject(ObjectKey,ObjectName,ObjectDetail)
                .WithIcon(Icon).WithDetail(Detail).WithReadings(Readings.Select(r=>new ConversationSheet.Reading(r.Label,r.Before,r.After,r.Icon)),Subject);
        }
        [Serializable] sealed class DialogData
        {
            public string Thread,Title,Status,Alert,Draft,Placeholder,Submit;
            public bool Open,Menu,Editable;
            public DialogItem[] Lines,Actions;
            public ConversationSheet Build(bool open)=>new ConversationSheet(Thread,Title,Status,Alert,open,Draft,
                Placeholder,Submit,Lines.Select(x=>x.Copy()),Actions.Select(x=>x.Copy()),Menu,Editable);
        }
#pragma warning restore 649
        // Feed the production surface the isolated player's registered HUD, never a live save.
        public static void PreviewConversation()
        {
            var path=Path.Combine(Output,"TacticalConversation.json");
            var data=JsonUtility.FromJson<DialogData>(File.ReadAllText(path));
            var hint=JsonUtility.FromJson<DialogData>(File.ReadAllText(Path.Combine(Output,"TacticalBoundHint.json")));
            var expanded=JsonUtility.FromJson<DialogData>(File.ReadAllText(Path.Combine(Output,"TacticalConversationSteps.json")));
            var reference=JsonUtility.FromJson<DialogData>(File.ReadAllText(Path.Combine(Output,"TacticalReference.json")));
            var plan=JsonUtility.FromJson<DialogData>(File.ReadAllText(Path.Combine(Output,"TacticalPlan.json")));
            var comparison=JsonUtility.FromJson<DialogData>(File.ReadAllText(Path.Combine(Output,"TacticalComparison.json")));
            DialogData Sample(string name)=>JsonUtility.FromJson<DialogData>(File.ReadAllText(Path.Combine(Output,name+".json")));
            var alternatives=Sample("TacticalAlternatives");
            var pendingComparison=Sample("TacticalComparing");
            var adopted=Sample("TacticalPreferred");
            var options=JsonUtility.FromJson<DialogData>(File.ReadAllText(Path.Combine(Output,"TacticalConversationOptions.json")));
            if(!options.Open||!options.Menu||options.Editable||options.Lines.Length==0)throw new InvalidDataException("Missing battle options");
            if(!data.Open||data.Lines.Length<4)throw new InvalidDataException("Missing battle consultation transcript");
            var scene=EditorSceneManager.NewPreviewScene();
            var font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"},36);
            var field=new Texture2D(2,2);
            try
            {
                var camera=new GameObject("DialogCamera").AddComponent<Camera>();
                SceneManager.MoveGameObjectToScene(camera.gameObject,scene);
                camera.scene=scene;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color32(31,24,51,255);
                camera.orthographic=true;camera.transform.position=Vector3.back*100;
                var canvas=new GameObject("DialogCanvas",typeof(RectTransform),typeof(Canvas)).GetComponent<Canvas>();
                SceneManager.MoveGameObjectToScene(canvas.gameObject,scene);
                canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=100;
                var art=Path.Combine(Output,"GameShowcase-Field1.png");
                if(File.Exists(art)&&field.LoadImage(File.ReadAllBytes(art)))
                {
                    var layer=SceneSurface.Child(canvas.transform,"EditorBackdrop");
                    layer.anchorMin=Vector2.zero;layer.anchorMax=Vector2.one;layer.offsetMax=layer.offsetMin=Vector2.zero;
                    var image=layer.gameObject.AddComponent<RawImage>();image.texture=field;image.raycastTarget=false;
                }
                var parent=SceneSurface.Child(canvas.transform,"BattleHUD");
                parent.anchorMin=Vector2.zero;parent.anchorMax=Vector2.one;parent.offsetMin=parent.offsetMax=Vector2.zero;
                void Test(int width,int height,Vector4 pos,string suffix)
                {
                    var target=RenderTexture.GetTemporary(width,height,24);
                    camera.targetTexture=target;camera.orthographicSize=height*.5f;
                    camera.Render();Canvas.ForceUpdateCanvases();
                    string action="";
                    var view=ConversationSurface.Create(parent,null,(k,v)=>action=k,pos,null,font);
                    try
                    {
                        view.Bind(data.Build(true));
                        var panel=(RectTransform)view.transform.Find("Panel");
                        var strip=panel.Find("Actions");
                        var content=(RectTransform)panel.Find("Messages/Thread");
                        var port=(RectTransform)content.parent;
                        if(strip.childCount!=data.Actions.Length||content.childCount!=data.Lines.Length)throw new InvalidOperationException("Missing conversation items");
                        var first=strip.GetChild(0).GetComponent<Button>();first.onClick.Invoke();
                        if(action!=data.Actions[0].Key)throw new InvalidOperationException("Missing button action");
                        var scroll=port.GetComponent<ScrollRect>();
                        scroll.verticalNormalizedPosition=1;
                        view.Bind(data.Build(true));
                        if(scroll.verticalNormalizedPosition<.99f||strip.GetChild(0)!=first.transform)
                            throw new InvalidOperationException("Refresh reset scroll or rebuilt controls");
                        scroll.verticalNormalizedPosition=0;
                        void Snapshot(string label,Texture2D pixels)
                        {
                            var crop=new Texture2D(Mathf.RoundToInt(panel.rect.width)+16,Mathf.RoundToInt(panel.rect.height)+16);
                            try
                            {
                                crop.SetPixels(pixels.GetPixels(Mathf.RoundToInt(panel.anchoredPosition.x)-8,
                                    height+Mathf.RoundToInt(panel.anchoredPosition.y)-crop.height+8,crop.width,crop.height));
                                crop.Apply();
                                File.WriteAllBytes(Path.Combine(Output,"TacticalConversation"+suffix+label+".png"),crop.EncodeToPNG());
                            }
                            finally{Object.DestroyImmediate(crop);}
                        }
                        Render(camera,canvas,"TacticalConversation"+suffix,width,height,pixels=>
                        {
                            var desired=ConversationSurface.FirstPlacement(new Vector2(width,height));
                            float expectedX=8+(width-16-desired.z)*desired.x,expectedY=8+(height-16-desired.w)*desired.y;
                            if(Mathf.Abs(panel.anchoredPosition.x-expectedX)>1||Mathf.Abs(-panel.anchoredPosition.y-expectedY)>1||
                                Mathf.Abs(panel.rect.height-desired.w)>1)throw new InvalidOperationException("Misplaced conversation "+panel.anchoredPosition+" / "+panel.rect);
                            // The original shield is just left of the character. Also leave the heart and skill accessible.
                            if(panel.anchoredPosition.x+panel.rect.width>width*.295f||panel.anchoredPosition.x<width*.044f||
                                -panel.anchoredPosition.y+panel.rect.height>height*.795f)
                                throw new InvalidOperationException("Conversation overlaps the player's combat controls.");
                            if(panel.anchoredPosition.x<0||panel.anchoredPosition.x+panel.rect.width>width||
                                -panel.anchoredPosition.y+panel.rect.height>height||port.rect.height<=120||-panel.anchoredPosition.y<height*.26f||-panel.anchoredPosition.y+panel.rect.height>height*.82f)
                                throw new InvalidOperationException("Conversation escaped bounds.");
                            if(!panel.Find("ScrollPosition").gameObject.activeSelf||!panel.Find("Compose").gameObject.activeSelf)
                                throw new InvalidOperationException("Missing scroll position or composer in a long chat");
                            Snapshot("-Detail",pixels);
                            var reply=(RectTransform)content.GetChild(content.childCount-1);
                            var question=(RectTransform)content.GetChild(content.childCount-2);
                            float top=-question.anchoredPosition.y-content.anchoredPosition.y;
                            if(top<-.5f||question.rect.width>=port.rect.width*.88f||
                                reply.rect.height-reply.anchoredPosition.y-content.anchoredPosition.y>port.rect.height+1)
                                throw new InvalidOperationException($"Latest exchange clipped or question stretched. Top {top}, question width {question.rect.width}, viewport {port.rect}.");
                            var metrics=reply.GetComponentsInChildren<Text>().Where(t=>t.name=="Value").ToArray();
                            if(metrics.Length!=2||reply.Find("Subject")?.GetComponent<Text>().text!="自身"||
                                Mathf.Abs(metrics[0].transform.parent.position.y-metrics[1].transform.parent.position.y)>1)
                                throw new InvalidOperationException("Missing or wrapped forecast readings.");
                            if(panel.Find("Compose/Viewport").GetComponent<RectTransform>().rect.width<160)
                                throw new InvalidOperationException("No input room beside Send.");
                            foreach(var t in content.GetComponentsInChildren<Text>(true))
                                if(t.name=="Message"&&t.preferredHeight>t.rectTransform.rect.height+1)throw new InvalidOperationException("Message clipped");
                        });
                        var chip=data.Lines.Last(row=>!string.IsNullOrEmpty(row.ObjectKey));
                        var objectButton=content.GetComponentsInChildren<Button>().Single(b=>b.name==chip.ObjectKey);
                        objectButton.onClick.Invoke();
                        if(action!=chip.ObjectKey)throw new InvalidOperationException("Card action did not dispatch.");
                        foreach(var listener in objectButton.GetComponents<UnityEngine.EventSystems.IPointerEnterHandler>())listener.OnPointerEnter(new UnityEngine.EventSystems.PointerEventData(null));
                        if(!panel.Find("CardInfo").gameObject.activeSelf)throw new InvalidOperationException("Card tip missing.");
                        foreach(var listener in objectButton.GetComponents<UnityEngine.EventSystems.IPointerExitHandler>())listener.OnPointerExit(new UnityEngine.EventSystems.PointerEventData(null));
                        if(panel.Find("CardInfo").gameObject.activeSelf)throw new InvalidOperationException("Card tip stayed open.");
                        view.Bind(expanded.Build(true));
                        Render(camera,canvas,"",width,height,pixels=>
                        {
                            var last=(RectTransform)content.GetChild(content.childCount-1);
                            var detail=(RectTransform)last.Find("Details");
                            float firstLine=-last.anchoredPosition.y-content.anchoredPosition.y;
                            float detailStart=firstLine-detail.anchoredPosition.y;
                            if(detail.Find("Message").GetComponent<Text>().text.Contains("剩余 2 点魔能")!=true||
                                (port.rect.height>=260&&firstLine<-.5f)||detailStart<30||detailStart+84>port.rect.height)
                                throw new InvalidOperationException("Expanded details obscured the step or its collapse control.");
                            Snapshot("-Steps",pixels);
                        });
                        view.Bind(options.Build(true));
                        Render(camera,canvas,"TacticalOptions"+suffix,width,height,pixels=>
                        {
                            if(!panel.Find("Heading/Emblem/Book")||panel.Find("Heading/Portrait")||
                                content.Cast<Transform>().Count(r=>r.gameObject.activeSelf)!=options.Lines.Length)
                                throw new InvalidOperationException("Unexpected battle options or title emblem");
                            if(panel.Find("Compose").gameObject.activeSelf||panel.Find("Send").gameObject.activeSelf||
                                !strip.Find("Return")||content.rect.height>port.rect.height+1)
                                throw new InvalidOperationException($"Options must fit without duplicate input: {content.rect.height}/{port.rect.height}");
                            var rows=content.Cast<Transform>().Where(r=>r.gameObject.activeSelf).ToArray();
                            for(int i=0;i<rows.Length;i++)
                            {
                                action="";
                                rows[i].GetComponent<Button>().onClick.Invoke();
                                if(action!=options.Lines[i].Key)throw new InvalidOperationException("Option lost its action");
                            }
                            Snapshot("-Options",pixels);
                        });
                        view.Bind(reference.Build(true));
                        Render(camera,canvas,"TacticalReference"+suffix,width,height,pixels=>
                        {
                            foreach(var op in new[]{"Return","PickRef","AskRef","Locate"})
                            {
                                var label=strip.Find(op)?.GetComponentInChildren<Text>();
                                if(!label||label.preferredWidth>label.rectTransform.rect.width+1)
                                    throw new InvalidOperationException("Reference action clipped "+op);
                            }
                            foreach(var op in new[]{"List","WhatIf"})
                            {
                                int i=Array.FindIndex(reference.Lines,x=>x.Key==op);
                                if(i<0)throw new InvalidOperationException("Reference lost "+op);
                                var row=(RectTransform)content.GetChild(i);
                                if(-row.anchoredPosition.y+row.rect.height>port.rect.height+1)
                                    throw new InvalidOperationException("Reference action outside initial viewport "+op);
                                action="";row.GetComponent<Button>().onClick.Invoke();
                                if(action!=op)throw new InvalidOperationException("Reference action did not dispatch "+op);
                            }
                            Snapshot("-Reference",pixels);
                        });
                        view.Bind(plan.Build(true));
                        Render(camera,canvas,"TacticalPlan"+suffix,width,height,pixels=>
                        {
                            if(!strip.Find("Log")||!strip.Find("Compare")||!strip.Find("Return"))
                                throw new InvalidOperationException("Missing tactical plan navigation");
                            var resize=(RectTransform)panel.Find("Grip");
                            var log=(RectTransform)strip.Find("StartPilot");
                            foreach(var button in plan.Actions)
                            {
                                var label=strip.Find(button.Key)?.GetComponentInChildren<Text>();
                                if(!label||label.preferredWidth>label.rectTransform.rect.width+1)
                                    throw new InvalidOperationException("Plan action clipped "+button.Key);
                            }
                            var corners=new Vector3[4];
                            log.GetWorldCorners(corners);
                            if(resize.InverseTransformPoint(corners[2]).x>resize.rect.xMin)
                                throw new InvalidOperationException("Resize area overlaps the last tactical plan button.");
                        });
                        void CheckPrompt()
                        {
                            var text=panel.Find("Compose/Viewport/Placeholder").GetComponent<Text>();
                            if(text.preferredWidth>text.rectTransform.rect.width+1)
                                throw new InvalidOperationException("Tactical input prompt does not fit "+text.text);
                        }
                        view.Bind(Sample("TacticalFeedback").Build(true));
                        Render(camera,canvas,"TacticalFeedback"+suffix,width,height,pixels=>{CheckPrompt();Snapshot("-Feedback",pixels);});
                        view.Bind(alternatives.Build(true));
                        Render(camera,canvas,"TacticalAlternatives"+suffix,width,height,pixels=>Snapshot("-Alternatives",pixels));
                        view.Bind(pendingComparison.Build(true));
                        if(!pendingComparison.Lines.Any(line=>line.Text.Contains("正在核对")))throw new InvalidOperationException("Missing pending comparison");
                        view.Bind(comparison.Build(true));
                        Render(camera,canvas,"TacticalComparison"+suffix,width,height,pixels=>
                        {
                            if(content.anchoredPosition.y>1||!comparison.Lines.First().Text.Contains("备选首步"))
                                throw new InvalidOperationException("Comparison must open with the alternative and its target.");
                            foreach(var option in new[]{"Prefer","Options","Plan"})
                            {
                                var button=strip.Find(option);
                                var text=button?button.GetComponentInChildren<Text>():null;
                                if(!text||text.preferredWidth>text.rectTransform.rect.width+1)
                                    throw new InvalidOperationException("Comparison button clipped "+option);
                            }
                            Snapshot("-Comparison",pixels);
                        });
                        view.Bind(adopted.Build(true));
                        Render(camera,canvas,"TacticalPreferred"+suffix,width,height,pixels=>Snapshot("-Preferred",pixels));
                        view.Bind(hint.Build(true));
                        Render(camera,canvas,"TacticalBoundHint"+suffix,width,height,pixels=>
                        {
                            var scope=(RectTransform)panel.Find("Heading/Scope");
                            var fold=(RectTransform)panel.Find("Collapse");
                            if(-scope.anchoredPosition.y<fold.rect.height-fold.anchoredPosition.y||
                                scope.GetComponent<Text>().preferredWidth>scope.rect.width)
                                throw new InvalidOperationException("Model hint overlaps collapse or clips");
                            CheckPrompt();var ask=strip.Find("Suggest");
                            var label=ask?ask.GetComponentInChildren<Text>():null;
                            if(!label||label.text!="为什么"||label.preferredWidth>label.rectTransform.rect.width+1)
                                throw new InvalidOperationException("The local explanation action is missing or clipped");
                        });
                        view.Bind(data.Build(true));
                        panel.Find("Collapse").GetComponent<Button>().onClick.Invoke();
                        if(action!="Consult")throw new InvalidOperationException("Cannot collapse");
                        view.Bind(data.Build(false));
                        if(panel.gameObject.activeSelf||!view.transform.Find("Launch").gameObject.activeSelf)
                            throw new InvalidOperationException("Collapsed panel still active");
                        if(suffix=="")Render(camera,canvas,"TacticalConversation-Launch",width,height);
                        var hints=SceneSurface.Child(parent,"SampleAnchors");
                        hints.anchorMin=Vector2.zero;hints.anchorMax=Vector2.one;hints.offsetMin=hints.offsetMax=Vector2.zero;
                        try
                        {
                            // Positions of the example cards in the editor field backdrop, not runtime hit boxes.
                            float scale=width/1920f;
                            Vector2 Point(float x,float y)=>new Vector2(x-960,540-y)*scale;
                            GuidanceInk.Create(hints).Place(GuidanceInk.Face.Lead,1,Point(934,868),206*scale,scale,true);
                            GuidanceInk.Create(hints).Place(GuidanceInk.Face.Later,2,Point(1260,868),206*scale,scale,false);
                            GuidanceInk.Create(hints).Place(GuidanceInk.Face.Later,3,Point(606,868),206*scale,scale,false);
                            GuidanceInk.Create(hints).Place(GuidanceInk.Face.Target,1,Point(1326,643),190*scale,scale,false,Point(934,832));
                            Render(camera,canvas,"TacticalGuidance"+suffix,width,height,pixels=>
                            {
                                var badges=hints.GetComponentsInChildren<GuidanceInk>();
                                if(badges.Length!=4||badges.Any(i=>i.raycastTarget||i.canvasRenderer.cull))
                                    throw new InvalidOperationException("Missing markers or intercepted input");
                            });
                        }
                        finally{Object.DestroyImmediate(hints.gameObject);}
                    }
                    finally
                    {
                        camera.targetTexture=null;RenderTexture.ReleaseTemporary(target);Object.DestroyImmediate(view.gameObject);
                    }
                }
                Test(1920,1080,ConversationSurface.Default,"");
                Test(1280,720,ConversationSurface.Default,"-Narrow");
                Debug.Log("[Tactics] PASS production dialog; editor font "+font.name+"; field sample "+File.Exists(art));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);Object.DestroyImmediate(field);Object.DestroyImmediate(font);
            }
        }
    }
}
