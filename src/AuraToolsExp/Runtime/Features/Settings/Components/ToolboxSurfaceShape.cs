using UnityEngine;
using UnityEngine.UI;

namespace AuraTools.DetailUi
{
    internal static class ToolboxSurfaceShape
    {
        private static Sprite? rounded;
        // White nine-slice geometry, tinted by semantic tokens. No baked palette or per-control texture.
        internal static void Apply(Image image, float radius = 4)
        {
            if (rounded == null)
            {
                const int size = 32;
                const float r = 8;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { name = "AuraTools.ControlShape", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                var pixels = new Color[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var point = new Vector2(Mathf.Max(0, r - Mathf.Min(x + .5f, size - x - .5f)),
                        Mathf.Max(0, r - Mathf.Min(y + .5f, size - y - .5f)));
                    pixels[y * size + x] = new Color(1, 1, 1, Mathf.Clamp01(r + .5f - point.magnitude));
                }
                texture.SetPixels(pixels); texture.Apply(false, true);
                rounded = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100, 0,
                    SpriteMeshType.FullRect, new Vector4(r, r, r, r));
                rounded.name = "AuraTools.ControlShape"; rounded.hideFlags = HideFlags.HideAndDontSave;
            }
            image.sprite = rounded; image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 8 / Mathf.Max(1, radius);
        }
    }
}
