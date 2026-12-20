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
using View=Aura.Gui.Preview.SpiritWarehousePreview.View;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            internal static partial class Warehouse
            {
                internal static void EnsureScene()
                {
                    var root=EnsureMaster();
                    var wish=EnsureWish();
                    if(File.Exists(ScenePath))return;
                    var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                    var camera=new GameObject("PreviewCamera").AddComponent<Camera>();
                    camera.clearFlags=CameraClearFlags.SolidColor;
                    camera.backgroundColor=C("080822");camera.cullingMask=0;
                    var host=new GameObject("SpiritWarehousePreview",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                    host.layer=5;
                    host.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                    var scale=host.GetComponent<CanvasScaler>();
                    scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scale.referenceResolution=new Vector2(1904,1036);
                    scale.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                    var backdrop=Box(host.transform,"Background",0,0,0,0);
                    backdrop.anchorMin=Vector2.zero;backdrop.anchorMax=Vector2.one;
                    backdrop.offsetMin=backdrop.offsetMax=Vector2.zero;
                    var picture=Skin(backdrop,"@FamiliarGarden");picture.preserveAspect=false;
                    picture.color=C("474975");
                    var preview=host.AddComponent<SpiritWarehousePreview>();
                    preview.master=root;preview.wishMaster=wish;
                    preview.examples=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Preview/SpiritWarehouse/Samples.json");
                    new GameObject("EventSystem",typeof(EventSystem),typeof(StandaloneInputModule));
                    if(!EditorSceneManager.SaveScene(scene,ScenePath))throw new IOException(ScenePath);
                    AssetDatabase.SaveAssets();
                }
            }
        }
        [MenuItem("Aura/GUI/精灵仓库")]
        public static void OpenSpiritWarehouse()
        {
            if(EditorApplication.isPlaying||!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Bag.Warehouse.EnsureScene();
            EditorSceneManager.OpenScene(Bag.Warehouse.ScenePath,OpenSceneMode.Single);
            Selection.activeGameObject=Object.FindAnyObjectByType<SpiritWarehousePreview>().gameObject;
            EditorApplication.ExecuteMenuItem("Window/General/Game");
        }
        public static void PreviewSpiritWarehouse()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use the Aura/GUI menu in the editor.");
            Bag.Warehouse.EnsureScene();
            EditorSceneManager.OpenScene(Bag.Warehouse.ScenePath,OpenSceneMode.Single);
            var demo=Object.FindAnyObjectByType<SpiritWarehousePreview>();
            if(!demo||!demo.master||!demo.wishMaster||!demo.examples)throw new InvalidDataException("Warehouse scene references missing");
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab",new[]{Bag.Warehouse.PathRoot}))
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if(prefab.activeSelf||prefab.GetComponentsInChildren<Button>(true).Any(b=>b.onClick.GetPersistentEventCount()!=0)
                    ||prefab.GetComponentsInChildren<TMP_Text>(true).Any(t=>t.font))
                    throw new InvalidDataException("Unexpected active root, listener or font in "+prefab.name);
                foreach(var image in prefab.GetComponentsInChildren<Image>(true).Where(i=>i.sprite&&i.sprite.name=="AstralDial"))
                    if(image.raycastTarget||image.transform.parent.name!="Background")throw new InvalidDataException("Foreground decoration in "+prefab.name);
            }
            var canvas=demo.GetComponent<Canvas>();
            demo.GetComponent<CanvasScaler>().enabled=false;
            Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SpiritWarehouse")));
            void Capture(View sample,int width=1600,int height=900)
            {
                string name="SpiritWarehouse/"+sample+(width==1600?"":"-"+width+"x"+height);
                Render(canvas,width,height,name,()=>{
                    canvas.scaleFactor=Mathf.Min(width/1904f,height/1036f);
                    demo.Draw(sample);
                    var field=demo.scroll;
                    if(field&&(!field.vertical||field.horizontal||!field.viewport.GetComponent<RectMask2D>()||
                        field.content.rect.width>field.viewport.rect.width+1))
                        throw new InvalidDataException("Invalid viewport in "+sample);
                });
            }
            foreach(View sample in Enum.GetValues(typeof(View)))Capture(sample);
            if(Environment.GetCommandLineArgs().Contains("-auraWishMotion"))
            {
                string frames=Path.GetFullPath(Path.Combine(Application.dataPath,"../Library/WarehouseReveal"));
                Directory.CreateDirectory(frames);
                demo.Draw(View.WishResults);
                for(int frame=0;frame<36;frame++)
                    Render(canvas,1600,900,Path.Combine(frames,"reveal"+frame.ToString("D3")),()=>{
                        canvas.scaleFactor=1600f/1904;
                        demo.SampleReveal(frame/30f);
                    });
            }
            Capture(View.WishResults,1024,768);
            Capture(View.Collection,1280,720);
            Capture(View.Compare,1262,704);
            Capture(View.CatAbilities,2520,1080);
            Capture(View.Vault,1024,768);
            CheckWarehouseBindings(canvas,demo);
            EditorSceneManager.OpenScene(Bag.Warehouse.ScenePath,OpenSceneMode.Single);
            SessionState.SetInt(WarehousePlay,1);
            EditorApplication.EnterPlaymode();
        }
    }
}
