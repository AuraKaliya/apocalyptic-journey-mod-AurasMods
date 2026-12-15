using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // Editor-only layout probes. They exercise authored RectTransforms, not the game's TMP
        // materials, input routing, native animations or device-specific safe areas.
        static void CheckLayouts(Library library)
        {
            var scene = EditorSceneManager.OpenPreviewScene(ScenePath);
            var temporary = new List<Object>();
            try
            {
                var root = scene.GetRootGameObjects().Single(o => o.name == "CoreCommon");
                var canvas = root.GetComponent<Canvas>();
                var scaler = root.GetComponent<CanvasScaler>();
                scaler.enabled = false;
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.scaleFactor = 1;
                var frame = (RectTransform)root.transform;
                ConfirmationGuide(frame);
                PresetGuide(library, frame, temporary);
                SettingsGuide(library, frame, temporary);
                ToolCardGuide(library, frame, temporary);
                foreach (Transform page in frame) page.gameObject.SetActive(true);
                PreviewText(root, temporary);
                var presets = frame.Find("Presets");
                var rail = presets.Find("Rail");
                var list = presets.Find("Library/PresetsList").GetComponent<ScrollRect>();
                var cases = new[]
                {
                    (1280, 720), (1600, 900), (1920, 1080), (2560, 1440), (2520, 1080), (2560, 1080)
                };
                foreach (var (width, height) in cases)
                {
                    var reference = scaler.referenceResolution;
                    // Match CanvasScaler.ScaleWithScreenSize in the Core overlay.
                    float factor = Mathf.Pow(2, Mathf.Lerp(Mathf.Log(width / reference.x, 2),
                        Mathf.Log(height / reference.y, 2), scaler.matchWidthOrHeight));
                    frame.sizeDelta = new Vector2(width / factor, height / factor);
                    Rebuild(frame);
                    // The preview uses a local font. Measure after horizontal layout and reserve
                    // vertical space for wrapping, just as FloatingCaptionLayout does at runtime.
                    CheckToolCards(frame.Find("ToolCards"));
                    var japanese = Stress(rail.Find("Category-media"), "ワークショップ");
                    Stress(rail.Find("Category-records"), "記録とリプレイ");
                    Stress(rail.Find("Category-system"), "Advanced & diagnostics");
                    Stress(list.content.Find("Preset4"), "星海远行 · An adventure with friends · " +
                        "旅の記録を残しながら仲間と探索するための長いプリセット名 · 多行文字排版与滚动检查");
                    Rebuild(frame);
                    foreach (Transform page in frame)
                    {
                        Inside(frame, (RectTransform)page);
                        foreach (RectTransform panel in page) Inside((RectTransform)page, panel);
                    }
                    foreach (var layout in root.GetComponentsInChildren<HorizontalOrVerticalLayoutGroup>())
                        foreach (RectTransform child in layout.transform)
                            if (child.gameObject.activeSelf) Inside((RectTransform)layout.transform, child);
                    foreach (var label in root.GetComponentsInChildren<Text>())
                    {
                        if (label.text.Contains(@"\n")) throw new InvalidDataException("Escaped line break in sample " + label.name);
                        if (label.rectTransform.rect.width <= 0 || label.preferredHeight <= 0 ||
                            label.preferredHeight > label.rectTransform.rect.height + 1)
                            throw new InvalidDataException($"{width}x{height} clipped label {label.text} " +
                                $"({label.rectTransform.rect.size}, need {label.preferredHeight})");
                    }
                    foreach (var scroll in root.GetComponentsInChildren<ScrollRect>())
                    {
                        var content = scroll.content;
                        if (content.childCount == 0) throw new InvalidDataException("Empty sample list " + scroll.name);
                        scroll.verticalNormalizedPosition = 1;
                        Inside(scroll.viewport, (RectTransform)content.GetChild(0));
                        scroll.verticalNormalizedPosition = 0;
                        Inside(scroll.viewport, (RectTransform)content.GetChild(content.childCount - 1));
                        scroll.verticalNormalizedPosition = 1;
                    }
                    Debug.Log($"[CoreCommon] Editor layout {width}x{height} passed, Japanese category " +
                        $"{japanese.preferredWidth:0.#}/{japanese.rectTransform.rect.width:0.#}, wrapped rows and scroll endpoints verified");
                }
            }
            finally { ClosePreview(scene, temporary); }
        }

        static void Rebuild(RectTransform frame)
        {
            Canvas.ForceUpdateCanvases();
            foreach (var layout in frame.GetComponentsInChildren<HorizontalOrVerticalLayoutGroup>())
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)layout.transform);
            Canvas.ForceUpdateCanvases();
        }

        static Text Stress(Transform item, string value)
        {
            var caption = item.GetComponentInChildren<Text>();
            caption.text = value;
            var size = item.GetComponent<LayoutElement>();
            float inset = ((RectTransform)item).rect.height - caption.rectTransform.rect.height;
            size.preferredHeight = Mathf.Max(size.minHeight, Mathf.Ceil(caption.preferredHeight + inset) + 8);
            return caption;
        }

        static void Inside(RectTransform host, RectTransform child)
        {
            var corners = new Vector3[4];
            child.GetWorldCorners(corners);
            var bounds = host.rect;
            if (child.rect.width <= 0 || child.rect.height <= 0)
                throw new InvalidDataException("Empty " + host.name + "/" + child.name);
            foreach (var world in corners)
            {
                var point = host.InverseTransformPoint(world);
                if (point.x < bounds.xMin - 1 || point.x > bounds.xMax + 1 ||
                    point.y < bounds.yMin - 1 || point.y > bounds.yMax + 1)
                    throw new InvalidDataException($"{host.name}/{child.name} exceeds {bounds} at {point}");
            }
        }
    }
}
