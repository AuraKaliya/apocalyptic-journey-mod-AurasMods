using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static SettingsMenu Menu()
        {
            var path = Path.Combine(Application.dataPath, "../../../Mods/AuraTools/Tools/Settings/Directory.json");
            return JsonUtility.FromJson<SettingsMenu>(File.ReadAllText(path));
        }

        // Save the actual nested components, with no game textures, fonts or binding callbacks.
        static void SettingsExamples(Library library, Transform canvas)
        {
            RectTransform Add(Transform parent, string id, string name, int height, int width = 0)
            {
                var item = Nest(library, id, parent, name);
                var size = item.GetComponent<LayoutElement>();
                size.layoutPriority = 5;
                size.minWidth = size.preferredWidth = width;
                size.flexibleWidth = width > 0 ? 0 : 1;
                if (height > 0) size.minHeight = size.preferredHeight = height;
                return item;
            }
            RectTransform Caption(Transform parent, string id, string name, string value, int height, int width = 0)
            {
                var item = Add(parent, id, name, height, width);
                var label = item.GetComponentInChildren<TextMeshProUGUI>(true);
                label.text = value;
                if (id == "TextButton") label.fontSize = 22;
                return item;
            }
            RectTransform Row(Transform parent, string name, int height)
            {
                var row = Add(parent, "Row", name, height);
                var layout = row.GetComponent<HorizontalLayoutGroup>();
                layout.padding = new RectOffset(12, 12, 6, 6);
                layout.spacing = 8;
                layout.childForceExpandWidth = layout.childForceExpandHeight = false;
                row.GetComponent<Image>().color = Color.clear;
                return row;
            }
            void Search(Transform parent, bool filled)
            {
                var field = Add(parent, "SearchBox", "Search", 54);
                field.Find("Viewport/Hint").GetComponent<TextMeshProUGUI>().text = "搜索全部分类";
                if (!filled) return;
                field.GetComponent<TMP_InputField>().SetTextWithoutNotify("乌娜");
                field.Find("Viewport/Value").GetComponent<TextMeshProUGUI>().text = "乌娜";
                field.Find("Viewport/Hint").gameObject.SetActive(false);
                field.Find("Clear/Label").GetComponent<TextMeshProUGUI>().text = "×";
                field.Find("Clear").gameObject.SetActive(true);
                field.Find("Frame").GetComponent<CanvasGroup>().alpha = 1;
            }
            void Media(Transform parent, string name, string title, string source, string action)
            {
                var row = Row(parent, name, 82);
                var labels = Add(row, "Column", "Caption", 68);
                labels.GetComponent<Image>().color = Color.clear;
                var layout = labels.GetComponent<VerticalLayoutGroup>();
                layout.padding = new RectOffset(2, 4, 1, 1);
                layout.spacing = 3;
                var label = Caption(labels, "Label", "Name", title, 32).GetComponent<TextMeshProUGUI>();
                label.color = Gold;
                label.fontSize = 23;
                var value = Caption(labels, "Label", "Value", source, 29).GetComponent<TextMeshProUGUI>();
                value.color = new Color(.8f, .78f, .82f);
                value.fontSize = 19;
                labels.GetComponent<LayoutElement>().flexibleWidth = 3;
                Caption(row, "TextButton", "Preview", action, 50, 80).GetComponent<LayoutElement>().flexibleWidth = 1;
                Caption(row, "TextButton", "Replace", "更换", 50, 80).GetComponent<LayoutElement>().flexibleWidth = 1;
            }
            void Switch(Transform parent, string name, string title, bool enabled)
            {
                var row = Row(parent, name, 64);
                var label = Caption(row, "Label", "Name", title, 42).GetComponent<TextMeshProUGUI>();
                label.fontSize = 23;
                label.color = Gold;
                label.GetComponent<LayoutElement>().flexibleWidth = 3;
                var toggle = Add(row, "Switch", "Switch", 50, 108);
                toggle.GetComponent<LayoutElement>().flexibleWidth = 1;
                if (enabled) SwitchOn(toggle);
            }
            void SwitchOn(RectTransform toggle)
            {
                var knob = (RectTransform)toggle.Find("Track/Travel/Handle");
                knob.anchorMin = knob.anchorMax = new Vector2(1, .5f);
                knob.anchoredPosition = Vector2.zero;
                knob.Find("Gem").GetComponent<Image>().color = GemOn;
            }

            var menu = Menu();
            var page = Rect("Settings", canvas);
            page.sizeDelta = new Vector2(962, 874);
            var rail = Add(page, "Column", "Rail", 0);
            var body = Add(page, "Column", "Content", 0);
            Anchor(rail, .018f, .02f, .265f, .975f);
            Anchor(body, .28f, .02f, .982f, .975f);
            foreach (var column in new[] { rail, body })
            {
                var layout = column.GetComponent<VerticalLayoutGroup>();
                layout.padding = new RectOffset(16, 16, 16, 16);
                layout.spacing = 8;
            }
            Caption(rail, "Heading", "Heading", "工具分类", 56);
            foreach (var category in menu.categories)
            {
                var tab = Caption(rail, "Tab", "Category-" + category.id, category.title, 52);
                tab.Find("Selection").gameObject.SetActive(category.id == "content");
            }
            Caption(body, "Heading", "Heading", menu.categories.Single(c => c.id == "content").title, 56);
            Search(body, false);
            var list = Add(body, "Scroll", "Options", 0).GetComponent<ScrollRect>().content;
            var stack = list.GetComponent<VerticalLayoutGroup>();
            stack.padding = new RectOffset(4, 4, 4, 6);
            stack.spacing = 8;
            Caption(list, "Section", "Section", "Terrias", 48);
            Switch(list, "OpeningDirector", "战斗开场演出", true);
            Media(list, "Portrait", "乌娜立绘", "乌娜 · 默认立绘 · Terrias", "预览");
            Switch(list, "ShowPortrait", "在战斗中显示乌娜立绘", false);
            Switch(list, "SolarOrbit", "乌娜的战斗轨道火", false);
            Media(list, "Voice", "乌娜语音", "乌娜 · 选择角色 · Terrias", "试听");
            Caption(body, "Label", "Escape", "Esc  关闭设置", 32);

            // A separately editable right-hand column for the component gallery.
            var form = Add(canvas, "Column", "Fields", 0);
            form.gameObject.SetActive(false);
            form.anchoredPosition = new Vector2(437, 0);
            form.sizeDelta = new Vector2(826, 776);
            var fields = form.GetComponent<VerticalLayoutGroup>();
            fields.padding = new RectOffset(48, 48, 35, 35);
            fields.spacing = 18;
            Caption(form, "Heading", "Heading", "设置控件", 56);
            Caption(form, "Section", "SearchTitle", "跨分类搜索", 42);
            Search(form, true);
            Caption(form, "Section", "InputTitle", "预设名称", 42);
            var edit = Add(form, "InputField", "PresetName", 54);
            edit.Find("Viewport/Hint").GetComponent<TextMeshProUGUI>().text = "输入预设名称";
            Caption(form, "Section", "SegmentsTitle", "作用范围", 42);
            var scopes = Row(form, "Scopes", 66);
            scopes.GetComponent<Image>().color = Color.clear;
            scopes.GetComponent<HorizontalLayoutGroup>().spacing = 2;
            Caption(scopes, "Segment", "Runtime", "本次运行", 52).Find("Selection").gameObject.SetActive(true);
            Caption(scopes, "Segment", "Room", "当前房间", 52);
            Caption(scopes, "Segment", "Adventure", "当前冒险", 52);
            Caption(form, "Section", "SwitchTitle", "滑动开关", 42);
            var switches = Row(form, "Switches", 74);
            foreach (bool enabled in new[] { true, false })
            {
                var pair = Row(switches, enabled ? "On" : "Off", 62);
                var layout = pair.GetComponent<HorizontalLayoutGroup>();
                layout.childAlignment = TextAnchor.MiddleCenter;
                layout.spacing = 16;
                Caption(pair, "Label", "State", enabled ? "开启" : "关闭", 42, 58);
                var toggle = Add(pair, "Switch", "Switch", 50, 108);
                if (enabled) SwitchOn(toggle);
            }
        }

        static void SettingsGuide(Library library, Transform canvas, List<Object> temporary)
        {
            var sample = EditorSceneManager.OpenPreviewScene(SettingsScene);
            try
            {
                var source = sample.GetRootGameObjects().Single(o => o.name == "CoreSettings").transform;
                var page = Object.Instantiate(source.Find("Settings"), canvas, false);
                page.name = "Settings";
                var controls = canvas.Find("Controls");
                controls.Find("Form").gameObject.SetActive(false);
                var fields = Object.Instantiate(source.Find("Fields"), controls, false);
                fields.name = "Fields";
                fields.gameObject.SetActive(true);
                var title = controls.Find("Actions/Title");
                title.gameObject.SetActive(false);
                var heading = Object.Instantiate(library.Prefab("Heading"), title.parent, false);
                heading.name = "Heading";
                heading.transform.SetAsFirstSibling();
                var size = heading.GetComponent<LayoutElement>();
                size.minHeight = size.preferredHeight = 56;
                heading.GetComponentInChildren<TextMeshProUGUI>(true).text = title.GetComponent<TextMeshProUGUI>().text;
                heading.SetActive(true);
                foreach (string path in new[] { "Pointer/Hover", "Feedback/Success", "Feedback/Failure" })
                    controls.Find("Actions/" + path + "/Focus").gameObject.SetActive(false);
                foreach (Transform check in controls.Find("Actions/Toggle"))
                {
                    var text = check.Find("Label").GetComponent<TextMeshProUGUI>();
                    text.text = check.name == "On" ? "已勾选" : "未勾选";
                    text.margin = new Vector4(50, 4, 32, 4);
                    text.alignment = TextAlignmentOptions.MidlineLeft;
                    text.fontSize = 22;
                }
                foreach (var item in Menu().categories)
                {
                    var tab = page.Find("Rail/Category-" + item.id);
                    if (tab) SetIcon(tab.Find("Icon"), item.icon, temporary);
                }
                SetIcon(page.Find("Content/Search/Icon"), "search", temporary);
                SetIcon(fields.Find("Search/Icon"), "search", temporary);
                foreach (var image in canvas.GetComponentsInChildren<Image>(true))
                {
                    var frame = image.transform.Find("Frame");
                    if (!frame || !image.transform.Find("Selection")) continue;
                    bool selected = image.transform.Find("Selection").gameObject.activeSelf;
                    bool tab = image.name.StartsWith("Category-");
                    frame.GetComponent<CanvasGroup>().alpha = selected ? 1 : .54f;
                    image.color = tab ? new Color(.085f, .072f, .18f, .88f) : new Color(.065f, .053f, .14f, .95f);
                    var text = image.transform.Find("Label").GetComponent<TextMeshProUGUI>();
                    text.margin = tab ? new Vector4(41, 4, 6, 4) : new Vector4(10, 4, 10, 4);
                    if (tab) text.color = selected ? new Color(1, .91f, .65f) : new Color(.865f, .82f, .85f);
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(sample); }
        }

        static bool SetIcon(Transform target, string id, List<Object> temporary)
        {
            const string prefix = "AuraTools/Gui.";
            string path = id.StartsWith(prefix, System.StringComparison.Ordinal)
                ? "Assets/AuraTools/GUI/Icons/" + id.Substring(prefix.Length)
                : "Assets/Core/GUI/Settings/Icons/" + id;
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path + ".png");
            if (!texture) return false;
            var icon = target.GetComponent<Image>();
            icon.sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), Vector2.one * .5f,
                100, 0, SpriteMeshType.FullRect);
            temporary.Add(icon.sprite);
            icon.color = new Color(.87f, .78f, .59f);
            icon.gameObject.SetActive(true);
            return true;
        }
    }
}
