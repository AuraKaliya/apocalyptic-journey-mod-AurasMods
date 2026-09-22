using UnityEngine;
using UnityEngine.UI;

namespace AuraTools.DetailUi
{
    /// <summary>A single non-interactive mesh, with physical-pixel strokes even in scaled canvases.</summary>
    internal class ToolboxOutline : MaskableGraphic
    {
        internal float Pixels = 1;
        internal float Radius = ToolboxDesignTokens.ControlRadius;
        internal bool Underline;
        private Vector2 previousScale;

        internal static ToolboxOutline Attach(GameObject target, Color tint, string name = "ControlBorder", float radius = ToolboxDesignTokens.ControlRadius)
        {
            var existing = target.transform.Find(name);
            var outline = existing != null ? existing.GetComponent<ToolboxOutline>() : null;
            if (outline == null)
            {
                var root = new GameObject(name, typeof(RectTransform), typeof(LayoutElement));
                root.layer = target.layer;
                root.transform.SetParent(target.transform, false);
                var rect = (RectTransform)root.transform;
                rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                root.GetComponent<LayoutElement>().ignoreLayout = true;
                outline = root.AddComponent<ToolboxOutline>();
                outline.raycastTarget = false;
            }
            outline.Radius = radius; outline.color = tint;
            outline.transform.SetAsLastSibling();
            outline.SetVerticesDirty();
            return outline;
        }

        private Vector2 PixelScale()
        {
            var c = canvas != null ? canvas.rootCanvas : null;
            var root = c != null ? c.transform.lossyScale : Vector3.one;
            var own = transform.lossyScale;
            var factor = c != null ? c.scaleFactor : 1;
            return new Vector2(Mathf.Max(.01f, factor * Mathf.Abs(own.x / Mathf.Max(.00001f, Mathf.Abs(root.x)))),
                Mathf.Max(.01f, factor * Mathf.Abs(own.y / Mathf.Max(.00001f, Mathf.Abs(root.y)))));
        }

        private void LateUpdate()
        {
            var scale = PixelScale();
            if ((scale - previousScale).sqrMagnitude < .00001f) return;
            previousScale = scale; SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (color.a <= 0 || Pixels <= 0) return;
            var r = rectTransform.rect;
            if (r.width <= 0 || r.height <= 0) return;
            var scale = PixelScale();
            var dx = Mathf.Min(r.width * .5f, Pixels / scale.x);
            var dy = Mathf.Min(r.height * .5f, Pixels / scale.y);
            if (Underline)
            {
                AddQuad(mesh, new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin + dy), color);
                return;
            }
            float radius = Mathf.Min(Radius, Mathf.Min(r.width, r.height) * .5f);
            var inner = new Rect(r.xMin + dx, r.yMin + dy, Mathf.Max(0, r.width - 2 * dx), Mathf.Max(0, r.height - 2 * dy));
            const int steps = 6;
            for (int corner = 0; corner < 4; corner++)
            {
                var center = new Vector2(corner == 0 || corner == 3 ? r.xMax - radius : r.xMin + radius,
                    corner < 2 ? r.yMax - radius : r.yMin + radius);
                var innerRadius = Mathf.Max(0, radius - Mathf.Max(dx, dy));
                var innerCenter = new Vector2(corner == 0 || corner == 3 ? inner.xMax - innerRadius : inner.xMin + innerRadius,
                    corner < 2 ? inner.yMax - innerRadius : inner.yMin + innerRadius);
                for (int i = 0; i <= steps; i++)
                {
                    float angle = (corner * 90 + i * 90f / steps) * Mathf.Deg2Rad;
                    var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    mesh.AddVert(center + direction * radius, color, Vector2.zero);
                    mesh.AddVert(innerCenter + direction * innerRadius, color, Vector2.zero);
                }
            }
            int pairs = 4 * (steps + 1);
            for (int i = 0; i < pairs; i++)
            {
                int current = i * 2, next = ((i + 1) % pairs) * 2;
                mesh.AddTriangle(current, next, current + 1);
                mesh.AddTriangle(current + 1, next, next + 1);
            }
        }

        internal static void AddQuad(VertexHelper mesh, Vector2 min, Vector2 max, Color tint)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector2(min.x, min.y), tint, Vector2.zero);
            mesh.AddVert(new Vector2(min.x, max.y), tint, Vector2.zero);
            mesh.AddVert(new Vector2(max.x, max.y), tint, Vector2.zero);
            mesh.AddVert(new Vector2(max.x, min.y), tint, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
