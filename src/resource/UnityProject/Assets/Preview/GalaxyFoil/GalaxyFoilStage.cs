#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using Edition = Aura.Gui.Preview.Galaxy.GalaxyCard.Edition;

namespace Aura.Gui.Preview.Galaxy
{
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class GalaxyFoilStage : MonoBehaviour
    {
        public Camera lens;
        public GalaxyCard[] cards;
        public RectTransform[] controls;
        public Edition edition = Edition.FullArt;
        public bool themeFrame = true, surfaceFoil = true;
        [Range(-1,1)] public float previewX, previewY;
        [Range(0.03f,0.3f)] public float followSeconds = 0.095f;
        readonly Vector2[] pose = new Vector2[3];
        readonly bool[] pinned = new bool[3];

        void OnEnable()
        {
            PreviewFont.Bind(transform);
            Refresh();
        }
        void OnValidate()
        {
            EditorApplication.delayCall -= Refresh;
            EditorApplication.delayCall += Refresh;
        }
        void OnDisable()
        {
            EditorApplication.delayCall -= Refresh;
            PreviewFont.Release();
        }

        public void Refresh()
        {
            if (!this || !isActiveAndEnabled || !lens || cards == null || controls == null) return;
            for (int i=0; i<cards.Length; ++i)
            {
                pose[i] = new Vector2(previewX,previewY);
                pinned[i] = false;
            }
            Draw();
        }
        void Draw()
        {
            for (int i=0; i<cards.Length; ++i)
                cards[i].Present(edition,themeFrame,surfaceFoil,pose[i]);
            for (int i=0; i<controls.Length; ++i)
            {
                bool active = i<3 ? (int)edition == i : edition != Edition.Original && (i==3 ? themeFrame : surfaceFoil);
                controls[i].GetChild(0).gameObject.SetActive(active);
                controls[i].GetComponentInChildren<Text>().color = active
                    ? new Color32(255,227,163,255) : new Color32(175,185,215,255);
            }
        }

        public void Choose(int index)
        {
            if (index<3) edition = (Edition)index;
            else if (edition == Edition.Original) return;
            else if (index == 3) themeFrame = !themeFrame;
            else surfaceFoil = !surfaceFoil;
            Draw();
        }

        void Update()
        {
            if (!lens) return;
            // Preserve the whole proof on narrow Game views.
            float height = Mathf.Max(540,960/lens.aspect);
            lens.fieldOfView = 2 * Mathf.Rad2Deg * Mathf.Atan(height / -lens.transform.position.z);
            if (!Application.IsPlaying(gameObject)) return;
            for (int i=0; i<controls.Length; ++i)
            {
                var key = i==3 ? KeyCode.B : i==4 ? KeyCode.F : KeyCode.Alpha1+i;
                if (Input.GetKeyDown(key)) Choose(i);
            }
            if (Input.GetKeyDown(KeyCode.Escape)) Refresh();
            Point(Input.mousePosition,Input.GetMouseButtonDown(0),Time.unscaledDeltaTime);
        }

        public void Point(Vector2 mouse, bool pressed, float elapsed)
        {
            if (pressed)
                for (int i=0; i<controls.Length; ++i)
                    if (RectTransformUtility.RectangleContainsScreenPoint(controls[i], mouse, lens)) Choose(i);
            for (int i=0; i<cards.Length; ++i)
            {
                var rect = (RectTransform)cards[i].transform;
                var inside = RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,mouse,lens,out Vector2 point)
                    && rect.rect.Contains(point);
                if (pressed && inside) pinned[i] = !pinned[i];
                if (pinned[i]) continue;
                var target = inside ? 2*point / rect.rect.size : Vector2.zero;
                pose[i] = Vector2.Lerp(pose[i],target,1-Mathf.Exp(-elapsed / followSeconds));
                cards[i].Present(edition,themeFrame,surfaceFoil,pose[i]);
            }
        }
    }
}
#endif
