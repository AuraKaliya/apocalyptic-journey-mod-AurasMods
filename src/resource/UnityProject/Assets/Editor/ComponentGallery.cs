using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string SummaryPath=BookFolder+"SpiritSummary.prefab";
        const string GalleryScene="Assets/Preview/GuiComponents.unity";

        [MenuItem("Aura/GUI/Preview game settings")]
        public static void PreviewGameSettings()
        {
            if(!Application.isBatchMode&&!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            var scene=EditorSceneManager.OpenScene(GalleryScene,OpenSceneMode.Single);
            var preview=scene.GetRootGameObjects()[0].GetComponentInChildren<Aura.Gui.Preview.ComponentPreview>(true);
            if(!preview)throw new InvalidDataException("GuiComponents preview is missing.");
            if(Application.isBatchMode)
            {
                preview.Show(Aura.Gui.Preview.ComponentPreview.Sample.AdventureSettings);
                preview.Show(Aura.Gui.Preview.ComponentPreview.Sample.DiagnosticSettings);
            }
            preview.Show(Aura.Gui.Preview.ComponentPreview.Sample.GeneralSettings);
            Selection.activeObject=preview;
            Debug.Log("[LibraryGUI] Settings directory preview ready");
        }

        static GameObject MakeSummary()
        {
            var panel=Root("SpiritSummary",736,112);
            Pic(Box(panel,"Paper",0,0,736,112),"PaperField",false,true);
            Pic(Box(panel,"Seal",20,12,88,88),"SpiritSeal",true);
            L(panel,"Name","精灵",120,10,590,46,30,Wine,true);
            L(panel,"Details","等级与速度",121,54,590,42,23,Ink,true);
            return panel.gameObject;
        }

        static void ValidateSummary(GameObject card)
        {
            if(!card || card.activeSelf || !card.transform.Find("Name").GetComponent<TMP_Text>() ||
                !card.transform.Find("Details").GetComponent<TMP_Text>() ||
                !card.transform.Find("Seal").GetComponent<Image>().sprite ||
                card.GetComponentsInChildren<Selectable>(true).Length!=0)
                throw new InvalidDataException(SummaryPath);
        }

        static void CreateComponentGallery(GameObject search,GameObject summary)
        {
            ValidateSummary(summary);
            if(File.Exists(GalleryScene))return;
            var mode=Application.isBatchMode?NewSceneMode.Single:NewSceneMode.Additive;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,mode);
            try
            {
                var canvas=new GameObject("GuiComponents",typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(canvas,scene);
                canvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                var scale=canvas.GetComponent<CanvasScaler>();
                scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scale.referenceResolution=new Vector2(1920,1080);
                scale.matchWidthOrHeight=.5f;
                var page=Rect("Library",canvas.transform,0,0,880,600);
                page.anchorMin=page.anchorMax=page.pivot=new Vector2(.5f,.5f);
                Pic(page,"PaperField",false,true);
                L(page,"Title","书卷组件",72,42,736,64,37,Wine,true);
                void Center(RectTransform rect,float y)
                {
                    rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
                    rect.anchoredPosition=new Vector2(0,y);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(rect);
                }
                Center(Nested(search,page,"Search",0,139),139);
                Center(Nested(summary,page,"Summary",0,0),0);
                Ribbon(page,"Apply","查看档案",72,416,340);
                Ribbon(page,"Disabled","尚未解锁",468,416,340,false);
                canvas.AddComponent<Aura.Gui.Preview.ComponentPreview>().page=page;
                if(!EditorSceneManager.SaveScene(scene,GalleryScene))throw new IOException(GalleryScene);
            }
            finally { if(mode==NewSceneMode.Additive)EditorSceneManager.CloseScene(scene,true); }
            Debug.Log("[LibraryGUI] GuiComponents preview and SpiritSummary ready");
        }
    }
}
