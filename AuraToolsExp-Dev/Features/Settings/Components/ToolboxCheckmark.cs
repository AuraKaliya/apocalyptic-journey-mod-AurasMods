using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuraTools.DetailUi
{
    internal sealed class ToolboxCheckmark : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); var r = rectTransform.rect;
            Line(mesh, new Vector2(r.xMin + r.width * .22f, r.yMin + r.height * .51f), new Vector2(r.xMin + r.width * .43f, r.yMin + r.height * .3f));
            Line(mesh, new Vector2(r.xMin + r.width * .43f, r.yMin + r.height * .3f), new Vector2(r.xMin + r.width * .8f, r.yMin + r.height * .74f));
        }
        private void Line(VertexHelper mesh, Vector2 a, Vector2 b)
        {
            var d = (b - a).normalized; var n = new Vector2(-d.y, d.x) * 1.2f;
            int start = mesh.currentVertCount;
            mesh.AddVert(a - n, color, Vector2.zero); mesh.AddVert(a + n, color, Vector2.zero);
            mesh.AddVert(b + n, color, Vector2.zero); mesh.AddVert(b - n, color, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
    internal sealed class ToolboxToggleLabel : MonoBehaviour, IPointerClickHandler
    {
        internal Toggle? Target;
        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left && !e.dragging && Target != null && Target.IsInteractable())
            {
                EventSystem.current?.SetSelectedGameObject(Target.gameObject);
                Target.isOn = !Target.isOn;
            }
        }
    }
    internal sealed class ToolboxClickShield : MonoBehaviour, IPointerClickHandler, IPointerDownHandler, IPointerUpHandler
    {
        public void OnPointerClick(PointerEventData e) { }
        public void OnPointerDown(PointerEventData e) { }
        public void OnPointerUp(PointerEventData e) { }
    }
}
