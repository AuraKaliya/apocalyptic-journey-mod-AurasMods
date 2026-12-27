#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview.Galaxy
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class GalaxyCard : MonoBehaviour
    {
        public enum Edition { Original, Relief, FullArt }
        public GameObject original;
        public FoilLayer relief, fullArt, frame;
        public RectTransform printRoot;
        public Text body;
        [Range(0,12)] public float yaw = 7;
        [Range(0,10)] public float pitch = 4;

        void OnDisable() => PreviewFont.Release();
        void OnEnable()
        {
            PreviewFont.Bind(transform);
            if (!printRoot || GetComponentInParent<GalaxyFoilStage>()) return;
            // Also show the saved edition in Prefab Mode, without a gallery controller.
            relief.Illuminate(Vector2.zero, true, false);
            fullArt.Illuminate(Vector2.zero, true, true);
            frame.Illuminate(Vector2.zero, true, fullArt.gameObject.activeSelf);
        }
        public void Present(Edition edition, bool trim, bool foil, Vector2 angle)
        {
            var reference = edition == Edition.Original;
            original.SetActive(reference);
            relief.gameObject.SetActive(edition == Edition.Relief);
            fullArt.gameObject.SetActive(edition == Edition.FullArt);
            frame.gameObject.SetActive(trim && !reference);
            bool bleed = edition == Edition.FullArt;
            var direction = reference ? Vector2.zero : angle;
            printRoot.localRotation = Quaternion.Euler(-direction.y * pitch, direction.x * yaw, 0);
            (bleed ? fullArt : relief).Illuminate(direction, foil, bleed);
            frame.Illuminate(direction, foil, bleed);
        }
    }

    // Use locally installed fonts for the proof. No font files from the host are distributed.
    static class PreviewFont
    {
        static Font heading, regular, number;
        static int holders;

        // The native glyph atlas is local to the proof. Recreate it on the next scene load.
        public static void Release()
        {
            if (--holders != 0) return;
            foreach (var font in new[]{heading,regular,number})
            {
                if (!font) continue;
                if (Application.isPlaying) Object.Destroy(font);
                else Object.DestroyImmediate(font);
            }
            heading = regular = number = null;
        }
        static Font Local(params string[] names)
        {
            var font = Font.CreateDynamicFontFromOSFont(names, 40);
            font.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            return font;
        }
        public static void Bind(Transform root)
        {
            holders++;
            if (!regular) regular = Local("Microsoft YaHei", "SimHei", "Arial");
            if (!heading) heading = Local("SimSun", "Microsoft YaHei", "Arial");
            if (!number) number = Local("Times New Roman", "Arial");
            foreach (var t in root.GetComponentsInChildren<Text>(true))
            {
                t.font = t.name == "Cost" ? number :
                    t.name == "Title" || t.name == "Collection" ? heading : regular;
                t.font.RequestCharactersInTexture(t.text,t.fontSize,t.fontStyle);
                t.SetAllDirty();
            }
        }
    }
}
#endif
