using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        const string ScenePath = "Assets/Preview/Components/CoreCommon.unity";
        static string Output => Path.GetFullPath(Path.Combine(Application.dataPath, "../../../../build/gui"));
        static string Resource => Path.GetFullPath(Path.Combine(Application.dataPath, "../../Core/GUI"));
        static string Manifest => Path.Combine(Resource, "Manifests/Common.json");
        static string Bindings => Path.GetFullPath(Path.Combine(Application.dataPath, "../../../Core/GUI/Rendering/CommonBindings.g.cs"));

        [Serializable] sealed class Slot
        {
            public string name = "", path = "", type = "";
        }

        [Serializable] sealed class Definition
        {
            public string id = "", asset = "";
            public Slot[] slots = Array.Empty<Slot>();
            public string PathOf(string name) => slots.Single(s => s.name == name).path;
        }

        [Serializable] sealed class Library
        {
            [NonSerialized] public bool temporaryExamples;
            [NonSerialized] public Aura.Core.Presentation.CommonTheme theme;
            public int schema = 0;
            public string owner = "", bundle = "";
            public Definition[] components = Array.Empty<Definition>();
            public string[] Assets => components.Select(c => c.asset).ToArray();
            public string BundlePath => Path.Combine(Resource, "Bundles", bundle);
            public Definition this[string id] => components.Single(c => c.id == id);
            public GameObject Prefab(string id) => AssetDatabase.LoadAssetAtPath<GameObject>(this[id].asset);
        }

        static readonly Type[] Allowed =
        {
            typeof(RectTransform), typeof(CanvasRenderer), typeof(LayoutElement), typeof(Image),
            typeof(TextMeshProUGUI), typeof(TMP_InputField), typeof(RectMask2D), typeof(ScrollRect),
            typeof(HorizontalLayoutGroup), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter), typeof(CanvasGroup)
        };

        static Library Read()
        {
            var library = JsonUtility.FromJson<Library>(File.ReadAllText(Manifest));
            if (library.schema != 1 || library.owner != "Core" || library.bundle != "core-common.bundle")
                throw new InvalidDataException(Manifest);
            var ids = new HashSet<string>();
            foreach (var component in library.components)
            {
                if (!Regex.IsMatch(component.id, @"^[A-Z][a-zA-Z0-9]+$") || !ids.Add(component.id) ||
                    !Regex.IsMatch(component.asset, @"^Assets/Core/GUI/Common/[A-Za-z]+/Prefabs/" + component.id + @"\.prefab$"))
                    throw new InvalidDataException("Invalid or duplicate component " + component.id);
                var names = new HashSet<string>();
                foreach (var slot in component.slots)
                {
                    if (!Regex.IsMatch(slot.name, @"^[A-Z][a-zA-Z0-9]+$") || !names.Add(slot.name) ||
                        !Regex.IsMatch(slot.path, @"^(?:[A-Za-z0-9_]+(?:/[A-Za-z0-9_]+)*)?$") ||
                        (slot.type != "TextButton" && !Allowed.Any(t => t.Name == slot.type)))
                        throw new InvalidDataException("Invalid or duplicate slot " + component.id + "." + slot.name);
                }
            }
            if (!ids.SetEquals(new[] { "Label", "TextButton", "ToggleButton", "InputField", "Switch", "Tab", "Segment",
                "SearchBox", "Heading", "Section", "Row", "Column", "Scroll", "ConfirmDialog", "ChoiceDialog", "ControlTheme" }))
                throw new InvalidDataException("Incomplete common component set");
            return library;
        }

        [MenuItem("Aura/GUI/Common/Build")]
        public static void Build()
        {
            var library = Read();
            ImportCommonArt(library);
            foreach (var path in library.Assets.Append(ScenePath)) Directory.CreateDirectory(Path.GetDirectoryName(path));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            // Only fill absent assets. Inspector edits and nested overrides remain authoritative.
            foreach (var component in library.components)
            {
                if (File.Exists(component.asset))
                {
                    if(component.id=="ControlTheme")
                    {
                        var palette=PrefabUtility.LoadPrefabContents(component.asset);
                        try
                        {
                            if(ExtendTheme(palette))
                            {
                                PrefabUtility.SaveAsPrefabAsset(palette,component.asset,out bool updated);
                                if(!updated)throw new IOException(component.asset);
                            }
                        }
                        finally { PrefabUtility.UnloadPrefabContents(palette); }
                    }
                    continue;
                }
                var root = component.id=="ControlTheme" ? MakeTheme() : Make(library, component.id);
                try
                {
                    PrefabUtility.SaveAsPrefabAsset(root, component.asset, out bool saved);
                    if (!saved) throw new IOException(component.asset);
                }
                finally { Object.DestroyImmediate(root); }
            }
            ValidateSources(library);
            EnsureScene(library);
            ValidateScene(library);
            string cache = Path.Combine(Output, "core-common");
            Directory.CreateDirectory(cache);
            var build = new AssetBundleBuild { assetBundleName = library.bundle, assetNames = library.Assets };
            var report = BuildPipeline.BuildAssetBundles(cache, new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.StandaloneWindows64);
            if (!report || report.GetAllDependencies(library.bundle).Length > 0)
                throw new InvalidDataException("Standalone common bundle build failed");
            var bytes = File.ReadAllBytes(Path.Combine(cache, library.bundle));
            CheckBundle(library, bytes);
            LibraryArtwork.WriteChanged(Bindings, new UTF8Encoding(false).GetBytes(Generate(library, bytes)));
            LibraryArtwork.WriteChanged(library.BundlePath, bytes);
            Debug.Log($"[CoreCommon] Built {library.bundle} ({bytes.Length} bytes) and generated CommonBindings");
        }

        [MenuItem("Aura/GUI/Common/Verify")]
        public static void Verify()
        {
            var library = Read();
            ValidateSources(library);
            ValidateScene(library);
            var bytes = File.ReadAllBytes(library.BundlePath);
            CheckBundle(library, bytes);
            if (File.ReadAllText(Bindings).Replace("\r\n", "\n") != Generate(library, bytes))
                throw new InvalidDataException("Common prefab, manifest, bindings or bundle changed. Rebuild Core Common.");
            CheckLayouts(library);
            Debug.Log("[CoreCommon] Verified common bindings, preview sources and bundle digest");
        }

        static void ValidateSources(Library library)
        {
            // Check the direct references of every included prefab. Recursing through the
            // package's MonoScripts also visits their Inspector gizmos, which Unity strips.
            var assets = library.Assets;
            var artwork = VerifyCommonArt(library);
            foreach (string dependency in AssetDatabase.GetDependencies(assets, false))
            {
                if (assets.Contains(dependency) || artwork.Contains(dependency) || AssetDatabase.GetMainAssetTypeAtPath(dependency) == typeof(MonoScript)) continue;
                throw new InvalidDataException("Unexpected common bundle dependency " + dependency);
            }
            foreach (var item in library.components) Validate(library, item, library.Prefab(item.id), true);
        }

        static void CheckBundle(Library library, byte[] bytes)
        {
            var bundle = AssetBundle.LoadFromMemory(bytes);
            if (!bundle) throw new InvalidDataException(library.bundle);
            try
            {
                if (!new HashSet<string>(bundle.GetAllAssetNames(), StringComparer.OrdinalIgnoreCase).SetEquals(library.Assets) ||
                    bundle.GetAllScenePaths().Length > 0) throw new InvalidDataException("Unexpected common bundle contents");
                foreach (var component in library.components)
                    Validate(library, component, bundle.LoadAsset<GameObject>(component.asset), false);
                Debug.Log($"[CoreCommon] Reloaded {library.components.Length} prefabs and verified all slots");
            }
            finally { bundle.Unload(true); }
        }

        static Transform Resolve(Transform root, string path)
        {
            if (path.Length == 0) return root;
            var node = root.Find(path);
            if (!node) throw new InvalidDataException(root.name + " is missing " + path);
            return node;
        }

        static void Validate(Library library, Definition component, GameObject root, bool source)
        {
            if (!root || root.activeSelf || root.name != component.id) throw new InvalidDataException(component.asset);
            foreach (var part in root.GetComponentsInChildren<Component>(true))
            {
                if (!part || !Allowed.Contains(part.GetType()))
                    throw new InvalidDataException(component.id + " contains a missing or unsupported component " + part);
                if (part is Image image && ((component.id=="ControlTheme" ? !image.sprite || image.sprite.name!=image.name : image.sprite!=null) || image.raycastTarget && image.transform != root.transform &&
                    !component.slots.Any(s => s.type == "TextButton" && image.transform == root.transform.Find(s.path))) ||
                    part is TMP_Text text && (text.font || !string.IsNullOrEmpty(text.text) || text.raycastTarget))
                    throw new InvalidDataException(component.id + " includes a sprite, font, sample text or blocking caption at " + part.name);
                if (part is CanvasGroup group && (group.blocksRaycasts || group.interactable))
                    throw new InvalidDataException(component.id + " has an interactive decoration at " + part.name);
                if (part is RectTransform rect && rect.Cast<Transform>().GroupBy(t => t.name).Any(g => g.Count() > 1))
                    throw new InvalidDataException(component.id + " has ambiguous child names under " + rect.name);
                if (source && part is MonoBehaviour)
                {
                    using var serialized = new SerializedObject(part);
                    var property = serialized.GetIterator();
                    while (property.Next(true))
                        if (property.name == "m_Calls" && property.isArray && property.arraySize != 0)
                            throw new InvalidDataException(component.id + " has persistent events on " + part.name);
                }
            }
            CheckSlots(library, component, root.transform, source);
            Transform Node(string name) => Resolve(root.transform, component.PathOf(name));
            if (root.TryGetComponent<TMP_InputField>(out var field) &&
                (field.targetGraphic != root.GetComponent<Image>() || field.textViewport != Node("Viewport") ||
                 !field.textViewport.GetComponent<RectMask2D>() || field.textComponent != Node("Value").GetComponent<TextMeshProUGUI>() ||
                 field.placeholder != Node("Hint").GetComponent<TextMeshProUGUI>() || field.richText || !string.IsNullOrEmpty(field.text)))
                throw new InvalidDataException("Incorrect common input references");
            if (root.TryGetComponent<ScrollRect>(out var scroll) &&
                (scroll.viewport != Node("Viewport") || !scroll.viewport.GetComponent<RectMask2D>() ||
                 scroll.content != Node("Content") || scroll.content.childCount != 0 || !scroll.vertical || scroll.horizontal ||
                 scroll.content.GetComponent<ContentSizeFitter>().verticalFit != ContentSizeFitter.FitMode.PreferredSize))
                throw new InvalidDataException("Incorrect common scroll references");
            if (component.id == "ChoiceDialog" && Node("Body").childCount != 0)
                throw new InvalidDataException("ChoiceDialog body must be available for Core");
        }

        static void CheckSlots(Library library, Definition item, Transform root, bool source)
        {
            foreach (var slot in item.slots)
            {
                var node = Resolve(root, slot.path);
                if (slot.type == "TextButton")
                {
                    if (item.id is not ("ConfirmDialog" or "SearchBox") || node.gameObject.activeSelf != (item.id == "ConfirmDialog") ||
                        source && PrefabUtility.GetCorrespondingObjectFromOriginalSource(node.gameObject) != library.Prefab(slot.type))
                        throw new InvalidDataException(item.id + " has an incorrect nested " + slot.type + " at " + slot.path);
                    CheckSlots(library, library[slot.type], node, source);
                    continue;
                }
                var type = Allowed.Single(t => t.Name == slot.type);
                if (!node.GetComponent(type)) throw new InvalidDataException($"{item.id}.{slot.name} requires {type.Name} at {slot.path}");
                if (type == typeof(Image))
                {
                    bool blocking = slot.name == "Background" && item.id is not ("Row" or "Column" or "Heading" or "Section");
                    if (node.GetComponent<Image>().raycastTarget != blocking)
                        throw new InvalidDataException($"{item.id}.{slot.name} has incorrect raycast settings");
                    if (slot.name == "Focus" || slot.name == "Frame" || slot.name == "Selection" && item.id is "Tab" or "Segment")
                    {
                        int count = slot.name == "Focus" ? 8 : 4;
                        if (!node.GetComponent<CanvasGroup>() || node.childCount < count ||
                            slot.name != "Selection" && node.GetComponent<Image>().color.a > 0)
                            throw new InvalidDataException($"{item.id}.{slot.name} needs a passive group with {count} edges");
                    }
                    if (slot.name is "Focus" or "Busy" or "Selection" or "Icon" or "Checkmark" or "Empty")
                        if (node.gameObject.activeSelf) throw new InvalidDataException($"{item.id}.{slot.name} should start hidden");
                }
            }
        }

        static string Generate(Library library, byte[] bytes)
        {
            using var sha = SHA256.Create();
            string Hash(byte[] data) => BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
            // A layout-only edit can keep every slot intact but make the existing bundle obsolete.
            // Include the manifest first, then its ordered prefabs. Ignore checkout line endings.
            string sources = string.Join("\0", library.Assets.Prepend(Manifest)
                .Select(path => File.ReadAllText(path).Replace("\r\n", "\n")));
            var code = new StringBuilder();
            void Line(string line) => code.Append(line).Append('\n');
            Line("// Generated by CoreCommonBuilder from Manifests/Common.json and the reloaded prefabs.");
            Line("// Manifest and prefabs SHA-256 (LF): " + Hash(Encoding.UTF8.GetBytes(sources)));
            Line("// Control artwork SHA-256: " + ArtDigest());
            Line("using TMPro;");
            Line("using UnityEngine;");
            Line("using UnityEngine.UI;");
            Line("namespace Aura.Core.Presentation;");
            Line("internal static class CommonBindings");
            Line("{");
            Line($"    internal const string BundleName = \"{library.bundle}\";");
            Line($"    internal const string BundleSha256 = \"{Hash(bytes)}\";");
            Line("    internal static readonly string[] Assets = { " + string.Join(", ", library.components.Select(c => c.id + ".Asset")) + " };");
            Line("    private static T Require<T>(Transform root, string path) where T : UnityEngine.Component");
            Line("    {");
            Line("        var node = path.Length == 0 ? root : root.Find(path);");
            Line("        if (node != null && node.TryGetComponent<T>(out var result)) return result;");
            Line("        throw new System.IO.InvalidDataException(root.name + \"/\" + path + \" requires \" + typeof(T).Name);");
            Line("    }");
            foreach (var item in library.components)
            {
                Line($"    internal sealed class {item.id}");
                Line("    {");
                Line($"        internal const string Asset = \"{item.asset}\";");
                foreach (var slot in item.slots) Line($"        internal readonly {slot.type} {slot.name};");
                Line($"        internal {item.id}(Transform root)");
                Line("        {");
                foreach (var slot in item.slots)
                    Line(slot.type == "TextButton"
                        ? $"            {slot.name} = new TextButton(Require<RectTransform>(root, \"{slot.path}\"));"
                        : $"            {slot.name} = Require<{slot.type}>(root, \"{slot.path}\");");
                Line("        }");
                Line("    }");
            }
            Line("}");
            return code.ToString();
        }
    }
}
