using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static string BookPath=>Path.GetFullPath(Path.Combine(Application.dataPath,"../../Terrias/GUI/Bundles",BookBundle));

        static void BuildSpiritBook(string cache,GameObject search)
        {
            Directory.CreateDirectory(BookFolder);
            AssetDatabase.Refresh();
            var mark=EnsurePrefab(Shared+"BookMark.prefab",MakeMark);
            var card=EnsurePrefab(Shared+"BookCard.prefab",MakeCard);
            var grid=EnsurePrefab(Shared+"BookGrid.prefab",()=>MakeGrid(card));
            var badge=EnsurePrefab(Shared+"EquipmentSlot.prefab",MakeBadge);
            var slot=AssetDatabase.LoadAssetAtPath<GameObject>(Slot);
            var pages=new GameObject[Sections.Length];
            for(int n=0;n<pages.Length;n++)
                pages[n]=EnsurePrefab(BookFolder+Sections[n]+".prefab",()=>MakeSpread(n,search,grid,slot,badge));
            var book=EnsurePrefab(Volume,()=>MakeBook(mark,pages));
            ValidateBook(book);
            CreateBookScene(book);
            CreateProfileBooks(search,mark);
            CreateComponentGallery(search,EnsurePrefab(SummaryPath,MakeSummary));
            AssetDatabase.SaveAssets();
            PackageVolumes(cache);
        }

        static void PackageVolumes(string cache)
        {
            EnsurePrefab(OperationPath,MakeOperation);
            AssetDatabase.SaveAssets();
            // Independent build graph. Terrias embeds the shared prefab dependencies that it actually uses.
            var output=Path.Combine(cache,"Terrias");
            Directory.CreateDirectory(output);
            var request=new AssetBundleBuild{assetBundleName=BookBundle,assetNames=new[]{Volume,CharacterVolume,FamiliarVolume,SummaryPath,OperationPath}};
            var report=BuildPipeline.BuildAssetBundles(output,new[]{request},
                BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
            if(!report || report.GetAllDependencies(BookBundle).Length!=0)throw new InvalidDataException(BookBundle);
            var bytes=File.ReadAllBytes(Path.Combine(output,BookBundle));
            CheckBook(bytes);
            LibraryArtwork.WriteChanged(BookPath,bytes);
            Debug.Log("[LibraryGUI] Built "+BookBundle+" ("+bytes.Length+" bytes), three volumes with eleven independent spreads.");
        }
        static void CheckBook(byte[] bytes)
        {
            var pack=AssetBundle.LoadFromMemory(bytes);
            if(!pack) throw new IOException(BookBundle);
            try
            {
                CheckOperations(pack);
                ValidateSummary(pack.LoadAsset<GameObject>(SummaryPath));
                ValidateBook(pack.LoadAsset<GameObject>(Volume));
                ValidateBook(pack.LoadAsset<GameObject>(CharacterVolume),CharacterSections,4);
                ValidateBook(pack.LoadAsset<GameObject>(FamiliarVolume),FamiliarSections,6);
            }
            finally { pack.Unload(true); }
        }
        static void ValidateBook(GameObject book,string[] chapters=null,int cells=6)
        {
            if(!book || book.activeSelf || book.GetComponentsInChildren<Component>(true).Any(c=>!c))
                throw new InvalidDataException("Invalid or active volume");
            T Need<T>(string path) where T:Component
            {
                var t=book.transform.Find(path);
                if(!t || !t.TryGetComponent<T>(out var component))
                    throw new InvalidDataException("Missing "+typeof(T).Name+" at "+path);
                return component;
            }
            Need<Button>("Close");
            foreach(var name in chapters??Sections)
            {
                Need<Button>("Bookmarks/"+name);
                Need<Image>("Bookmarks/"+name+"/Selected");
                string prefix="Pages/"+name+"/";
                var page=Need<RectTransform>(prefix+"Left");
                Need<TMP_Text>(prefix+(chapters==null?"Right/Name":"Right/Value.Name"));
                if(chapters!=null)
                {
                    var right=Need<RectTransform>(prefix+"Right");
                    var readings=right.GetComponentsInChildren<ScrollRect>(true);
                    if(readings.Length==0 || readings.Any(s=>!s.viewport || !s.content || !s.content.GetComponent<TMP_Text>() ||
                        !s.viewport.GetComponent<RectMask2D>() || !s.verticalScrollbar))
                        throw new InvalidDataException("Invalid reading area "+name);
                    foreach(var button in right.GetComponentsInChildren<Button>(true))
                        if(button.name.StartsWith("Jump.",StringComparison.Ordinal) && !chapters.Contains(button.name.Substring(5)))
                            throw new InvalidDataException("Missing target "+button.name);
                }
                Validate(page.Find("Tools/SearchBar").gameObject);
                var scroll=Need<ScrollRect>(prefix+"Left/Grid");
                if(!scroll.content || !scroll.viewport || !scroll.verticalScrollbar || scroll.content.childCount!=cells)
                    throw new InvalidDataException("Invalid scrolling grid "+name);
                if(chapters==CharacterSections)
                {
                    Need<Button>(prefix+"Left/PreviousEntry");
                    Need<Button>(prefix+"Left/NextEntry");
                }
                if(chapters==FamiliarSections)
                {
                    var a=(RectTransform)scroll.content.Find("Cell0");
                    var b=(RectTransform)scroll.content.Find("Cell1");
                    var c=(RectTransform)scroll.content.Find("Cell2");
                    var last=(RectTransform)scroll.content.Find("Cell5");
                    if(a.anchoredPosition.y!=b.anchoredPosition.y||c.anchoredPosition.y>=a.anchoredPosition.y||
                        b.anchoredPosition.x-a.anchoredPosition.x<a.sizeDelta.x||
                        a.anchoredPosition.y-c.anchoredPosition.y<a.sizeDelta.y||
                        last.anchoredPosition.x+last.sizeDelta.x>scroll.viewport.sizeDelta.x||
                        last.sizeDelta.y-last.anchoredPosition.y>scroll.viewport.sizeDelta.y)
                        throw new InvalidDataException("Familiar list must fit two columns and three rows: "+name);
                }
                for(int i=0;i<cells;i++)
                {
                    string card=prefix+"Left/Grid/Viewport/Rows/Cell"+i;
                    Need<Button>(card);Need<Image>(card+"/Clip/Portrait");Need<TMP_Text>(card+"/Caption");
                    Need<RectTransform>(card+"/Selected");
                }
                Need<Button>(prefix+"Left/Options/Filter/Choice");
                Need<Button>(prefix+"Left/Options/Sort/Choice");
            }
            if(chapters!=null)return;
            foreach(string id in new[]{"Train","Change"})Need<Button>("Pages/Collection/Right/"+id);
            for(int i=0;i<5;i++)Need<Button>("Pages/Collection/Right/Worn/Part"+i);
            for(int i=0;i<6;i++)
            {
                Need<Image>("Pages/Collection/Left/Roster/Slot"+i+"/Empty");
                Need<Image>("Pages/Formation/Right/Roster/Position"+i+"/Slot/Empty");
            }
            Need<TMP_Text>("Pages/Inventory/Right/Context");
            Need<Image>("Pages/Collection/Right/Showcase/Body");
            Need<Image>("Pages/Training/Right/Showcase/Body");
        }
        static void CreateBookScene(GameObject asset,string scenePath=BookScene)
        {
            if(File.Exists(scenePath))return;
            var mode=Application.isBatchMode?NewSceneMode.Single:NewSceneMode.Additive;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,mode);
            try
            {
                var canvas=new GameObject(asset.name+"Preview",typeof(Canvas),typeof(CanvasScaler));
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(canvas,scene);
                canvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                var scale=canvas.GetComponent<CanvasScaler>();
                scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scale.referenceResolution=new Vector2(1920,1080);
                scale.matchWidthOrHeight=.5f;
                var book=Nested(asset,canvas.transform,asset.name,0,0);
                canvas.AddComponent<Aura.Gui.Preview.SpiritBookPreview>().book=book;
                if(!EditorSceneManager.SaveScene(scene,scenePath))throw new IOException(scenePath);
            }
            finally { if(mode==NewSceneMode.Additive)EditorSceneManager.CloseScene(scene,true); }
        }
    }
}
