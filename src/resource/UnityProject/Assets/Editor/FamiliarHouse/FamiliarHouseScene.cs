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
using View=Aura.Gui.Preview.FamiliarHousePreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            internal static partial class Cottage
            {
                internal static void EnsureScene()
                {
                    var root=EnsureMaster();
                    if(File.Exists(SceneFile))return;
                    var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                    var camera=new GameObject("PreviewCamera").AddComponent<Camera>();
                    camera.clearFlags=CameraClearFlags.SolidColor;
                    camera.backgroundColor=C("080822");camera.cullingMask=0;
                    var host=new GameObject("FamiliarHousePreview",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                    host.layer=5;
                    host.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                    var scale=host.GetComponent<CanvasScaler>();
                    scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scale.referenceResolution=new Vector2(1850,1020);
                    scale.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                    var backdrop=Box(host.transform,"Background",0,0,0,0);
                    backdrop.anchorMin=Vector2.zero;backdrop.anchorMax=Vector2.one;
                    backdrop.offsetMin=backdrop.offsetMax=Vector2.zero;
                    var picture=Skin(backdrop,"@FamiliarGarden");picture.preserveAspect=false;
                    picture.color=C("484876");
                    var preview=host.AddComponent<FamiliarHousePreview>();
                    preview.master=root;
                    preview.examples=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Preview/FamiliarHouse/Samples.json");
                    new GameObject("EventSystem",typeof(EventSystem),typeof(StandaloneInputModule));
                    if(!EditorSceneManager.SaveScene(scene,SceneFile))throw new IOException(SceneFile);
                    AssetDatabase.SaveAssets();
                }
            }
        }
        [MenuItem("Aura/GUI/使魔小屋")]
        public static void OpenFamiliarHouse()
        {
            if(EditorApplication.isPlaying||!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Bag.Cottage.EnsureScene();
            EditorSceneManager.OpenScene(Bag.Cottage.SceneFile,OpenSceneMode.Single);
            Selection.activeGameObject=Object.FindAnyObjectByType<FamiliarHousePreview>().gameObject;
            EditorApplication.ExecuteMenuItem("Window/General/Game");
        }
        public static void PreviewFamiliarHouse()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use the Aura/GUI menu in the editor.");
            Bag.Cottage.EnsureScene();
            EditorSceneManager.OpenScene(Bag.Cottage.SceneFile,OpenSceneMode.Single);
            var demo=Object.FindAnyObjectByType<FamiliarHousePreview>();
            if(!demo||!demo.master||!demo.examples)throw new InvalidDataException("Familiar house references missing");
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab",new[]{Bag.Cottage.Folder.TrimEnd('/')}))
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if(prefab.activeSelf||prefab.GetComponentsInChildren<Button>(true).Any(b=>b.onClick.GetPersistentEventCount()!=0)
                    ||prefab.GetComponentsInChildren<TMP_Text>(true).Any(t=>t.font))
                    throw new InvalidDataException("Unexpected active root, listener or font in "+prefab.name);
                foreach(var image in prefab.GetComponentsInChildren<Image>(true).Where(i=>i.sprite&&i.sprite.name=="AstralDial"))
                    if(image.raycastTarget||image.transform.parent.name is not ("Background" or "Interior"))
                        throw new InvalidDataException("Foreground decoration in "+prefab.name);
            }
            var canvas=demo.GetComponent<Canvas>();
            demo.GetComponent<CanvasScaler>().enabled=false;
            Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/FamiliarHouse")));
            void Capture(View sample,int width=1600,int height=900)
            {
                string name="FamiliarHouse/"+sample+(width==1600?"":"-"+width+"x"+height);
                Render(canvas,width,height,name,()=>{
                    canvas.scaleFactor=Mathf.Min(width/1850f,height/1020f);
                    demo.Draw(sample);
                });
            }
            foreach(View sample in Enum.GetValues(typeof(View)))Capture(sample);
            Capture(View.Home,1262,704);
            Capture(View.Growth,1280,720);
            Capture(View.Guide,1024,768);
            Capture(View.Blessings,2520,1080);
            CaptureHousePanel(canvas,demo);
            EditorSceneManager.OpenScene(Bag.Cottage.SceneFile,OpenSceneMode.Single);
            SessionState.SetInt(CottagePlay,1);
            EditorApplication.EnterPlaymode();
        }
    }
}
