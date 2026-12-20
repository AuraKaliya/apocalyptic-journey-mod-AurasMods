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
using View=Aura.Gui.Preview.BattleRecordsPreview.Sample;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Records
        {
            internal static void Seed()
            {
                if(!AssetDatabase.IsValidFolder(Dir.TrimEnd('/')))AssetDatabase.CreateFolder("Assets/AuraTools/GUI","BattleRecords");
                var master=Part("BattleRecords",Shell);
                if(File.Exists(Scene))return;
                var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                var camera=new GameObject("PreviewCamera").AddComponent<Camera>();
                camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Tint("080623");camera.cullingMask=0;
                var canvas=new GameObject("BattleRecordsPreview",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                canvas.layer=5;canvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                canvas.GetComponent<Canvas>().pixelPerfect=true;
                var scaler=canvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                scaler.referenceResolution=new Vector2(1600,900);
                var preview=canvas.AddComponent<BattleRecordsPreview>();
                preview.master=master;
                preview.examples=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Preview/BattleRecords/Samples.json");
                preview.sample=View.Playback;
                new GameObject("EventSystem",typeof(EventSystem),typeof(StandaloneInputModule));
                if(!EditorSceneManager.SaveScene(scene,Scene))throw new IOException(Scene);
                AssetDatabase.SaveAssets();
            }
        }
        [MenuItem("Aura/GUI/对局记录")]
        public static void OpenBattleRecords()
        {
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Records.Seed();
            EditorSceneManager.OpenScene(Records.Scene);
            Selection.activeGameObject=Object.FindFirstObjectByType<BattleRecordsPreview>().gameObject;
            EditorApplication.ExecuteMenuItem("Window/General/Game");
        }
        public static void ExportBattleRecords()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Build-Gui.ps1 -Task PreviewRecords");
            Records.Seed();
            EditorSceneManager.OpenScene(Records.Scene);
            var demo=Object.FindFirstObjectByType<BattleRecordsPreview>();
            if(!demo||!demo.master||!demo.examples)throw new InvalidDataException("Missing battle records scene inputs");
            foreach(var id in AssetDatabase.FindAssets("t:Prefab",new[]{Records.Dir.TrimEnd('/')}))
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(id));
                if(prefab.activeSelf||prefab.GetComponentsInChildren<Button>(true).Any(b=>b.onClick.GetPersistentEventCount()!=0)
                   ||prefab.GetComponentsInChildren<TMP_Text>(true).Any(t=>t.font)
                   ||prefab.GetComponentsInChildren<Slider>(true).Any(t=>t.onValueChanged.GetPersistentEventCount()!=0))
                    throw new InvalidDataException("Unexpected active root, listener or font in "+prefab.name);
            }
            var canvas=demo.GetComponent<Canvas>();
            demo.GetComponent<CanvasScaler>().enabled=false;
            Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/BattleRecords")));
            void Capture(View view,int w=1600,int h=900)
            {
                Render(canvas,w,h,"BattleRecords/"+view+(w==1600?"":"-"+w+"x"+h),()=>{
                    canvas.scaleFactor=Mathf.Min(w/1600f,h/900f);
                    demo.Draw(view);
                    Canvas.ForceUpdateCanvases();
                });
            }
            foreach(View view in Enum.GetValues(typeof(View)))Capture(view);
            foreach(var view in new[]{View.Playback,View.Adventure,View.PlayerDpt,View.RoundRecord,View.TeammateEffect,View.TeammateRecord,View.SecondSeat})
                Capture(view,1280,720);
            foreach(var view in new[]{View.PlayerDpt,View.RoleDpt,View.Adventure,View.Growth})Capture(view,1366,768);
            Capture(View.Watch,2520,1080);
            CheckRecordsPackage(canvas,demo);
            EditorSceneManager.OpenScene(Records.Scene);
            SessionState.SetInt(RecordTest,1);
            EditorApplication.EnterPlaymode();
        }
    }
}
