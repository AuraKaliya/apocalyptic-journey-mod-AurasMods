using System;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static readonly Color Ink = new Color32(12, 10, 38, 254);
        static readonly Color Gold = new Color32(240, 214, 156, 255);
        static readonly Color Ivory = new Color32(246, 236, 217, 255);
        static readonly Color Plate = new Color32(79, 62, 94, 255);

        static GameObject Make(Library library, string id)
        {
            switch (id)
            {
                case "Label":
                    var label = Root(id, 360, 36);
                    var text = label.gameObject.AddComponent<TextMeshProUGUI>();
                    text.text = "";
                    text.richText = false;
                    text.raycastTarget = false;
                    text.alignment = TextAlignmentOptions.MidlineLeft;
                    text.textWrappingMode = TextWrappingModes.Normal;
                    text.overflowMode = TextOverflowModes.Ellipsis;
                    text.fontSize = 21;
                    text.color = Ivory;
                    return label.gameObject;
                case "TextButton": return Action(library).gameObject;
                case "ToggleButton": return Toggle(library).gameObject;
                case "InputField": return Field(library).gameObject;
                case "SearchBox": return Search(library).gameObject;
                case "Switch": return SwitchControl(library).gameObject;
                case "Tab": case "Segment": return SelectableOption(library, id).gameObject;
                case "Heading": case "Section": return Title(library, id).gameObject;
                case "Row": case "Column": case "Scroll": return Container(id).gameObject;
                case "ConfirmDialog": case "ChoiceDialog": return Dialog(library, id).gameObject;
                default: throw new ArgumentException(id);
            }
        }

        static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            if (!parent) go.SetActive(false);
            var rect = (RectTransform)go.transform;
            if (parent) rect.SetParent(parent, false);
            return rect;
        }

        static RectTransform Root(string name, float width, float height)
        {
            var root = Rect(name, null);
            root.sizeDelta = new Vector2(width, height);
            root.gameObject.AddComponent<LayoutElement>();
            return root;
        }

        static void Anchor(RectTransform rect, float left, float bottom, float right, float top,
                           float dx = 0, float dy = 0, float ex = 0, float ey = 0)
        {
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = new Vector2(dx, dy);
            rect.offsetMax = new Vector2(ex, ey);
            if (PrefabUtility.IsPartOfPrefabInstance(rect)) PrefabUtility.RecordPrefabInstancePropertyModifications(rect);
        }

        static RectTransform Nest(Library library, string id, Transform parent, string name, bool active = true)
        {
            var nested = library.temporaryExamples ? UnityEngine.Object.Instantiate(library.Prefab(id), parent, false)
                : (GameObject)PrefabUtility.InstantiatePrefab(library.Prefab(id), parent);
            nested.name = name;
            nested.SetActive(active);
            if (!library.temporaryExamples) PrefabUtility.RecordPrefabInstancePropertyModifications(nested);
            return (RectTransform)nested.transform;
        }

        static Image Surface(RectTransform rect, Color color, bool blocking = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = blocking;
            return image;
        }

        static RectTransform Layer(Transform parent, string name, Color color, bool hidden = false, bool preserve = false)
        {
            var rect = Rect(name, parent);
            Surface(rect, color).preserveAspect = preserve;
            if (hidden) rect.gameObject.SetActive(false);
            return rect;
        }

        static TextMeshProUGUI Caption(Library library, Transform parent, string name, Color color, int size, bool left = false)
        {
            var rect = Nest(library, "Label", parent, name);
            Anchor(rect, 0, 0, 1, 1);
            var label = rect.GetComponent<TextMeshProUGUI>();
            label.alignment = left ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Midline;
            label.color = color;
            label.fontSize = size;
            PrefabUtility.RecordPrefabInstancePropertyModifications(label);
            return label;
        }

        static RectTransform Action(Library library)
        {
            // Core supplies its generation-aware Button only after binding the inactive visual tree.
            var root = Root("TextButton", 208, 58);
            Surface(root, Plate, true);
            Anchor(Layer(root, "Icon", Color.white, true, true), 0, .5f, 0, .5f, 9, -13, 35, 13);
            var label = Caption(library, root, "Label", Gold, 24);
            label.margin = new Vector4(9, 2, 9, 2);
            PrefabUtility.RecordPrefabInstancePropertyModifications(label);
            FocusCorners(Layer(root, "Focus", Color.clear, true));
            SelectionFill(Layer(root, "Selection", Color.clear, true));
            var busy = Layer(root, "Busy", Gold, true, true);
            Anchor(busy, 1, .5f, 1, .5f, -25, -6, -13, 6);
            busy.localRotation = Quaternion.Euler(0, 0, 45);
            return root;
        }

        static RectTransform Toggle(Library library)
        {
            // A prefab variant keeps manual refinements of the button's state layers.
            var root = Nest(library, "TextButton", null, "ToggleButton", false);
            var label = Resolve(root, library["TextButton"].PathOf("Label")).GetComponent<TextMeshProUGUI>();
            label.margin = new Vector4(42, 0, 5, 0);
            PrefabUtility.RecordPrefabInstancePropertyModifications(label);
            var image = root.GetComponent<Image>();
            image.color = Color.clear;
            PrefabUtility.RecordPrefabInstancePropertyModifications(image);
            Anchor(Layer(root, "Check", Gold, false, true), 0, .5f, 0, .5f, 12, -13, 38, 13);
            Anchor(Layer(root, "Empty", Ink, true), 0, .5f, 0, .5f, 15, -10, 35, 10);
            Anchor(Layer(root, "Checkmark", Gold, true, true), 0, .5f, 0, .5f, 4, -12, 49, 25);
            return root;
        }

        static RectTransform Field(Library library)
        {
            var root = Root("InputField", 360, 54);
            var image = Surface(root, Ink, true);
            FullFrame(Layer(root, "Frame", Color.clear));
            var viewport = Rect("Viewport", root);
            Anchor(viewport, 0, 0, 1, 1, 10, 0, -9, 0);
            viewport.gameObject.AddComponent<RectMask2D>();
            var value = Caption(library, viewport, "Value", Ivory, 22, true);
            var hint = Caption(library, viewport, "Hint", new Color32(184, 173, 184, 255), 22, true);
            foreach (var caption in new[] { value, hint })
            {
                caption.textWrappingMode = TextWrappingModes.NoWrap;
                caption.overflowMode = caption == value ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
                PrefabUtility.RecordPrefabInstancePropertyModifications(caption);
            }
            var input = root.gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic = image;
            input.textViewport = viewport;
            input.textComponent = value;
            input.placeholder = hint;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.richText = false;
            input.customCaretColor = true;
            input.caretColor = Gold;
            input.selectionColor = new Color(.63f, .45f, .26f, .61f);
            FocusCorners(Layer(root, "Focus", Color.clear, true));
            return root;
        }

        static RectTransform Container(string id)
        {
            bool row = id == "Row", scroll = id == "Scroll";
            var root = Root(id, 620, row ? 64 : 360);
            Surface(root, row ? Color.clear : scroll ? new Color32(6, 5, 27, 145) : Ink, scroll);
            var size = root.GetComponent<LayoutElement>();
            var body = root;
            if (row)
            {
                size.layoutPriority = 2;
                size.flexibleHeight = 0;
            }
            if (scroll)
            {
                size.layoutPriority = 4;
                size.minHeight = size.preferredHeight = 48;
                size.flexibleHeight = 1;
                var viewport = Rect("Viewport", root);
                Anchor(viewport, 0, 0, 1, 1);
                viewport.gameObject.AddComponent<RectMask2D>();
                body = Rect("Content", viewport);
                body.pivot = new Vector2(.5f, 1);
                Anchor(body, 0, 1, 1, 1);
                var field = root.gameObject.AddComponent<ScrollRect>();
                field.viewport = viewport;
                field.content = body;
                field.horizontal = false;
                field.vertical = true;
                field.movementType = ScrollRect.MovementType.Clamped;
                field.scrollSensitivity = 46;
                body.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            }
            HorizontalOrVerticalLayoutGroup layout = row
                ? body.gameObject.AddComponent<HorizontalLayoutGroup>()
                : body.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(6, 6, 6, 6);
            layout.spacing = 5;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = row;
            layout.childAlignment = row ? TextAnchor.MiddleLeft : TextAnchor.UpperLeft;
            return root;
        }

        static RectTransform Dialog(Library library, string id)
        {
            bool choice = id == "ChoiceDialog";
            var root = Root(id, 826, choice ? 620 : 322);
            Surface(root, Ink, true);
            Anchor(Layer(root, "Emblem", Gold, false, true), 0, 1, 0, 1, 30, -53, 56, -29);
            var title = Caption(library, root, "Title", Gold, 36, true);
            Anchor(title.rectTransform, 0, 1, 1, 1, 70, -70, -30, -12);
            Anchor(Layer(root, "Divider", new Color32(201, 166, 102, 158)), 0, 1, 1, 1, 28, -79, -28, -77);
            if (choice)
            {
                Anchor(Rect("Body", root), 0, 0, 1, 1, 26, 26, -26, -91);
                return root;
            }
            var message = Caption(library, root, "Message", Ivory, 32);
            Anchor(message.rectTransform, 0, 0, 1, 1, 30, 108, -30, -88);
            Anchor(Nest(library, "TextButton", root, "Cancel"), .2f, 0, .5f, 0, 0, 24, -10, 94);
            Anchor(Nest(library, "TextButton", root, "Confirm"), .5f, 0, .8f, 0, 10, 24, 0, 94);
            return root;
        }
    }
}
