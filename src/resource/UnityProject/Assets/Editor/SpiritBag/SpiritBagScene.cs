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

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            internal static void EnsureScene()
            {
                if(!AssetDatabase.IsValidFolder(Dir.TrimEnd('/')))AssetDatabase.CreateFolder("Assets/Terrias/GUI","SpiritBag");
                var tabs=new[]{Part("Attributes",Attributes),Part("Abilities",Abilities),
                    Part("Comparison",Comparison),Part("Equipment",Equipment)};
                var master=Part("SpiritBag",()=>Master(tabs));
                if(File.Exists(SceneFile))return;
                var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                var camera=new GameObject("PreviewCamera").AddComponent<Camera>();
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=C("080822");camera.cullingMask=0;
                var canvas=new GameObject("SpiritBagPreview",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                canvas.layer=5;
                canvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                var scale=canvas.GetComponent<CanvasScaler>();
                scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scale.referenceResolution=new Vector2(1832,1010);
                scale.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                var backdrop=Box(canvas.transform,"Background",0,0,0,0);
                backdrop.anchorMin=Vector2.zero;backdrop.anchorMax=Vector2.one;
                backdrop.offsetMin=backdrop.offsetMax=Vector2.zero;
                var bg=Skin(backdrop,"@CourtNight");bg.preserveAspect=false;
                bg.color=C("514E73");
                var preview=canvas.AddComponent<SpiritBagPreview>();
                preview.master=master;
                preview.examples=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Preview/SpiritBag/Samples.json");
                new GameObject("EventSystem",typeof(EventSystem),typeof(StandaloneInputModule));
                if(!EditorSceneManager.SaveScene(scene,SceneFile))throw new IOException(SceneFile);
                AssetDatabase.SaveAssets();
            }
        }

        [MenuItem("Aura/GUI/精灵背包")]
        public static void OpenSpiritBag()
        {
            if(EditorApplication.isPlaying||!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            Bag.EnsureScene();
            EditorSceneManager.OpenScene(Bag.SceneFile,OpenSceneMode.Single);
            Selection.activeGameObject=Object.FindAnyObjectByType<SpiritBagPreview>().gameObject;
            EditorApplication.ExecuteMenuItem("Window/General/Game");
        }

        public static void ExportSpiritBag()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Build-Gui.ps1 -Task PreviewSpiritBag");
            Bag.EnsureScene();
            EditorSceneManager.OpenScene(Bag.SceneFile,OpenSceneMode.Single);
            var demo=Object.FindAnyObjectByType<SpiritBagPreview>();
            if(!demo||!demo.master||!demo.examples)throw new InvalidDataException("Missing spirit bag source or sample");
            foreach(string guid in AssetDatabase.FindAssets("t:Prefab",new[]{Bag.Dir.TrimEnd('/')}))
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                var dials=prefab.GetComponentsInChildren<Image>(true).Where(im=>im.sprite&&im.sprite.name=="AstralDial").ToArray();
                if(dials.Length!=(prefab==demo.master?1:0)||
                    dials.Length==1&&dials[0].transform!=prefab.transform.Find("Stage/Garden/Background/Dial"))
                    throw new InvalidDataException("Astral dial must only appear in the garden background of the master");
                if(prefab.activeSelf||prefab.GetComponentsInChildren<Button>(true).Any(b=>b.onClick.GetPersistentEventCount()!=0)
                   ||prefab.GetComponentsInChildren<TMP_Text>(true).Any(t=>t.font))
                    throw new InvalidDataException("Unexpected active root, listener or font in "+prefab.name);
            }
            var canvas=demo.GetComponent<Canvas>();
            demo.GetComponent<CanvasScaler>().enabled=false;
            var folder=Directory.CreateDirectory(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/SpiritBag")));
            void Capture(SpiritBagPreview.View view,int w=1600,int h=900)
            {
                var name=view+(w==1600?"":"-"+w+"x"+h);
                Rect[] icons=null;
                Render(canvas,w,h,"SpiritBag/"+name,()=>{
                    canvas.scaleFactor=Mathf.Min(w/1832f,h/1010f);
                    demo.Draw(view);
                    Canvas.ForceUpdateCanvases();
                    if(view==SpiritBagPreview.View.Empty)return;
                    if(view is SpiritBagPreview.View.CatAbilities or SpiritBagPreview.View.Abilities or SpiritBagPreview.View.CatEquipment)
                    {
                        icons=demo.window.GetComponentsInChildren<Image>().Where(im=>im.enabled&&im.sprite&&
                            im.sprite.name is "Hydro" or "Electro" or "Geo" or "Dendro" or "Pyro" or "Cryo" or "Anemo").Select(im=>{
                            var r=im.rectTransform;
                            Vector2 Project(Vector2 p)=>RectTransformUtility.WorldToScreenPoint(canvas.worldCamera,r.TransformPoint(p));
                            return new Rect(Project(r.rect.min),Project(r.rect.max)-Project(r.rect.min));
                        }).ToArray();
                        if(icons.Length!=(view==SpiritBagPreview.View.CatEquipment?6:7))
                            throw new InvalidDataException("Missing visible element art in "+name);
                    }
                    var scroll=demo.scroll;
                    if(!scroll||!scroll.vertical||scroll.horizontal||!scroll.viewport.GetComponent<RectMask2D>()||
                        Mathf.Abs(scroll.viewport.rect.height-436)>1||scroll.content.rect.width>scroll.viewport.rect.width+1)
                        throw new InvalidDataException("Invalid viewport in "+view);
                    var bar=scroll.verticalScrollbar;
                    bool overflow=scroll.content.rect.height>scroll.viewport.rect.height+2;
                    if(bar.gameObject.activeSelf!=overflow||(overflow&&Mathf.Abs(bar.value-scroll.verticalNormalizedPosition)>.01f))
                        throw new InvalidDataException("Unsynchronised scrollbar in "+view);
                });
                if(icons!=null)CheckElementOutlines(Path.Combine(folder.FullName,name+".png"),icons);
            }
            foreach(SpiritBagPreview.View view in Enum.GetValues(typeof(SpiritBagPreview.View)))Capture(view);
            Capture(SpiritBagPreview.View.CatEquipment,1262,704);
            Capture(SpiritBagPreview.View.CatAbilities,1262,704);
            foreach(var view in new[]{SpiritBagPreview.View.Attributes,SpiritBagPreview.View.Abilities,SpiritBagPreview.View.Compare})
            {
                Capture(view,1280,720);Capture(view,2520,1080);
            }
            CheckBag(demo);
            CheckBagBindings(canvas,demo);
            Debug.Log("[LibraryGUI] SpiritBag editable masters, clipping and selection passed");
            EditorSceneManager.OpenScene(Bag.SceneFile,OpenSceneMode.Single);
            SessionState.SetInt(BagPlay,1);
            EditorApplication.EnterPlaymode();
        }
        // Verify both lines in the actual render. A correctly bound sprite can still lose a texel row on downscaling.
        static void CheckElementOutlines(string path,Rect[] icons)
        {
            var shot=new Texture2D(2,2,TextureFormat.RGBA32,false);
            try
            {
                if(!shot.LoadImage(File.ReadAllBytes(path)))throw new InvalidDataException(path);
                Color32 At(Vector2 p)=>shot.GetPixel(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y));
                foreach(var r in icons)
                foreach(var dir in new[]{Vector2.right,Vector2.left,Vector2.up,Vector2.down})
                {
                    var edge=r.center-Vector2.Scale(r.size,dir)*.5f;
                    bool found=false;
                    for(int offset=-1;offset<=1;offset++)
                    {
                        var outer=At(edge+dir*(offset+.5f));
                        var inner=At(edge+dir*(offset+1.5f));
                        if(outer.b>outer.r+60&&outer.b>outer.g+40&&inner.r>160&&inner.b>160&&inner.g<100)
                        {found=true;break;}
                    }
                    if(!found)throw new InvalidDataException("Missing blue or magenta buff border in "+path+" at "+edge);
                }
            }
            finally{Object.DestroyImmediate(shot);}
        }
        static void CheckBag(SpiritBagPreview demo)
        {
            var root=demo.window;
            void Press(string path)
            {
                var button=root.Find(path)?.GetComponent<Button>();
                if(!button||!button.gameObject.activeInHierarchy||!button.IsInteractable())throw new InvalidDataException("Unavailable "+path);
                button.onClick.Invoke();
            }
            string Read(string path)=>root.Find(path).GetComponentInChildren<Text>().text;
            demo.Draw(SpiritBagPreview.View.Attributes);
            var top=root.Find("Pages/Attributes/Header");var bottom=root.Find("Pages/Attributes/Actions");
            var a=top.position;var b=bottom.position;
            Press("Pages/Attributes/Actions/Jump");
            if(demo.scroll.verticalNormalizedPosition>=.99f||top.position!=a||bottom.position!=b)
                throw new InvalidDataException("Header or actions moved with the content");
            Press("Pages/Attributes/Header/Stat1");Press("Pages/Attributes/Actions/Back");
            if(demo.scroll.verticalNormalizedPosition>=.99f)throw new InvalidDataException("Attribute scroll position lost");
            Press("Pages/Tab1");
            Sprite Icon(string path)=>root.Find(path).GetComponent<Image>().sprite;
            const string element="Pages/Abilities/Header/Element";
            var field=root.Find(element);
            if(field.GetComponentInChildren<Selectable>(true)||field.GetComponentsInChildren<Graphic>(true).Any(g=>g.raycastTarget))
                throw new InvalidDataException("The inherent element must never be an input target");
            void CheckElement(int slot,string sprite,string text)
            {
                var icon=Icon("Team/Slot"+slot+"/Element");
                if(!icon||icon.name!=sprite||Icon("Stage/Element")!=icon||Icon(element+"/Icon")!=icon||
                    Read(element+"/Name")!=text||!Read("Stage/Info").Contains(text))
                    throw new InvalidDataException("Inherent element changed for slot "+slot);
            }
            CheckElement(0,"Hydro","水元素");
            Press("Pages/Abilities/Header/Passive");
            if(!field.gameObject.activeInHierarchy||demo.scroll.verticalNormalizedPosition>.01f)
                throw new InvalidDataException("Only the inherent passive is learned, expected details");
            Press("Team/Slot2");CheckElement(2,"Electro","雷元素");
            const string badge="Pages/Comparison/Scroll/Viewport/Content/Badge";
            Press("Pages/Abilities/Header/Passive");
            if(root.Find(badge+"1").gameObject.activeInHierarchy||Read(badge+"0/Name")!="应急屏障")
                throw new InvalidDataException("Unlearned passive appeared in choices");
            Press(badge+"0");Press("Pages/Comparison/Actions/Apply");
            if(Read("Pages/Abilities/Header/Passive/Name")!="应急屏障")throw new InvalidDataException("Passive change lost");
            CheckElement(2,"Electro","雷元素");
            Press("Team/Slot3");CheckElement(3,"Dendro","草元素");
            Press("Team/Slot4");CheckElement(4,"Geo","岩元素");
            Press("Team/Slot0");CheckElement(0,"Hydro","水元素");
            const string intent="Pages/Abilities/Scroll/Viewport/Content/Intent0";
            var label=Read(intent+"/Name");
            Press(intent);Press("Pages/Comparison/Scroll/Viewport/Content/Candidate0");
            Press("Pages/Comparison/Actions/Back");
            if(Read(intent+"/Name")!=label)throw new InvalidDataException("Cancel committed an intent");
            Press("Pages/Tab2");
            const string gear="Pages/Equipment/Scroll/Viewport/Content/";
            Press("Team/Slot1");Press("Team/Slot0");
            if(!root.Find(gear+"Report/Sets/Set1").gameObject.activeInHierarchy)
                throw new InvalidDataException("Set rows stayed hidden after changing members");
            Press(gear+"Next");Press(gear+"Item0");Press(gear+"Previous");
            if(root.Find("Pages/Equipment/Actions/Apply").gameObject.activeInHierarchy)
                throw new InvalidDataException("Changing sheet kept stale selection");
            Press(gear+"Item5");Press("Pages/Equipment/Actions/Back");
            if(Read("Pages/Equipment/Header/Gear0/Name")!="海染之花")throw new InvalidDataException("Cancel committed gear");
            Press("Stage/Equipment/Slot4");Press(gear+"Item0");Press("Pages/Equipment/Actions/Apply");
            if(!root.Find(gear+"Empty").gameObject.activeInHierarchy)throw new InvalidDataException("Equipped item appears in choices");
            Press("Pages/Equipment/Header/Remove");Press("Pages/Equipment/Actions/Apply");
            Press("Stage/Equipment/Slot0");Press(gear+"Item5");Press("Pages/Equipment/Actions/Apply");Press("Pages/Tab0");
            if(Read("Pages/Attributes/Header/Stat0/Value")!="59"||Read("Title/Next/Name")!="使魔猫猫")
                throw new InvalidDataException("Gear preview or selected deployment drifted");
        }
    }
}
