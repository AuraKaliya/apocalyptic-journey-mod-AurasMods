using System;
using System.IO;
using System.Linq;
using Aura.Gui.Preview;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;
using View=Aura.Gui.Preview.EndlessAbyssPreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        internal static partial class Abyss
        {
            internal static void Prepare()
            {
                var master=Make();
                if(File.Exists(Scene))return;
                var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                var camera=new GameObject("PreviewCamera").AddComponent<Camera>();
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color32(9,6,22,255);
                camera.cullingMask=0;
                var host=new GameObject("EndlessAbyssPreview",typeof(RectTransform),typeof(Canvas),
                    typeof(CanvasScaler),typeof(GraphicRaycaster)){layer=5};
                host.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                var scale=host.GetComponent<CanvasScaler>();
                scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scale.referenceResolution=new Vector2(1600,900);
                scale.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                var view=host.AddComponent<EndlessAbyssPreview>();
                view.master=master;
                view.examples=AssetDatabase.LoadAssetAtPath<TextAsset>(Data);
                new GameObject("EventSystem",typeof(EventSystem),typeof(StandaloneInputModule));
                if(!EditorSceneManager.SaveScene(scene,Scene))throw new IOException(Scene);
                AssetDatabase.SaveAssets();
            }
        }

        [MenuItem("Aura/GUI/无尽深渊")]
        public static void OpenEndlessAbyss()
        {
            if(EditorApplication.isPlaying||!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Abyss.Prepare();
            EditorSceneManager.OpenScene(Abyss.Scene,OpenSceneMode.Single);
            Selection.activeGameObject=Object.FindFirstObjectByType<EndlessAbyssPreview>().gameObject;
            EditorApplication.ExecuteMenuItem("Window/General/Game");
        }

        public static void PreviewEndlessAbyss()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Aura/GUI/无尽深渊 in the editor.");
            AbyssSpriteImporter.Verify();
            Abyss.Prepare();
            EditorSceneManager.OpenScene(Abyss.Scene,OpenSceneMode.Single);
            var demo=Object.FindFirstObjectByType<EndlessAbyssPreview>();
            if(!demo||!demo.master||!demo.examples)throw new InvalidDataException(Abyss.Scene);
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab",new[]{Abyss.Folder.TrimEnd('/')}))
            {
                var piece=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if(piece.activeSelf||piece.GetComponentsInChildren<TMP_Text>(true).Any(t=>t.font)||
                    piece.GetComponentsInChildren<Button>(true).Any(b=>b.onClick.GetPersistentEventCount()!=0)||
                    piece.GetComponentsInChildren<EventTrigger>(true).Length!=0)
                    throw new InvalidDataException("Unexpected active root, font or persistent listener in "+piece.name);
            }
            var canvas=demo.GetComponent<Canvas>();
            demo.GetComponent<CanvasScaler>().enabled=false;
            string directory="EndlessAbyss/Unity/";
            Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui",directory)));
            void Capture(View view,int w=1600,int h=900)
            {
                var output=directory+view+(w==1600&&h==900?"":"-"+w+"x"+h);
                Render(canvas,w,h,output,()=>{
                    canvas.scaleFactor=Mathf.Min(w/1600f,h/900f);
                    demo.Draw(view);
                });
            }
            foreach(View view in Enum.GetValues(typeof(View)))Capture(view);
            var sizes=new[]{View.Map,View.Shock,View.Opening,View.Milestone,View.Relic,View.Purify,View.Evacuate};
            foreach(View view in sizes)
            {
                Capture(view,1920,1080);
                Capture(view,1280,720);
                Capture(view,1024,768);
                Capture(view,2520,1080);
            }
            CaptureAbyssPanel(canvas,demo);
            WriteAbyssAlbum(directory,sizes);
            Debug.Log("[LibraryGUI] EndlessAbyss local stage="+demo.HasStage);
            EditorSceneManager.OpenScene(Abyss.Scene,OpenSceneMode.Single);
            SessionState.SetInt(AbyssPlay,1);
            EditorApplication.EnterPlaymode();
        }

        static void WriteAbyssAlbum(string directory,View[] sizes)
        {
            var source=Path.Combine(Application.dataPath,"../../Terrias/GUI/Masters/EndlessAbyss/UnityAlbum.html");
            var output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui",directory));
            var content=new System.Text.StringBuilder();
            var included=new System.Collections.Generic.HashSet<View>();
            void Group(string title,params View[] views)
            {
                content.AppendLine("<optgroup label=\""+title+"\">");
                foreach(var view in views)
                {
                    if(!included.Add(view)||!File.Exists(Path.Combine(output,view+".png")))
                        throw new InvalidDataException("Check album sample "+view);
                    var field=typeof(View).GetField(view.ToString());
                    var label=(InspectorNameAttribute)Attribute.GetCustomAttribute(field,typeof(InspectorNameAttribute));
                    content.AppendLine("<option value=\""+view+"\""+(sizes.Contains(view)?" data-sizes":"")+">"+
                        System.Net.WebUtility.HtmlEncode(label.displayName)+"</option>");
                }
                content.AppendLine("</optgroup>");
            }
            Group("首图",View.Opening,View.OpeningChosen,View.ThemePreview,View.AcademyOnly,View.Guide,View.Ritual,View.WaitingStart);
            Group("地图与震荡",View.Map,View.Arrival,View.Shock,View.Partial,View.Refreshed,View.Guest,View.MissingTargets,View.CrossFloor,View.Complete);
            Group("里程碑",View.Milestone,View.EtchingOffer,View.Visitor,View.VisitorReceipt,View.FloorSeven,View.Pending,View.Unavailable);
            Group("指定实物",View.Relic,View.RelicInfo,View.Purify,View.CardInfo,View.Etching,View.Invalidated);
            Group("等待与撤离",View.Receipt,View.WaitingReward,View.WaitingMap,View.Evacuate,View.ExitGuest,View.Settling);
            if(included.Count!=Enum.GetValues(typeof(View)).Length)throw new InvalidDataException("Missing abyss album entry");
            File.WriteAllText(Path.Combine(output,"index.html"),File.ReadAllText(source).Replace("{{Options}}",content.ToString()));
        }
    }
}
