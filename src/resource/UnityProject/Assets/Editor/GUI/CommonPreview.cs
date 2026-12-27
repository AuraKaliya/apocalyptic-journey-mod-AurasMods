using System;
using Aura.Core.Presentation;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // Open a disposable copy even if a designer is currently editing the saved scene.
        [MenuItem("Aura/GUI/Common/Export preview")]
        public static void Preview()
        {
            var library = Read();
            ValidateSources(library);
            ValidateScene(library);
            var scene = EditorSceneManager.OpenPreviewScene(ScenePath);
            var temporary = new List<Object>();
            try
            {
                var root = scene.GetRootGameObjects().Single(o => o.name == "CoreCommon");
                var canvas = root.GetComponent<Canvas>();
                root.GetComponent<CanvasScaler>().enabled = false;
                var camera = new GameObject("CoreCommonPreview").AddComponent<Camera>();
                SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
                camera.scene = scene;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color32(22, 19, 43, 255);
                camera.orthographic = true;
                camera.orthographicSize = 540;
                camera.transform.position = Vector3.back * 100;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = 100;
                canvas.scaleFactor = 1;
                ConfirmationGuide(root.transform);
                PresetGuide(library, root.transform, temporary);
                SettingsGuide(library, root.transform, temporary);
                ToolCardGuide(library, root.transform, temporary);
                // Measure the same layouts the host styles, including nested and scrollable buttons.
                foreach (Transform page in root.transform) page.gameObject.SetActive(true);
                // An active RectMask2D cannot cull font-free TMP labels even for the first measure pass.
                PreviewText(root, temporary);
                Canvas.ForceUpdateCanvases();
                foreach (RectTransform page in root.transform) LayoutRebuilder.ForceRebuildLayoutImmediate(page);
                ApplyGuide(root, temporary);
                foreach (var page in new[] { "Controls", "Dialogs", "Presets", "Settings", "ToolCards" })
                {
                    foreach (Transform child in root.transform) child.gameObject.SetActive(child.name == page);
                    if (page is "Presets" or "Settings" or "ToolCards") Render(camera, canvas, "Core" + page, 1024, 936);
                    else Render(camera, canvas, page == "Dialogs" ? "CoreDialogs" : "CoreCommon");
                }
                foreach(Transform child in root.transform)child.gameObject.SetActive(false);
                PreviewPicker(camera,canvas,library,temporary);
            }
            finally
            {
                ClosePreview(scene, temporary);
            }
        }

        // Exercise the same two-action template with a short preset prompt and a longer overwrite warning.
        static void ConfirmationGuide(Transform parent)
        {
            var delete = (RectTransform)parent.Find("Dialogs/ConfirmDialog");
            delete.anchoredPosition = new Vector2(-437, 181);
            delete.Find("Message").GetComponent<TMPro.TMP_Text>().text = "删除「星海远行」？删除后无法恢复。";
            delete.Find("Message").GetComponent<TMPro.TMP_Text>().fontSize = 28;
            Anchor((RectTransform)delete.Find("Cancel"), .5f, 0, .5f, 0, -274, 24, -10, 94);
            Anchor((RectTransform)delete.Find("Confirm"), .5f, 0, .5f, 0, 10, 24, 274, 94);
            var replace = Object.Instantiate(delete, delete.parent, false);
            replace.name = "ReplaceDialog";
            replace.anchoredPosition = new Vector2(-437, -181);
            replace.Find("Title").GetComponent<TMPro.TMP_Text>().text = "替换存档";
            replace.Find("Message").GetComponent<TMPro.TMP_Text>().text =
                "世界推演　·　地图进度 3\n开始新冒险会覆盖这份存档，此操作无法撤销。";
            replace.Find("Cancel/Label").GetComponent<TMPro.TMP_Text>().text = "保留并返回";
            replace.Find("Confirm/Label").GetComponent<TMPro.TMP_Text>().text = "替换并新开";
        }

        static void ClosePreview(Scene scene, List<Object> temporary)
        {
            EditorSceneManager.ClosePreviewScene(scene);
            for (int i = temporary.Count - 1; i >= 0; i--)
                if (temporary[i]) Object.DestroyImmediate(temporary[i]);
        }

        static void ApplyGuide(GameObject root, List<Object> temporary)
        {
            var local = Path.Combine(ReferenceAssets,"Resources/icon");
            const string ui = "ui_icons/native/";
            var textures = new Dictionary<string, Texture2D>();
            Sprite Slice(string file, int x, int y, int w, int h, Vector4 border = default)
            {
                var path = Path.Combine(local, file + ".png");
                if (!File.Exists(path)) return null;
                if (!textures.TryGetValue(path, out var texture))
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                    temporary.Add(texture);
                    if (!texture.LoadImage(File.ReadAllBytes(path))) throw new InvalidDataException(path);
                    textures.Add(path, texture);
                }
                var sprite = Sprite.Create(texture, new Rect(x, y, w, h), Vector2.one * .5f, 100, 0,
                    SpriteMeshType.FullRect, border);
                if (!sprite) throw new InvalidDataException(path);
                sprite.hideFlags = HideFlags.HideAndDontSave;
                temporary.Add(sprite);
                return sprite;
            }
            // Sprite rects and borders from build 25641160, ModalWindow and SettingUI.
            var panel = Slice(ui + "商店/信息框", 875, 548, 145, 137, new Vector4(42, 38, 40, 39));
            var action = Slice(ui + "按钮/按钮/按钮_2", 0, 0, 169, 81);
            var icon = Slice(ui + "商店/商店&自由变换信息框", 1107, 1037, 27, 24);
            var emblem = Slice("cardtemplate/template/稀有度/generated/light/1_Normal", 261, 320, 11, 19);
            var check = Slice(ui + "设置菜单栏ui/大设置/设置散件", 210, 779, 28, 28);
            var checkmark = Slice(ui + "设置菜单栏ui/大设置/设置散件", 264, 782, 55, 45);
            var back = Slice(ui + "设置菜单栏ui/大设置/设置散件", 592, 733, 902, 135);
            Debug.Log($"[CoreCommon] Local reference textures available {textures.Count}/5");
            foreach (var image in root.GetComponentsInChildren<Image>(true))
            {
                if(image.GetComponentInParent<CommonSkin>(true)!=null)continue;
                if(image.transform.Find("ToolGlyph")||Aura.Core.Presentation.StudioLayout.UsesOwnFace(image.transform)||image.transform.Find("NodeType")||image.transform.Find("Disclosure"))continue;
                bool buttonRoot = image.transform.Find("Busy");
                if(buttonRoot&&Aura.Core.Presentation.DetailLayout.IsTileAction(image.transform))continue;
                bool wide = image.rectTransform.rect.width >= 312 || image.rectTransform.rect.height > 80;
                Sprite sprite = image.name switch
                {
                    "Actions" or "Fields" or "Heading" or "Studio.CategoriesTitle" or "Studio.PageTitle" or "ConfirmDialog" or "ReplaceDialog" or "ChoiceDialog" => panel,
                    "Rail" or "Library" or "Content" or "Studio.Rail" or "Studio.Content" => back,
                    "Check" => check,
                    "Checkmark" => checkmark,
                    "Emblem" when image.transform.parent.name.EndsWith("Dialog") => emblem,
                    "Icon" when !image.sprite => icon,
                    _ => buttonRoot && !image.transform.Find("Check") && !image.transform.Find("Track") &&
                        !image.transform.Find("Frame") && image.name != "Clear"
                        ? (wide ? panel : action) : null
                };
                if (sprite)
                {
                    image.sprite = sprite;
                    image.type = sprite.border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;
                    if (image.name != "Emblem") image.color = Color.white;
                    if (image.name is "Heading" or "Studio.CategoriesTitle" or "Studio.PageTitle") image.color = new Color(.74f, .71f, .8f);
                }
                if (buttonRoot)
                {
                    if (sprite && sprite == action)
                        Anchor((RectTransform)image.transform.Find("Focus"), .10f, .19f, .90f, .81f);
                    var button = image.gameObject.AddComponent<Button>();
                    button.targetGraphic = image;
                    button.transition = Selectable.Transition.None;
                    button.interactable = image.name != "Waiting" && image.name != "Disabled";
                    if (image.name == "Confirm") image.color *= new Color(1, .70f, .73f);
                    if (image.transform.Find("Frame") || image.transform.Find("Check") || image.transform.Find("Track"))
                        continue;
                    image.color *= image.name switch
                    {
                        "Disabled" or "Waiting" => new Color(.55f, .55f, .58f, .72f),
                        "Pressed" => new Color(.68f, .61f, .55f),
                        "Hover" => Color.white,
                        "Success" => new Color(.71f, 1, .84f),
                        "Failure" => new Color(1, .53f, .46f),
                        _ => new Color(.84f, .81f, .82f)
                    };
                }
            }

        }

        static void PreviewText(GameObject root, List<Object> temporary,Font preferred=null,Library library=null)
        {
            PrepareArt(root,library??Read());
            // The host supplies TMP materials. The clean editor project has no distributed fonts.
            var font = preferred?preferred:Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Arial" }, 36);
            if (!font) throw new InvalidDataException("No local preview font available");
            if(!preferred)temporary.Add(font);
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                // In a font-free project TMP returns from OnDisable before unregistering its
                // clipping target. Only the temporary label should participate in masking.
                text.enabled = false;
                text.RecalculateClipping();
                if (string.IsNullOrEmpty(text.text)&&(!preferred||text.name!="Value")) continue;
                var layer = Rect("PreviewText", text.transform);
                var margin = text.margin;
                Anchor(layer, 0, 0, 1, 1, margin.x, margin.w, -margin.z, -margin.y);
                var label = layer.gameObject.AddComponent<Text>();
                label.font = font;
                label.text = text.text;
                label.fontSize = text.name == "Message" ? 28 : text.transform.parent.name is "Cancel" or "Confirm" ? 26 : Mathf.RoundToInt(text.fontSize);
                bool proof=text.transform.parent.TryGetComponent<CardDisplay>(out _)&&
                    !text.GetComponentInParent<InventoryLayout>(true);
                bool galleryTile=text.transform.parent.name.StartsWith("Studio.ArtPick/",StringComparison.Ordinal);
                if(text.enableAutoSizing&&(proof||galleryTile||text.GetComponentInParent<InventoryLayout>(true)||text.GetComponentInParent<Aura.Core.Presentation.SceneSurface>(true)||
                    text.GetComponentInParent<CardPickerSurface>(true)))
                {
                    label.resizeTextForBestFit=true;
                    label.resizeTextMinSize=Mathf.RoundToInt(text.fontSizeMin);
                    if(proof&&text.name=="Description")
                    {
                        label.resizeTextMinSize=Mathf.FloorToInt(text.fontSizeMax*.61f);
                        label.lineSpacing=.91f;
                        label.text=System.Text.RegularExpressions.Regex.Replace(label.text,@"(?<=[一-龥]) (?=\d)|(?<=\d) (?=[一-龥])","");
                    }
                    label.resizeTextMaxSize=Mathf.RoundToInt(text.fontSizeMax);
                    label.fontSize=label.resizeTextMaxSize;
                }
                label.fontStyle = text.fontStyle.HasFlag(FontStyles.Bold) ? FontStyle.Bold : FontStyle.Normal;
                label.alignByGeometry = true;
                label.alignment = text.alignment == TextAlignmentOptions.MidlineLeft ? TextAnchor.MiddleLeft :
                    text.alignment == TextAlignmentOptions.TopLeft ? TextAnchor.UpperLeft :
                    text.alignment == TextAlignmentOptions.MidlineRight ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter;
                if(text.transform.parent.TryGetComponent<ScrollRect>(out var scroll)&&scroll.content==text.rectTransform&&
                    scroll.transform.parent.TryGetComponent<InventoryPosition>(out var tile)&&tile.Data.Style=="ScrollText")
                {
                    label.alignment=TextAnchor.UpperLeft;
                    label.horizontalOverflow=HorizontalWrapMode.Wrap;
                    scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,Mathf.Max(tile.Data.H,Mathf.Ceil(label.preferredHeight)));
                }
                label.color = text.transform.parent.name == "Disabled" ? Color.gray : text.color;
                label.raycastTarget = false;
                label.supportRichText = false;
                if(text.TryGetComponent<StudioDifference>(out var difference)&&difference.Begin<difference.End&&
                    !label.text.Contains('<')&&!label.text.Contains('>'))
                {
                    label.supportRichText=true;
                    label.text=label.text.Insert(difference.End,"</color>").Insert(difference.Begin,
                        "<color=#"+ColorUtility.ToHtmlStringRGB(difference.Ink)+">");
                }
                if(text.name=="Description"&&text.transform.parent.TryGetComponent<CardDisplay>(out var card))
                    ColorPreviewTerms(label,card.GetComponent<InventoryPosition>().Data.Emphasis);
            }
        }

        // The temporary editor Text has no TMP mesh callback. Mark the same literal ranges,
        // including overlapping terms. Never enable markup on text containing player tags.
        static void ColorPreviewTerms(Text label,string terms)
        {
            string text=label.text;
            if(string.IsNullOrEmpty(terms)||string.IsNullOrEmpty(text)||text.Contains('<')||text.Contains('>'))return;
            var highlight=new bool[text.Length+1];
            foreach(var term in terms.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries))
            {
                int start=0;
                while((start=text.IndexOf(term,start,StringComparison.Ordinal))>=0)
                {
                    int end=start+term.Length;
                    while(start<end)highlight[start++]=true;
                }
            }
            var value=new System.Text.StringBuilder();
            for(int i=0;i<=text.Length;i++)
            {
                if(highlight[i]!=(i!=0&&highlight[i-1]))value.Append(highlight[i]?"<color=#FFCD47>":"</color>");
                if(i<text.Length)value.Append(text[i]);
            }
            label.supportRichText=true;
            label.text=value.ToString();
        }

        static void Render(Camera camera, Canvas canvas, string name, int width = 1920, int height = 1080, Action<Texture2D> verify = null)
        {
            var prior = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                camera.orthographicSize = height * .5f;
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)canvas.transform);
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                pixels.Apply();
                verify?.Invoke(pixels);
                if (string.IsNullOrEmpty(name)) return;
                var path = Path.Combine(Output, name + ".png");
                LibraryArtwork.WriteChanged(path, pixels.EncodeToPNG());
                Debug.Log("[CoreCommon] Rendered " + path);
            }
            finally
            {
                RenderTexture.active = prior;
                camera.targetTexture = null;
                Object.DestroyImmediate(pixels);
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
