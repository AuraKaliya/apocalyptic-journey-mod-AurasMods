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
using Sample=Aura.Gui.Preview.SolarPreparationPreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            internal static partial class Solar
            {
                internal static void Prepare()
                {
                    if(!AssetDatabase.IsValidFolder(Folder.TrimEnd('/')))
                        AssetDatabase.CreateFolder("Assets/Terrias/GUI","SolarPreparation");
                    var master=Make();
                    if(File.Exists(Scene))return;
                    var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                    var camera=new GameObject("PreviewCamera").AddComponent<Camera>();
                    camera.clearFlags=CameraClearFlags.SolidColor;
                    camera.backgroundColor=C("090821");camera.cullingMask=0;
                    var host=new GameObject("SolarPreparationPreview",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                    host.layer=5;
                    host.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                    var scale=host.GetComponent<CanvasScaler>();
                    scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scale.referenceResolution=new Vector2(1920,1080);
                    scale.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                    var background=Box(host.transform,"Background",0,0,0,0);
                    background.anchorMin=Vector2.zero;background.anchorMax=Vector2.one;
                    background.offsetMin=background.offsetMax=Vector2.zero;
                    Fill(background,C("090821"));
                    var open=Command(host.transform,"Resume","继续整备",-270,68,223,62,true);
                    open.anchorMin=open.anchorMax=Vector2.one;
                    open.gameObject.SetActive(false);
                    var preview=host.AddComponent<SolarPreparationPreview>();
                    preview.master=master;
                    preview.examples=AssetDatabase.LoadAssetAtPath<TextAsset>(Data);
                    new GameObject("EventSystem",typeof(EventSystem),typeof(StandaloneInputModule));
                    if(!EditorSceneManager.SaveScene(scene,Scene))throw new IOException(Scene);
                    AssetDatabase.SaveAssets();
                }
            }
        }
        [MenuItem("Aura/GUI/日耀回忆整备")]
        public static void OpenSolarPreparation()
        {
            if(EditorApplication.isPlaying||!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Bag.Solar.Prepare();
            EditorSceneManager.OpenScene(Bag.Solar.Scene,OpenSceneMode.Single);
            Selection.activeGameObject=Object.FindAnyObjectByType<SolarPreparationPreview>().gameObject;
            EditorApplication.ExecuteMenuItem("Window/General/Game");
        }
        public static void PreviewSolarPreparation()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use the Aura/GUI menu in the editor.");
            Bag.Solar.Prepare();
            EditorSceneManager.OpenScene(Bag.Solar.Scene,OpenSceneMode.Single);
            var view=Object.FindAnyObjectByType<SolarPreparationPreview>();
            if(!view||!view.master||!view.examples)throw new InvalidDataException("Missing preview source.");
            foreach(var guid in AssetDatabase.FindAssets("t:Prefab",new[]{Bag.Solar.Folder.TrimEnd('/')}))
            {
                var piece=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if(piece.activeSelf||piece.GetComponentsInChildren<TMP_Text>(true).Any(t=>t.font)
                   ||piece.GetComponentsInChildren<Button>(true).Any(b=>b.onClick.GetPersistentEventCount()!=0))
                    throw new InvalidDataException("Unexpected font, listener or active master in "+piece.name);
            }
            var canvas=view.GetComponent<Canvas>();
            view.GetComponent<CanvasScaler>().enabled=false;
            Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SolarPreparation")));
            void Capture(Sample sample,int w=1920,int h=1080)
            {
                string name="SolarPreparation/"+sample+(w==1920?"":"-"+w+"x"+h);
                Render(canvas,w,h,name,()=>{
                    canvas.scaleFactor=Mathf.Min(w/1920f,h/1080f);
                    view.Draw(sample);
                });
            }
            foreach(Sample sample in Enum.GetValues(typeof(Sample)))Capture(sample);
            foreach(Sample sample in new[]{Sample.Deck,Sample.Origins,Sample.Blessings,Sample.Review})Capture(sample,1280,720);
            Capture(Sample.Deck,1600,900);
            Capture(Sample.PackPicker,1280,720);
            Capture(Sample.Blessings,1024,768);
            Capture(Sample.Origins,2520,1080);
            CaptureSolarPanel(canvas,view);
            EditorSceneManager.OpenScene(Bag.Solar.Scene,OpenSceneMode.Single);
            SessionState.SetInt(SolarPlay,1);
            EditorApplication.EnterPlaymode();
        }
    }
}
