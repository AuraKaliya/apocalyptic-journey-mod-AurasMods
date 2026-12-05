using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed class ReadOnlyBitmapView : MonoBehaviour
{
    private Texture2D? texture;
    internal void Bind(ViewBitmap picture)
    {
        texture = new Texture2D(picture.Width, picture.Height, TextureFormat.RGBA32, false);
        texture.LoadRawTextureData(picture.Bytes); texture.Apply(false, true);
        var view = gameObject.AddComponent<RawImage>();
        view.raycastTarget = false; view.texture = texture;
    }
    private void OnDestroy() { if (texture != null) Destroy(texture); }
}
