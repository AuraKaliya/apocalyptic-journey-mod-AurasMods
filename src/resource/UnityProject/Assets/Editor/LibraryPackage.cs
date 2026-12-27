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

        static void BuildLibrary(string cache,GameObject search)
        {
            Directory.CreateDirectory(BookFolder);
            AssetDatabase.Refresh();
            var mark=EnsurePrefab(Shared+"BookMark.prefab",MakeMark);
            CreateCharacterBook(search,mark);
            CreateComponentGallery(search,EnsurePrefab(SummaryPath,MakeSummary));
            AssetDatabase.SaveAssets();
            PackageVolumes(cache);
        }

        static readonly string[] BookAssets={CharacterVolume,SummaryPath,OperationPath};
        static void PackageVolumes(string cache)
        {
            EnsurePrefab(OperationPath,MakeOperation);
            AssetDatabase.SaveAssets();
            // Independent build graph. Terrias embeds the shared prefab dependencies that it actually uses.
            var output=Path.Combine(cache,"Terrias");
            Directory.CreateDirectory(output);
            var request=new AssetBundleBuild{assetBundleName=BookBundle,assetNames=BookAssets};
            var report=BuildPipeline.BuildAssetBundles(output,new[]{request},
                BuildAssetBundleOptions.StrictMode|BuildAssetBundleOptions.ChunkBasedCompression,BuildTarget.StandaloneWindows64);
            if(!report || report.GetAllDependencies(BookBundle).Length!=0)throw new InvalidDataException(BookBundle);
            var bytes=File.ReadAllBytes(Path.Combine(output,BookBundle));
            CheckBook(bytes);
            LibraryArtwork.WriteChanged(BookPath,bytes);
            Debug.Log("[LibraryGUI] Built "+BookBundle+" ("+bytes.Length+" bytes), character archive, summary and operation panel.");
        }
        static void CheckBook(byte[] bytes)
        {
            var pack=AssetBundle.LoadFromMemory(bytes);
            if(!pack) throw new IOException(BookBundle);
            try
            {
                if(!pack.GetAllAssetNames().OrderBy(x=>x,StringComparer.Ordinal)
                    .SequenceEqual(BookAssets.Select(x=>x.ToLowerInvariant()).OrderBy(x=>x,StringComparer.Ordinal)))
                    throw new InvalidDataException("Unexpected library bundle entries.");
                CheckOperations(pack);
                ValidateSummary(pack.LoadAsset<GameObject>(SummaryPath));
                ValidateBook(pack.LoadAsset<GameObject>(CharacterVolume));
            }
            finally { pack.Unload(true); }
        }
        static void ValidateBook(GameObject book)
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
            const int cells=4;
            Need<Button>("Close");
            foreach(var name in CharacterSections)
            {
                Need<Button>("Bookmarks/"+name);
                Need<Image>("Bookmarks/"+name+"/Selected");
                string prefix="Pages/"+name+"/";
                var page=Need<RectTransform>(prefix+"Left");
                Need<TMP_Text>(prefix+"Right/Value.Name");
                {
                    var right=Need<RectTransform>(prefix+"Right");
                    var readings=right.GetComponentsInChildren<ScrollRect>(true);
                    if(readings.Length==0 || readings.Any(s=>!s.viewport || !s.content || !s.content.GetComponent<TMP_Text>() ||
                        !s.viewport.GetComponent<RectMask2D>() || !s.verticalScrollbar))
                        throw new InvalidDataException("Invalid reading area "+name);
                    foreach(var button in right.GetComponentsInChildren<Button>(true))
                        if(button.name.StartsWith("Jump.",StringComparison.Ordinal) && !CharacterSections.Contains(button.name.Substring(5)))
                            throw new InvalidDataException("Missing target "+button.name);
                }
                Validate(page.Find("Tools/SearchBar").gameObject);
                var scroll=Need<ScrollRect>(prefix+"Left/Grid");
                if(!scroll.content || !scroll.viewport || !scroll.verticalScrollbar || scroll.content.childCount!=cells)
                    throw new InvalidDataException("Invalid scrolling grid "+name);
                Need<Button>(prefix+"Left/PreviousEntry");
                Need<Button>(prefix+"Left/NextEntry");
                for(int i=0;i<cells;i++)
                {
                    string card=prefix+"Left/Grid/Viewport/Rows/Cell"+i;
                    Need<Button>(card);Need<Image>(card+"/Clip/Portrait");Need<TMP_Text>(card+"/Caption");
                    Need<RectTransform>(card+"/Selected");
                }
                Need<Button>(prefix+"Left/Options/Filter/Choice");
                Need<Button>(prefix+"Left/Options/Sort/Choice");
            }
        }
        const string CharacterScene="Assets/Preview/CharacterArchive.unity";
        static void CreateBookScene(GameObject asset)
        {
            const string scenePath=CharacterScene;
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
                canvas.AddComponent<Aura.Gui.Preview.CharacterBookPreview>().book=book;
                if(!EditorSceneManager.SaveScene(scene,scenePath))throw new IOException(scenePath);
            }
            finally { if(mode==NewSceneMode.Additive)EditorSceneManager.CloseScene(scene,true); }
        }
    }
}
