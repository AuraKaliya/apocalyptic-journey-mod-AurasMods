using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        const string SettingsScene = "Assets/Preview/Components/CoreSettings.unity";

        static void EnsureScene(Library library)
        {
            SaveGallery(ScenePath, canvas =>
            {
                var controls = Rect("Controls", canvas);
                var dialogs = Rect("Dialogs", canvas);
                Anchor(controls, 0, 0, 1, 1);
                Anchor(dialogs, 0, 0, 1, 1);
                dialogs.gameObject.SetActive(false);
                Examples(library, controls, dialogs);
            });
            SaveGallery(SettingsScene, canvas => SettingsExamples(library, canvas));
        }

        static void SaveGallery(string path, System.Action<Transform> populate)
        {
            if (File.Exists(path)) return;
            var mode = Application.isBatchMode ? NewSceneMode.Single : NewSceneMode.Additive;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, mode);
            try
            {
                var canvas = new GameObject(Path.GetFileNameWithoutExtension(path), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                SceneManager.MoveGameObjectToScene(canvas, scene);
                canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = canvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.matchWidthOrHeight = .5f;
                populate(canvas.transform);
                foreach (var part in canvas.GetComponentsInChildren<Component>(true))
                {
                    if (!PrefabUtility.IsPartOfPrefabInstance(part)) continue;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(part);
                    if (part is Transform) PrefabUtility.RecordPrefabInstancePropertyModifications(part.gameObject);
                }
                if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException(path);
            }
            finally { if (mode == NewSceneMode.Additive) EditorSceneManager.CloseScene(scene, true); }
        }

        static void ValidateScene(Library library)
        {
            var dependencies = AssetDatabase.GetDependencies(new[] { ScenePath, SettingsScene });
            // Theme references are applied to temporary clones, never baked into structural samples.
            foreach (string path in library.Assets.Where(p=>p!=library["ControlTheme"].asset))
                if (!dependencies.Contains(path)) throw new InvalidDataException("Gallery missing " + path);
        }

        // Save only native uGUI/TMP overrides and sample strings in this editor-only scene.
        static void Examples(Library library, RectTransform controls, RectTransform dialogs)
        {
            RectTransform Place(RectTransform parent, string id, string name, float x, float y, float width, float height)
            {
                var child = Nest(library, id, parent, name);
                child.anchoredPosition = new Vector2(x, y);
                child.sizeDelta = new Vector2(width, height);
                return child;
            }
            RectTransform Add(RectTransform parent, string id, string name, int height)
            {
                var child = Nest(library, id, parent, name);
                var size = child.GetComponent<LayoutElement>();
                size.layoutPriority = 5;
                size.preferredWidth = size.minWidth = 0;
                size.minHeight = size.preferredHeight = height;
                size.flexibleWidth = 1;
                size.flexibleHeight = 0;
                return child;
            }
            void Heading(RectTransform panel, string name, string value)
            {
                var label = Add(panel, "Label", name, 52).GetComponent<TextMeshProUGUI>();
                label.text = value;
                label.fontSize = 32;
                label.color = Gold;
            }
            RectTransform Row(RectTransform panel, string name)
            {
                var row = Add(panel, "Row", name, 84);
                row.GetComponent<HorizontalLayoutGroup>().spacing = 20;
                return row;
            }
            void Button(RectTransform row, string name, string caption, string state = null)
            {
                var button = Add(row, "TextButton", name, 72);
                button.Find("Label").GetComponent<TextMeshProUGUI>().text = caption;
                if (state != null) button.Find(state).gameObject.SetActive(true);
            }
            var actions = Place(controls, "Column", "Actions", -437, 0, 826, 776);
            var form = Place(controls, "Column", "Form", 437, 0, 826, 776);
            foreach (var panel in new[] { actions, form })
            {
                var layout = panel.GetComponent<VerticalLayoutGroup>();
                layout.padding = new RectOffset(48, 48, 35, 35);
                layout.spacing = 18;
            }
            Heading(actions, "Title", "按钮状态");
            var row = Row(actions, "Pointer");
            Button(row, "Normal", "正常");
            Button(row, "Hover", "鼠标悬停", "Focus");
            row = Row(actions, "Navigation");
            Button(row, "Focused", "手柄焦点", "Focus");
            Button(row, "Selected", "已选中", "Selection");
            row = Row(actions, "Activation");
            Button(row, "Pressed", "按下");
            Button(row, "Disabled", "暂不可用");
            row = Row(actions, "Feedback");
            Button(row, "Success", "已保存", "Focus");
            Button(row, "Failure", "保存失败", "Focus");
            row = Row(actions, "Progress");
            Button(row, "Waiting", "等待主机", "Busy");
            Button(row, "WithIcon", "查看详情", "Icon");
            row = Row(actions, "Toggle");
            foreach (bool enabled in new[] { true, false })
            {
                var toggle = Add(row, "ToggleButton", enabled ? "On" : "Off", 72);
                toggle.Find("Label").GetComponent<TextMeshProUGUI>().text = enabled ? "开启" : "关闭";
                toggle.Find("Checkmark").gameObject.SetActive(enabled);
            }
            Heading(form, "Title", "输入与列表");
            var field = Add(form, "InputField", "Empty", 58);
            field.Find("Viewport/Hint").GetComponent<TextMeshProUGUI>().text = "搜索全部分类";
            field = Add(form, "InputField", "Edited", 58);
            field.Find("Focus").gameObject.SetActive(true);
            field.GetComponent<TMP_InputField>().SetTextWithoutNotify("预设");
            field.Find("Viewport/Value").GetComponent<TextMeshProUGUI>().text = "预设";
            field.Find("Viewport/Hint").gameObject.SetActive(false);
            var list = Add(form, "Scroll", "Results", 396);
            var content = (RectTransform)list.Find("Viewport/Content");
            foreach (var entry in new[] { "配置预设", "启用工具预设库", "预设库", "导入预设", "保存当前设置为预设", "从文件预览", "确认应用" })
                Button(content, "Item" + content.childCount, entry);
            Add(form, "Label", "Description", 50).GetComponent<TextMeshProUGUI>().text =
                "预览差异，选择要应用的设置。";

            var confirm = Place(dialogs, "ConfirmDialog", "ConfirmDialog", -437, 0, 826, 322);
            confirm.Find("Title").GetComponent<TextMeshProUGUI>().text = "删除预设";
            confirm.Find("Message").GetComponent<TextMeshProUGUI>().text = "删除「星海远行」？删除后无法恢复。";
            confirm.Find("Cancel/Label").GetComponent<TextMeshProUGUI>().text = "取消";
            confirm.Find("Cancel/Focus").gameObject.SetActive(true);
            confirm.Find("Confirm/Label").GetComponent<TextMeshProUGUI>().text = "删除";
            confirm.Find("Confirm/Label").GetComponent<TextMeshProUGUI>().color = new Color(1, .69f, .55f);
            var choice = Place(dialogs, "ChoiceDialog", "ChoiceDialog", 437, 0, 826, 620);
            choice.Find("Title").GetComponent<TextMeshProUGUI>().text = "选择预设";
            var scroll = Nest(library, "Scroll", choice.Find("Body"), "Options");
            Anchor(scroll, 0, 0, 1, 1);
            var options = (RectTransform)scroll.Find("Viewport/Content");
            Button(options, "First", "星海远行", "Focus");
            Button(options, "Second", "单人探索");
            Button(options, "Third", "与伙伴同行");
            Button(options, "Fourth", "An adventure with friends");
            Button(options, "Fifth", "星空の旅");
            Button(options, "Back", "返回");
        }
    }
}
