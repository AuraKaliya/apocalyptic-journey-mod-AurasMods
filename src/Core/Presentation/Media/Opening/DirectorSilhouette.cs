using UnityEngine;
namespace Aura.Core.Presentation.Media;

internal sealed partial class OpeningDirectorCanvas
{
        private Sprite CreateSilhouette()
        {
            const int width = 256;
            const int height = 384;
            var pixels = new Color32[width * height];
            var fill = new Color32(188, 198, 212, 255);
            var shadow = new Color32(88, 98, 114, 255);

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var head = Circle(x, y, 128, 286, 52);
                    var torso = Ellipse(x, y, 128, 128, 104, 138) && y < 238;
                    var neck = x >= 104 && x <= 152 && y >= 210 && y <= 255;
                    if (!head && !torso && !neck)
                    {
                        pixels[y * width + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    var edge = Circle(x, y, 128, 286, 48)
                               || Ellipse(x, y, 128, 128, 98, 132)
                               || neck;
                    pixels[y * width + x] = edge ? fill : shadow;
                }
            }

            silhouetteTexture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "AuraDirector.GenericSilhouette",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            silhouetteTexture.SetPixels32(pixels);
            silhouetteTexture.Apply(false, false);
            var sprite = Sprite.Create(
                silhouetteTexture,
                new Rect(0f, 0f, width, height),
                new Vector2(0.5f, 0.5f),
                100f);
            sprite.name = "AuraDirector.GenericSilhouette.Sprite";
            return sprite;
        }

        private static bool Circle(int x, int y, int centerX, int centerY, int radius)
        {
            var dx = x - centerX;
            var dy = y - centerY;
            return dx * dx + dy * dy <= radius * radius;
        }

        private static bool Ellipse(int x, int y, int centerX, int centerY, int radiusX, int radiusY)
        {
            var dx = (x - centerX) / (float)radiusX;
            var dy = (y - centerY) / (float)radiusY;
            return dx * dx + dy * dy <= 1f;
        }

}
