using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    internal static class PixelTexture
    {
        internal static Texture2D Create(int width, int height, byte[] rgba)
        {
            var bottomUp = new byte[rgba.Length];
            int stride = width * 4;
            for (int y = 0; y < height; y++) Buffer.BlockCopy(rgba, y * stride, bottomUp, (height - 1 - y) * stride, stride);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            texture.LoadRawTextureData(bottomUp); texture.Apply();
            return texture;
        }
    }

    internal sealed class PixelCanvasView : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private Texture2D texture = null!;
        private Color32 color;
        private Action<string>? changed;
        private readonly HashSet<int> stroke = new HashSet<int>();
        private int previous = -1;
        internal void Bind(PixelCanvas canvas, bool editable, Action<string> changed)
        {
            this.changed = editable ? changed : null;
            color = new Color32((byte)(canvas.BrushRgba >> 24), (byte)(canvas.BrushRgba >> 16),
                (byte)(canvas.BrushRgba >> 8), (byte)canvas.BrushRgba);
            texture = PixelTexture.Create(canvas.Width, canvas.Height, canvas.Rgba.ToArray());
            var raw = gameObject.AddComponent<RawImage>(); raw.texture = texture; raw.raycastTarget = editable;
        }
        public void OnPointerDown(PointerEventData e) { stroke.Clear(); previous = -1; Paint(e); }
        public void OnDrag(PointerEventData e) => Paint(e);
        public void OnPointerUp(PointerEventData e)
        {
            Paint(e);
            if (stroke.Count == 0) return;
            string result = string.Join(",", stroke.OrderBy(i => i)); stroke.Clear(); previous = -1;
            changed?.Invoke(result);
        }
        private void Paint(PointerEventData e)
        {
            if (changed == null) return;
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position, e.pressEventCamera, out var p) || !rect.rect.Contains(p))
            { previous = -1; return; }
            int x = Mathf.Clamp((int)((p.x - rect.rect.xMin) * texture.width / rect.rect.width), 0, texture.width - 1);
            int y = Mathf.Clamp((int)((rect.rect.yMax - p.y) * texture.height / rect.rect.height), 0, texture.height - 1);
            int fromX = previous < 0 ? x : previous % texture.width, fromY = previous < 0 ? y : previous / texture.width;
            int distance = Math.Max(Math.Abs(x - fromX), Math.Abs(y - fromY));
            for (int i = 0; i <= distance; i++)
            {
                float t = distance == 0 ? 1 : (float)i / distance;
                int px = Mathf.RoundToInt(Mathf.Lerp(fromX, x, t)), py = Mathf.RoundToInt(Mathf.Lerp(fromY, y, t));
                if (stroke.Add(py * texture.width + px)) texture.SetPixel(px, texture.height - 1 - py, color);
            }
            previous = y * texture.width + x;
            texture.Apply();
        }
        private void OnDestroy() { if (texture != null) Destroy(texture); }
    }
}
