using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string Prefab = LibraryArtwork.Folder + "/Prefabs/ArchiveSearchBar.prefab";
        const string Bundle = "librarysearch.bundle";
        const string Preview = "Assets/Preview/ArchiveSearch.unity";
        static readonly Color Ink = new Color32(52,32,36,255);
        static readonly (string key, string path, Type type)[] Slots =
        {
            ("Query", "Search", typeof(TMP_InputField)),
            ("Hint", "Search/Viewport/Hint", typeof(TextMeshProUGUI)),
            ("Value", "Search/Viewport/Value", typeof(TextMeshProUGUI)),
            ("Clear", "Search/Clear", typeof(Button)),
            ("Filter", "Filter", typeof(Button)),
            ("FilterLabel", "Filter/FilterLabel", typeof(TextMeshProUGUI)),
            ("Sort", "Sort", typeof(Button)),
            ("SortLabel", "Sort/SortLabel", typeof(TextMeshProUGUI))
        };

        static RectTransform Rect(string name, Transform parent, float x, float y, float width, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.gameObject.layer = 5;
            if (parent != null) rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0,.5f);
            rect.pivot = new Vector2(0,.5f);
            rect.anchoredPosition = new Vector2(x,y);
            rect.sizeDelta = new Vector2(width,height);
            return rect;
        }
        static void Picture(RectTransform slot, string id, bool panel = false)
        {
            var image = slot.gameObject.AddComponent<Image>();
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(LibraryArtwork.Folder+"/Sprites/"+id+".png");
            if (!image.sprite) throw new InvalidDataException("Missing sprite " + id);
            image.type = panel ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = panel;
            image.preserveAspect = !panel;
        }
        static TextMeshProUGUI Text(RectTransform rect, string value, int size, bool left=false)
        {
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.text=value;
            text.richText=false;
            text.raycastTarget=false;
            text.fontSize=size;
            text.color=Ink;
            text.alignment=left ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Midline;
            text.textWrappingMode=TextWrappingModes.NoWrap;
            text.overflowMode=TextOverflowModes.Truncate;
            return text;
        }
        static Button ButtonAt(RectTransform rect)
        {
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = rect.GetComponent<Graphic>();
            var colors=button.colors;
            colors.highlightedColor=new Color(1f,.93f,.80f);
            colors.selectedColor=Color.white;
            colors.pressedColor=new Color(.86f,.72f,.62f);
            button.colors=colors;
            return button;
        }
        static void Choice(RectTransform parent, string name, string icon, string caption, float x)
        {
            var slot = Rect(name,parent,x,0,178,64);
            Picture(slot,"PaperField",true);
            ButtonAt(slot);
            Picture(Rect(name+"Icon",slot,9,0,56,48),icon);
            Text(Rect(name+"Label",slot,65,0,85,54),caption,24);
            Text(Rect(name+"Chevron",slot,143,0,25,48),"▾",20);
        }
        static GameObject Make()
        {
            var root = Rect("ArchiveSearchBar",null,0,0,736,66);
            root.gameObject.SetActive(false);
            root.anchorMin=root.anchorMax=root.pivot=new Vector2(.5f,.5f);
            var field=Rect("Search",root,0,0,360,64);
            Picture(field,"PaperField",true);
            Picture(Rect("SearchIcon",field,10,0,56,48),"SearchLens");
            var mask=Rect("Viewport",field,73,0,237,53);
            mask.gameObject.AddComponent<RectMask2D>();
            var hint=Text(Rect("Hint",mask,0,0,237,53),"搜索",25,true);
            hint.color=new Color32(105,76,55,255);
            var value=Text(Rect("Value",mask,0,0,237,53),"",25,true);
            var input=field.gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic=field.GetComponent<Image>();
            input.textViewport=mask;
            input.textComponent=value;
            input.placeholder=hint;
            input.characterLimit=48;
            input.lineType=TMP_InputField.LineType.SingleLine;
            input.richText=false;
            input.customCaretColor=true;
            input.caretColor=Ink;
            input.selectionColor=new Color(.58f,.16f,.15f,.28f);
            var clear=Rect("Clear",field,308,0,44,48);
            Text(clear,"×",29).raycastTarget=true;
            ButtonAt(clear);
            clear.gameObject.SetActive(false);
            Choice(root,"Filter","FilterCards","筛选",370);
            Choice(root,"Sort","SortRibbon","排序",558);
            return root.gameObject;
        }
        [MenuItem("Aura/GUI/Build library search")]
        public static void Build()
        {
            LibraryArtwork.Import();
            if (!File.Exists(Prefab))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Prefab));
                AssetDatabase.Refresh();
                var root=Make();
                try
                {
                    PrefabUtility.SaveAsPrefabAsset(root, Prefab, out bool saved);
                    if (!saved) throw new InvalidDataException("Could not save " + Prefab);
                }
                finally { Object.DestroyImmediate(root); }
            }
            // Existing prefabs belong to the designer. Rebuilds validate them without overwriting edits.
            var asset=AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
            Validate(asset);
            var page=CreateLayout(asset);
            ValidatePage(page);
            PreviewScene(asset);
            LayoutScene(page);
            AssetDatabase.SaveAssets();
            string cache=Path.GetFullPath(Path.Combine(Application.dataPath, "../../../../build/gui/bundles"));
            Directory.CreateDirectory(cache);
            var request=new AssetBundleBuild {assetBundleName=Bundle,assetNames=new[]{Prefab,Page,Tile,Slot}};
            var report=BuildPipeline.BuildAssetBundles(cache, new[]{request},
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
                BuildTarget.StandaloneWindows64);
            if (!report || report.GetAllDependencies(Bundle).Length!=0) throw new InvalidDataException("Bundle must be self-contained");
            var bytes=File.ReadAllBytes(Path.Combine(cache,Bundle));
            CheckBundle(bytes);
            Bindings(bytes);
            LibraryArtwork.WriteChanged(Path.Combine(LibraryArtwork.Root,"Bundles",Bundle),bytes);
            BuildSpiritBook(cache,asset);
            Debug.Log($"[LibraryGUI] Built {Bundle} ({bytes.Length} bytes), prefab and preview ready");
        }
        public static void Verify()
        {
            CheckBundle(File.ReadAllBytes(Path.Combine(LibraryArtwork.Root,"Bundles",Bundle)));
            CheckBook(File.ReadAllBytes(BookPath));
        }
        static void CheckBundle(byte[] data)
        {
            var bundle=AssetBundle.LoadFromMemory(data);
            if(!bundle) throw new InvalidDataException("Unable to reopen library bundle");
            try
            {
                var gameObject=bundle.LoadAsset<GameObject>(Prefab);
                Validate(gameObject);
                ValidatePage(bundle.LoadAsset<GameObject>(Page));
                Debug.Log("[LibraryGUI] Verified bindings and sprites in reloaded AssetBundle");
            }
            finally { bundle.Unload(true); }
        }
        static void Validate(GameObject root)
        {
            if(!root) throw new InvalidDataException("Search prefab missing");
            foreach(var slot in Slots)
            {
                var node=root.transform.Find(slot.path);
                if (!node || !node.GetComponent(slot.type)) throw new InvalidDataException("Invalid binding "+slot.path);
            }
            var field=root.GetComponentInChildren<TMP_InputField>(true);
            if(!field.placeholder || !field.textComponent || !field.textViewport || field.textComponent.richText)
                throw new InvalidDataException("Search text viewport is not wired");
            var images=root.GetComponentsInChildren<Image>(true);
            if (images.Length<6 || images.Any(i=>!i.sprite || i.type==Image.Type.Sliced && i.sprite.border==Vector4.zero))
                throw new InvalidDataException("Missing sprite or sliced border");
            if (root.GetComponentsInChildren<Component>(true).Any(x=>!x)) throw new InvalidDataException("Missing script");
        }
        static void Bindings(byte[] bytes)
        {
            using var sha=System.Security.Cryptography.SHA256.Create();
            var digest=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            var text=new StringBuilder("// Generated by LibrarySearchBuilder from validated prefab slots.\nusing TMPro;\nusing UnityEngine;\nusing UnityEngine.UI;\nnamespace Aura.Core.Presentation.Library;\ninternal sealed class ArchiveSearchBindings\n{\n");
            text.Append("    internal const string Asset = \"").Append(Prefab).Append("\";\n");
            text.Append("    internal const string PageAsset = \"").Append(Page).Append("\";\n");
            text.Append("    internal const string BundleSha256 = \"").Append(digest).Append("\";\n");
            text.Append("    internal const int PageSize = ").Append(PageSize).Append(";\n");
            text.Append("    internal const int SlotCount = ").Append(SlotCount).Append(";\n");
            foreach(var slot in Slots) text.Append("    internal readonly ").Append(slot.type.Name).Append(' ').Append(slot.key).Append(";\n");
            text.Append("    internal ArchiveSearchBindings(Transform root)\n    {\n");
            foreach(var slot in Slots) text.Append("        ").Append(slot.key).Append(" = root.Find(\"").Append(slot.path).Append("\").GetComponent<").Append(slot.type.Name).Append(">();\n");
            text.Append("    }\n}\n");
            LibraryArtwork.WriteChanged(Path.GetFullPath(Path.Combine(Application.dataPath,"../../../Core/Presentation/Library/ArchiveSearchBindings.g.cs")),
                new UTF8Encoding(false).GetBytes(text.ToString()));
        }
        static void PreviewScene(GameObject asset)
        {
            if (File.Exists(Preview)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Preview));
            AssetDatabase.Refresh();
            var mode=Application.isBatchMode ? NewSceneMode.Single : NewSceneMode.Additive;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,mode);
            try
            {
                var canvas=new GameObject("LibraryPreview",typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(canvas,scene);
                canvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                var scale=canvas.GetComponent<CanvasScaler>();
                scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scale.referenceResolution=new Vector2(1920,1080);
                scale.matchWidthOrHeight=.5f;
                var page=Rect("Parchment",canvas.transform,0,0,786,194);
                page.anchorMin=page.anchorMax=page.pivot=new Vector2(.5f,.5f);
                page.gameObject.AddComponent<Image>().color=new Color32(230,198,142,255);
                var bar=(GameObject)PrefabUtility.InstantiatePrefab(asset,page);
                bar.SetActive(true);
                PrefabUtility.RecordPrefabInstancePropertyModifications(bar);
                if(!EditorSceneManager.SaveScene(scene,Preview))throw new IOException(Preview);
            }
            finally { if (mode==NewSceneMode.Additive) EditorSceneManager.CloseScene(scene,true); }
        }
    }
}
