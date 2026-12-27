#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview.Galaxy
{
    // Pose belongs to this print. The three cards can share a material without moving each other's light.
    public sealed class FoilLayer : RawImage
    {
        Vector4 lighting;
        protected override void OnCanvasHierarchyChanged()
        {
            base.OnCanvasHierarchyChanged();
            if (canvas) canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1;
        }

        public void Illuminate(Vector2 angle, bool foil, bool fullArt)
        {
            var next = new Vector4(angle.x, angle.y, foil ? 1 : 0, fullArt ? 1 : 0);
            if (next == lighting) return;
            lighting = next;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            base.OnPopulateMesh(vh);
            var vertex = new UIVertex();
            for (var i = 0; i < vh.currentVertCount; ++i)
            {
                vh.PopulateUIVertex(ref vertex, i);
                vertex.uv1 = lighting;
                vh.SetUIVertex(vertex,i);
            }
        }
    }
}
#endif
