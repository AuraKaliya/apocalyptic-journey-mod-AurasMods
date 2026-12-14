using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static void SetSurface(Transform target, Color color)
        {
            var image = target.GetComponent<Image>();
            image.color = color;
            if (PrefabUtility.IsPartOfPrefabInstance(image)) PrefabUtility.RecordPrefabInstancePropertyModifications(image);
        }

        static void PassiveGroup(RectTransform owner, float opacity = 1)
        {
            var group = owner.gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            group.alpha = opacity;
        }

        static void Edges(RectTransform frame, Color tint, float width)
        {
            Anchor(Layer(frame, "TopEdge", tint), 0, 1, 1, 1, 0, -width);
            Anchor(Layer(frame, "BottomEdge", tint), 0, 0, 1, 0, 0, 0, 0, width);
            Anchor(Layer(frame, "LeftEdge", tint), 0, 0, 0, 1, 0, width, width, -width);
            Anchor(Layer(frame, "RightEdge", tint), 1, 0, 1, 1, -width, width, 0, -width);
        }

        static void FullFrame(RectTransform frame)
        {
            SetSurface(frame, Color.clear);
            Anchor(frame, 0, 0, 1, 1);
            PassiveGroup(frame, .65f);
            Edges(frame, Gold, 1);
        }

        static void FocusCorners(RectTransform frame)
        {
            SetSurface(frame, Color.clear);
            Anchor(frame, 0, 0, 1, 1);
            PassiveGroup(frame);
            for (int x = 0; x < 2; x++)
            for (int y = 0; y < 2; y++)
            {
                string corner = (y == 0 ? "Bottom" : "Top") + (x == 0 ? "Left" : "Right");
                Anchor(Layer(frame, corner + "Cap", Gold), x, y, x, y, -13 * x, -3 * y, 13 * (1 - x), 3 * (1 - y));
                Anchor(Layer(frame, corner + "Stem", Gold), x, y, x, y,
                    -3 * x, y == 0 ? 3 : -13, 3 * (1 - x), y == 0 ? 13 : -3);
            }
        }

        static void SelectionFill(RectTransform selection)
        {
            Anchor(selection, 0, 0, 1, 1);
            SetSurface(selection, new Color(Gold.r, Gold.g, Gold.b, .12f));
        }

        static RectTransform SelectableOption(Library library, string id)
        {
            var root = Nest(library, "TextButton", null, id, false);
            SetSurface(root, new Color32(31, 27, 61, 219));
            var label = root.Find("Label").GetComponent<TextMeshProUGUI>();
            label.fontSize = 22;
            label.margin = id == "Tab" ? new Vector4(41, 0, 6, 0) : new Vector4(8, 2, 8, 2);
            label.alignment = id == "Tab" ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Midline;
            PrefabUtility.RecordPrefabInstancePropertyModifications(label);
            FullFrame(Layer(root, "Frame", Color.clear));
            var selection = (RectTransform)root.Find("Selection");
            PassiveGroup(selection);
            Edges(selection, Gold, 2);
            return root;
        }

        static readonly Color GemOn = new Color32(80, 216, 176, 255);
        static readonly Color GemOff = new Color32(102, 86, 112, 255);

        static RectTransform SwitchControl(Library library)
        {
            var root = Nest(library, "TextButton", null, "Switch", false);
            root.sizeDelta = new Vector2(108, 50);
            PrefabUtility.RecordPrefabInstancePropertyModifications(root);
            SetSurface(root, Color.clear);
            var label = root.Find("Label").gameObject;
            label.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(label);
            var track = Layer(root, "Track", new Color32(12, 11, 31, 255));
            Anchor(track, .5f, .5f, .5f, .5f, -46, -19, 46, 19);
            Edges(track, new Color32(171, 139, 85, 255), 2);
            Anchor(Layer(track, "Bevel", new Color32(241, 218, 158, 224)), 0, 1, 1, 1, 3, -3, -3, -2);
            Anchor(Layer(track, "Groove", new Color32(79, 61, 64, 255)), .5f, .5f, .5f, .5f, -27, -2, 27, 2);
            var travel = Rect("Travel", track);
            Anchor(travel, .5f, .5f, .5f, .5f, -27, -15, 27, 15);
            var handle = Layer(travel, "Handle", new Color32(56, 44, 57, 255));
            Anchor(handle, 0, .5f, 0, .5f, -15, -15, 15, 15);
            Edges(handle, Gold, 2);
            var gem = Layer(handle, "Gem", GemOff);
            Anchor(gem, .5f, .5f, .5f, .5f, -9, -9, 9, 9);
            gem.localRotation = Quaternion.Euler(0, 0, 45);
            Anchor(Layer(gem, "Facet", new Color(1, 1, 1, .43f)), 0, 1, 0, 1, 2, -7, 7, -2);
            return root;
        }

        static RectTransform Search(Library library)
        {
            var root = Nest(library, "InputField", null, "SearchBox", false);
            Anchor((RectTransform)root.Find("Viewport"), 0, 0, 1, 1, 44, 0, -48, 0);
            Anchor(Layer(root, "Icon", Gold, true, true), 0, .5f, 0, .5f, 10, -13, 36, 13);
            var clear = Nest(library, "TextButton", root, "Clear", false);
            Anchor(clear, 1, .5f, 1, .5f, -47, -21, -5, 21);
            SetSurface(clear, Color.clear);
            var label = clear.Find("Label").GetComponent<TextMeshProUGUI>();
            label.margin = Vector4.zero;
            PrefabUtility.RecordPrefabInstancePropertyModifications(label);
            return root;
        }

        static RectTransform Title(Library library, string id)
        {
            bool heading = id == "Heading";
            var root = Root(id, 620, heading ? 56 : 42);
            Surface(root, Color.clear);
            var emblem = Layer(root, "Emblem", heading ? Gold : new Color32(177, 149, 106, 255));
            emblem.localRotation = Quaternion.Euler(0, 0, 45);
            if (heading)
            {
                Anchor(emblem, 0, .5f, 0, .5f, 10, -8, 26, 8);
                Anchor(Layer(emblem, "Inset", Ink), 0, 0, 1, 1, 2, 2, -2, -2);
                Anchor(Layer(emblem, "Center", Gold), 0, 0, 1, 1, 5, 5, -5, -5);
            }
            else Anchor(emblem, 0, .5f, 0, .5f, 6, -4, 14, 4);
            var caption = Caption(library, root, "Label", heading ? Gold : new Color32(215, 194, 158, 255),
                heading ? 32 : 26, true);
            Anchor(caption.rectTransform, 0, 0, 1, 1, heading ? 40 : 25, 0, -6, 0);
            if (heading) caption.fontStyle = FontStyles.Bold;
            PrefabUtility.RecordPrefabInstancePropertyModifications(caption);
            return root;
        }
    }
}
