using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        [Serializable] sealed class SettingsMenu { public Category[] categories = Array.Empty<Category>(); }
        [Serializable] sealed class Category
        {
            public string id = "", title = "", icon = "";
            public Group[] groups = Array.Empty<Group>();
        }
        [Serializable] sealed class Group { public string id="", title="", icon="", toggle="", entry=""; public MenuEntry[] items = Array.Empty<MenuEntry>(); }
        [Serializable] sealed class MenuEntry { public string key = "", title = "", terms = ""; }

        // Only the disposable preview scene sees these values. It never loads a player profile.
        static void PresetGuide(Library library, Transform canvas, List<Object> temporary)
        {
            var menu = Menu();
            var category = menu.categories.Single(c => c.groups.Any(group => group.items.Any(item => item.key == "page:presets")));
            var entry = category.groups.SelectMany(g => g.items).Single(i => i.key == "page:presets");
            var page = Rect("Presets", canvas);
            // SettingUI/Windows/setting in build 25641160 and UnityViewHost.PlaceSettingsColumn.
            page.sizeDelta = new Vector2(962, 874);
            RectTransform Instance(Transform parent, string id, string name, int height = 0)
            {
                var obj = Object.Instantiate(library.Prefab(id), parent, false);
                obj.name = name;
                var size = obj.GetComponent<LayoutElement>();
                size.layoutPriority = 5;
                size.minWidth = size.preferredWidth = 0;
                size.flexibleWidth = 1;
                if (height > 0) size.minHeight = size.preferredHeight = height;
                obj.SetActive(true);
                return (RectTransform)obj.transform;
            }
            void Section(Transform parent, string value, bool heading = false)
            {
                string id = heading ? "Heading" : "Section";
                var frame = Instance(parent, id, id, heading ? 56 : 48);
                frame.Find("Label").GetComponent<TextMeshProUGUI>().text = value;
            }
            RectTransform Button(Transform parent, string id, string caption, int height = 50)
            {
                var item = Instance(parent, "TextButton", id, height);
                var text = item.Find("Label").GetComponent<TextMeshProUGUI>();
                text.text = caption;
                text.fontSize = 22;
                return item;
            }
            var rail = Instance(page, "Column", "Rail");
            var body = Instance(page, "Column", "Library");
            Anchor(rail, .018f, .02f, .265f, .975f);
            Anchor(body, .28f, .02f, .982f, .975f);
            foreach (var column in new[] { rail, body })
            {
                var layout = column.GetComponent<VerticalLayoutGroup>();
                layout.padding = new RectOffset(16, 16, 16, 16);
                layout.spacing = 8;
            }
            Section(rail, "工具分类", true);
            foreach (var item in menu.categories)
            {
                var tab = Instance(rail, "Tab", "Category-" + item.id, 52);
                bool active = item == category;
                tab.Find("Selection").gameObject.SetActive(active);
                var text = tab.Find("Label").GetComponent<TextMeshProUGUI>();
                text.text = item.title;
                text.color = active ? new Color(1, .91f, .65f) : new Color(.865f, .82f, .85f);
                if (!SetIcon(tab.Find("Icon"), item.icon, temporary)) text.margin = new Vector4(10, 0, 6, 0);
            }
            Section(body, entry.title, true);
            Button(body, "Back", "‹  返回" + category.title);
            var list = Instance(body, "Scroll", "PresetsList").GetComponent<ScrollRect>().content;
            var stack = list.GetComponent<VerticalLayoutGroup>();
            stack.padding = new RectOffset(4, 4, 4, 6);
            stack.spacing = 8;
            var actions = Instance(list, "Row", "PresetActions", 52);
            var row = actions.GetComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset(0, 0, 1, 1);
            row.spacing = 8;
            Button(actions, "SavePreset", "保存当前设置").Find("Label").GetComponent<TextMeshProUGUI>().fontStyle = FontStyles.Bold;
            Button(actions, "ChoosePreset", "从文件预览");
            string[] examples = { "星海远行", "与伙伴同行", "单人探索", "星空の旅", "An adventure with friends", "旧方案 · 无法读取" };
            var header = Instance(list, "Row", "LibraryHeader", 64);
            var headerLayout = header.GetComponent<HorizontalLayoutGroup>();
            headerLayout.padding = new RectOffset(12, 12, 6, 6);
            headerLayout.spacing = 8;
            Section(header, "我的预设 · " + examples.Length);
            var caption = header.Find("Section").GetComponent<LayoutElement>();
            caption.minWidth = caption.preferredWidth = 0;
            caption.flexibleWidth = 3;
            Button(header, "RefreshPresets", "刷新").GetComponent<LayoutElement>().minWidth = 80;
            for (int i = 0; i < examples.Length; i++)
            {
                var rowItem = Button(list, "Preset" + i, examples[i]);
                rowItem.Find("Selection").gameObject.SetActive(i == 0);
                rowItem.Find("Focus").gameObject.SetActive(i == 0);
            }
            var hint = Instance(body, "Label", "Escape", 31).GetComponent<TextMeshProUGUI>();
            hint.text = "Esc  返回";
            hint.fontSize = 22;
        }
    }
}
