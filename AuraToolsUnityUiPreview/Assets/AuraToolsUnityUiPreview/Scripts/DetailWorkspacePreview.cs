using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using AuraTools.DetailUi;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuraTools.UnityUiPreview
{
    // Uses the production layout components and palette synchronized by the builder.
    // Records below are fixtures: no game data, configuration writes or native media playback.
    internal static class DetailWorkspacePreview
    {
        internal static IEnumerator CaptureSuite(string output, List<PreviewCaptureResult> results, List<string> errors)
        {
            var dimensions = new[] { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(922, 838), new Vector2Int(1024, 640) };
            foreach (var kind in new[] { "logging", "role-cg", "presets", "health", "records" })
            foreach (var size in dimensions)
            {
                var name = "detail-" + kind + "-" + size.x + "x" + size.y;
                var cameraObject = new GameObject("DetailCamera");
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.transform.position = new Vector3(0, 0, -100);
                camera.orthographic = true; camera.orthographicSize = size.y / 2f;
                camera.aspect = (float)size.x / size.y;
                camera.cullingMask = 1 << 30;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = ToolboxVisualSpec.Workspace;
                var target = new RenderTexture(size.x, size.y, 24);
                camera.targetTexture = target;
                var canvasObject = new GameObject("DetailCanvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
                var canvas = canvasObject.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = camera;
                ((RectTransform)canvas.transform).sizeDelta = size;
                var window = Build(canvas.transform, kind);
                foreach (var transform in canvasObject.GetComponentsInChildren<Transform>(true)) transform.gameObject.layer = 30;
                yield return null;
                // Text and nested rows need width calculation before their content-height pass.
                for (var pass = 0; pass < 4; pass++)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)window.transform);
                    Canvas.ForceUpdateCanvases();
                }
                yield return new WaitForEndOfFrame();
                var caseErrors = Validate(window, kind, size.x);
                var close = window.transform.Find("Header/Close").GetComponent<Button>();
                var point = camera.WorldToScreenPoint(close.transform.position);
                var hits = new List<RaycastResult>();
                canvasObject.GetComponent<GraphicRaycaster>().Raycast(new PointerEventData(EventSystem.current) { position = point }, hits);
                if (hits.Count == 0 || !hits[0].gameObject.transform.IsChildOf(window.transform)) caseErrors.Add("window does not own close hit target");
                close.onClick.Invoke();
                if (window.activeSelf) caseErrors.Add("close did not hide the workspace");
                window.SetActive(true);
                Canvas.ForceUpdateCanvases();
                var path = Path.Combine(output, name + ".png");
                var previous = RenderTexture.active;
                RenderTexture.active = target;
                camera.Render();
                var image = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0); image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
                RenderTexture.active = previous;
                int rendered = 0;
                var pixels = image.GetPixels32();
                var background = (Color32)ToolboxVisualSpec.Workspace;
                for (int pixel = 0; pixel < pixels.Length; pixel += 4)
                    if (Mathf.Abs(pixels[pixel].r-background.r)+Mathf.Abs(pixels[pixel].g-background.g)+Mathf.Abs(pixels[pixel].b-background.b)>12) rendered++;
                if (rendered < 1000) caseErrors.Add("layout fixture has no rendered content");
                results.Add(new PreviewCaptureResult { name = name, file = path, width = size.x, height = size.y,
                    nonBackgroundSamples = rendered, errors = caseErrors.ToArray(), sha256 = Hash(path), evidence = "layout-fixture-not-production-page" });
                foreach (var error in caseErrors) errors.Add(name + ": " + error);
                canvasObject.SetActive(false);
                UnityEngine.Object.Destroy(canvasObject); UnityEngine.Object.Destroy(cameraObject);
                UnityEngine.Object.Destroy(target); UnityEngine.Object.Destroy(image);
                yield return null;
            }
        }

        private static GameObject Build(Transform parent, string kind)
        {
            var window = PreviewUi.Stretch("DetailWorkspace", parent, new Vector4(12, 12, 12, 12));
            PreviewUi.Image(window, ToolboxVisualSpec.Workspace);
            Stack(window, new RectOffset(24, 24, 16, 16), 16);
            var header = Row(window.transform, "Header", 64);
            ActionButton(header.transform, "返回", () => window.SetActive(false), 80);
            var title = Label(header.transform, Title(kind), 24, ToolboxVisualSpec.Text, true, true);
            title.GetComponent<LayoutElement>().minHeight = 40;
            var close = ActionButton(header.transform, "×", () => window.SetActive(false), 42);
            close.name = "Close";
            switch (kind)
            {
                case "logging": BuildLogging(window.transform); break;
                case "role-cg": BuildCg(window.transform); break;
                case "presets": BuildPresets(window.transform); break;
                case "health": BuildHealth(window.transform); break;
                default: BuildRecords(window.transform); break;
            }
            return window;
        }

        private static string Title(string kind)
        {
            switch (kind) { case "logging": return "文件日志设置"; case "role-cg": return "角色 CG 配置";
                case "presets": return "妙妙方案库"; case "health": return "MOD 健康检查"; default: return "对局资料库"; }
        }

        private static void BuildLogging(Transform parent)
        {
            var content = Scroll(parent, "Logging");
            var columns = Node("Sections", content); columns.AddComponent<ToolboxSectionLayout>();
            var general = Section(columns.transform, "记录内容", "决定要保存哪些日志。");
            Label(general, "更改选项后会立即保存", 16, ToolboxVisualSpec.MutedText);
            ToggleRow(general, "写入妙妙工具文件日志", true);
            ToggleRow(general, "性能诊断（重启后完整生效）", false);
            Field(general, "最低记录等级", "一般  ▾");
            ToggleRow(general, "同时记录控制台命令", true);
            var engine = Section(columns.transform, "游戏引擎", "按日志类型筛选引擎输出。");
            ToggleRow(engine, "同时记录游戏引擎日志", true);
            var types = Row(engine, "Types");
            foreach (var label in new[] { "一般", "警告", "错误", "异常", "断言" })
            {
                var pair = Row(types.transform, "Type-" + label);
                PreviewUi.Fixed(pair, 100, 48);
                PreviewToolboxCheckboxControl.Create(pair.transform, true, _ => { }, 28);
                Label(pair.transform, label, 16, ToolboxVisualSpec.Text);
            }
            Field(engine, "堆栈信息", "仅错误  ▾");
            var storage = Section(columns.transform, "写入与存储", "控制缓存和写入频率，或打开日志目录。");
            Field(storage, "缓存记录数", "4096"); Field(storage, "写入间隔（毫秒）", "500");
            ActionButton(storage, "打开日志目录", null, 144);
        }

        private static void BuildCg(Transform parent)
        {
            Transform controls, content; Split(parent, out controls, out content);
            controls = Section(controls, "角色与触发", "选择角色及触发场景，在资源列表中预览和调整 CG。");
            Field(controls, "角色", "乌娜  ▾"); ToggleRow(controls, "联机同步", true);
            var tabs = Row(controls, "Triggers");
            foreach (var name in new[] { "技能", "美餐", "低生命" }) ActionButton(tabs.transform, name, null, name == "低生命" ? 80 : 72);
            Field(controls, "触发技能", "白曜圣祷  ▾");
            Label(controls, "3 个可用资源", 16, ToolboxVisualSpec.MutedText);
            ActionButton(controls, "导入图片", null, 104); ActionButton(controls, "恢复默认", null, 104);
            foreach (var name in new[] { "白曜圣祷", "星火祈愿", "我的乌娜 CG · 暮光中的归途" })
            {
                var row = Row(content, name, 88, true);
                var thumb = Node("Thumbnail", row.transform); PreviewUi.Fixed(thumb, 64, 64);
                PreviewUi.Image(thumb, ToolboxVisualSpec.Control);
                PreviewUi.FillText("Symbol", thumb.transform, "✦", 30, TextAnchor.MiddleCenter, ToolboxVisualSpec.Accent, Vector4.zero);
                Identity(row.transform, name, name == "白曜圣祷" ? "Terrias · 默认资源 · 已选择" : "玩家资源");
                ActionButton(row.transform, "预览", null, 68); ActionButton(row.transform, "选择", null, 72); ActionButton(row.transform, "调整", null, 68);
            }
        }

        private static void BuildPresets(Transform parent)
        {
            Transform sidebar, content; Split(parent, out sidebar, out content);
            var create = Section(sidebar, "保存与导入", "将当前工具配置保存为方案，或导入已有方案。");
            Field(create, "方案名称", "我的妙妙方案");
            var actions = Row(create, "Actions"); ActionButton(actions.transform, "保存当前", null, 96); ActionButton(actions.transform, "导入", null, 76);
            ActionButton(create, "配置范围", null, 96);
            var options = Section(sidebar, "方案库设置"); Field(options, "保留上限", "32"); ActionButton(options, "应用", null, 64);
            for (int i = 0; i < 8; i++)
            {
                var row = Row(content, "Preset-" + i, 80, true);
                Identity(row.transform, i == 0 ? "日常冒险 · 音画与表现" : "妙妙方案 " + (i + 1), "12 个模块 · 预检后显示差异");
                ActionButton(row.transform, "预检", null, 72); ActionButton(row.transform, "复制", null, 68);
                ActionButton(row.transform, "重命名", null, 82); ActionButton(row.transform, "删除", null, 68);
            }
        }

        private static void BuildHealth(Transform parent)
        {
            var toolbar = Row(parent, "Toolbar");
            Label(toolbar.transform, "需要处理 2 项", 16, ToolboxVisualSpec.Warning, flexible: true);
            ActionButton(toolbar.transform, "重新扫描", null, 96); ActionButton(toolbar.transform, "导出报告", null, 96);
            Transform issues, details; Split(parent, out issues, out details);
            var row = Row(issues, "Issue", 96, true);
            Identity(row.transform, "警告 · 扩展内容", "当前资源目录缺少一份音频文件，部分角色无法播放配置的背景音乐。");
            ActionButton(row.transform, "查看详情", null, 96);
            row = Row(issues, "Info", 96, true); Identity(row.transform, "信息 · 玩家资源", "发现重复的资源名称。");
            ActionButton(row.transform, "查看详情", null, 96);
            var section = Section(details, "扩展内容");
            Label(section, "警告", 16, ToolboxVisualSpec.Warning);
            Label(section, "当前资源目录缺少一份音频文件，部分角色无法播放配置的背景音乐。请检查该 MOD 的资源是否完整，然后重新扫描。此处保留完整问题说明，长文本会根据可用宽度自然换行。", 16, ToolboxVisualSpec.Text);
            Label(section, "相关文件：Audio/角色背景音乐.ogg", 16, ToolboxVisualSpec.MutedText);
        }

        private static void BuildRecords(Transform parent)
        {
            var toolbar = Row(parent, "Filters");
            foreach (var name in new[] { "自动记录", "收藏", "冒险" }) ActionButton(toolbar.transform, name, null, 112);
            Label(toolbar.transform, "共 24 场对局", 16, ToolboxVisualSpec.MutedText, flexible: true);
            ActionButton(toolbar.transform, "刷新", null, 72);
            var content = Scroll(parent, "Records");
            for (int i = 0; i < 24; i++)
            {
                var row = Row(content, "Record-" + i, 88, true);
                PreviewToolboxCheckboxControl.Create(row.transform, i == 0, _ => { }, 28);
                Identity(row.transform, (i % 2 == 0 ? "星海遗迹 · 最后的守望者" : "逐日之旅 · 失落花园") + "  ·  胜利", "2026-09-21 19:30  ·  8 回合  ·  DPT 1280  ·  可回放");
                ActionButton(row.transform, "收藏", null, 68); ActionButton(row.transform, "分析", null, 68); ActionButton(row.transform, "回放", null, 68);
            }
        }

        private static GameObject Node(string name, Transform parent) => PreviewUi.Stretch(name, parent, Vector4.zero);
        private static void Stack(GameObject root, RectOffset padding, float spacing)
        {
            var group = root.AddComponent<VerticalLayoutGroup>(); group.padding = padding; group.spacing = spacing;
            group.childControlWidth = group.childControlHeight = true; group.childForceExpandWidth = true; group.childForceExpandHeight = false;
        }
        private static GameObject Row(Transform parent, string name, float minimum = 50, bool surface = false)
        {
            var root = Node(name, parent); PreviewUi.Fixed(root, 0, minimum);
            var group = root.AddComponent<ToolboxFlowLayout>(); group.spacing = 12; group.padding = new RectOffset(surface ? 16 : 0, surface ? 16 : 0, 8, 8);
            group.childForceExpandWidth = group.childForceExpandHeight = false;
            if (surface) PreviewUi.Image(root, ToolboxVisualSpec.Row);
            return root;
        }
        private static Text Label(Transform parent, string value, int size, Color color, bool bold = false, bool flexible = false)
        {
            var root = Node("Text", parent); var text = PreviewUi.Text(root, value, size, TextAnchor.MiddleLeft, color);
            if (bold) text.fontStyle = FontStyle.Bold;
            var layout = root.AddComponent<LayoutElement>(); layout.minHeight = 24;
            if (flexible) { layout.flexibleWidth = 1; layout.minWidth = 100; }
            return text;
        }
        private static Button ActionButton(Transform parent, string label, UnityEngine.Events.UnityAction clicked, float width)
        {
            bool primary = label == "保存当前" || label == "重新扫描";
            var button = PreviewUi.Button(label, parent, label, clicked, primary ? ToolboxVisualSpec.Accent : ToolboxVisualSpec.Control,
                primary ? Color.Lerp(ToolboxVisualSpec.Accent, Color.white, .15f) : ToolboxVisualSpec.RowHighlighted, 16);
            if (primary) { var text = button.GetComponentInChildren<Text>(); text.color = ToolboxVisualSpec.Workspace; text.fontStyle = FontStyle.Bold; }
            PreviewUi.Fixed(button.gameObject, width, 40); return button;
        }
        private static Transform Section(Transform parent, string title, string description = "")
        {
            var root = Node("Section-" + title, parent); PreviewUi.Image(root, ToolboxVisualSpec.Row);
            Stack(root, new RectOffset(24, 24, 16, 24), 12);
            var heading = Label(root.transform, title, 20, ToolboxVisualSpec.Text, true); PreviewUi.Fixed(heading.gameObject, 0, 40);
            if (description.Length > 0) Label(root.transform, description, 16, ToolboxVisualSpec.MutedText);
            return root.transform;
        }
        private static void Identity(Transform parent, string title, string detail)
        {
            var root = Node("Identity", parent); Stack(root, new RectOffset(), 4);
            var size = PreviewUi.Flexible(root, 1, 0); size.minWidth = 200;
            Label(root.transform, title, 18, ToolboxVisualSpec.Text, true); Label(root.transform, detail, 16, ToolboxVisualSpec.MutedText);
        }
        private static void Field(Transform parent, string label, string value)
        {
            var row = Row(parent, "Field-" + label); Label(row.transform, label, 16, ToolboxVisualSpec.Text, flexible: true);
            ActionButton(row.transform, value, null, 160);
        }
        private static void ToggleRow(Transform parent, string label, bool enabled)
        {
            var row = Row(parent, "Toggle"); PreviewToolboxCheckboxControl.Create(row.transform, enabled, _ => { }, 28);
            Label(row.transform, label, 16, ToolboxVisualSpec.Text, flexible: true);
        }
        private static void Split(Transform parent, out Transform sidebar, out Transform content)
        {
            var root = Node("Split", parent); root.AddComponent<ToolboxSplitLayout>();
            sidebar = Scroll(root.transform, "Sidebar"); content = Scroll(root.transform, "Content");
        }
        private static Transform Scroll(Transform parent, string name)
        {
            var root = Node(name, parent); PreviewUi.Flexible(root, 1, 1);
            PreviewUi.Image(root, new Color(0, 0, 0, .01f));
            var viewport = PreviewUi.Stretch("Viewport", root.transform, new Vector4(0, 0, 12, 0)); viewport.AddComponent<RectMask2D>();
            var content = PreviewUi.Rect("Content", viewport.transform, new Vector2(0, 1), Vector2.one, new Vector2(0, 1), Vector2.zero, Vector2.zero);
            Stack(content, new RectOffset(0, 0, 0, 16), 12);
            content.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = root.AddComponent<ScrollRect>(); scroll.viewport = (RectTransform)viewport.transform; scroll.content = (RectTransform)content.transform;
            scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped;
            var track = PreviewUi.Rect("Scrollbar", root.transform, new Vector2(1, 0), Vector2.one, new Vector2(1, .5f), new Vector2(6, 0), Vector2.zero);
            PreviewUi.Image(track, ToolboxVisualSpec.Control);
            var thumb = Node("Thumb", track.transform); var graphic = PreviewUi.Image(thumb, ToolboxVisualSpec.MutedText);
            var bar = track.AddComponent<Scrollbar>(); bar.handleRect = (RectTransform)thumb.transform; bar.targetGraphic = graphic; bar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = bar; scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return content.transform;
        }

        private static List<string> Validate(GameObject window, string kind, int width)
        {
            var errors = new List<string>();
            foreach (var text in window.GetComponentsInChildren<Text>())
            {
                if (!text.resizeTextForBestFit && text.preferredHeight > text.rectTransform.rect.height + 2)
                    errors.Add(text.transform.parent.name + " truncates text: " + text.text);
            }
            foreach (var row in window.GetComponentsInChildren<ToolboxFlowLayout>())
            {
                var bounds = (RectTransform)row.transform;
                var boxes = new List<Rect>();
                foreach (RectTransform child in row.transform)
                {
                    if (!child.gameObject.activeSelf) continue;
                    var corners = new Vector3[4]; child.GetWorldCorners(corners);
                    var lo = bounds.InverseTransformPoint(corners[0]); var hi = bounds.InverseTransformPoint(corners[2]);
                    var box = Rect.MinMaxRect(lo.x + 1, lo.y + 1, hi.x - 1, hi.y - 1);
                    if (box.xMin < bounds.rect.xMin - 1 || box.xMax > bounds.rect.xMax + 1 || box.yMin < bounds.rect.yMin - 1 || box.yMax > bounds.rect.yMax + 1)
                        errors.Add(row.name + "/" + child.name + " leaves its row");
                    foreach (var other in boxes) if (other.Overlaps(box)) errors.Add(row.name + " has overlapping controls");
                    boxes.Add(box);
                }
            }
            foreach (var scroll in window.GetComponentsInChildren<ScrollRect>())
            {
                if (scroll.viewport.rect.height < 40) errors.Add(scroll.name + " has no usable viewport");
                if (scroll.content.rect.height > scroll.viewport.rect.height)
                {
                    scroll.verticalNormalizedPosition = 0; Canvas.ForceUpdateCanvases();
                    if (Mathf.Abs(scroll.verticalNormalizedPosition) > .01f) errors.Add(scroll.name + " cannot reach its last item");
                    scroll.verticalNormalizedPosition = 1;
                }
            }
            var grid = window.GetComponentInChildren<ToolboxSectionLayout>();
            if (kind == "logging" && grid != null)
            {
                var first = (RectTransform)grid.transform.GetChild(0); var second = (RectTransform)grid.transform.GetChild(1);
                bool twoColumns = Mathf.Abs(first.anchoredPosition.y - second.anchoredPosition.y) < 1;
                if (twoColumns != (width >= 1080)) errors.Add("settings columns did not adapt to width");
            }
            var split = window.GetComponentInChildren<ToolboxSplitLayout>();
            if (split != null)
            {
                var left = (RectTransform)split.transform.GetChild(0); var right = (RectTransform)split.transform.GetChild(1);
                bool sideBySide = Mathf.Abs(left.anchoredPosition.y - right.anchoredPosition.y) < 1;
                if (sideBySide != (width - 72 >= ToolboxSplitLayout.Breakpoint)) errors.Add("supporting pane did not adapt to width");
            }
            return errors;
        }
        private static string Hash(string path)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var input = File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }
    }
}
