using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuraTools.DetailUi
{
    internal enum ToolboxControlKind { Secondary, Primary, Quiet, Destructive, Tab, Field, Menu }

    /// <summary>One visual state owner for both tool pages and workshop controls; never changes commands or values.</summary>
    internal sealed class ToolboxControlStyle : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IPointerUpHandler, ISelectHandler, IDeselectHandler
    {
        private Selectable control = null!;
        private Graphic background = null!;
        private ToolboxOutline border = null!, focus = null!;
        private Text[] texts = System.Array.Empty<Text>();
        private TMP_Text[] tmpTexts = System.Array.Empty<TMP_Text>();
        private Graphic? icon;
        private TMP_InputField? tmpInput;
        private InputField? legacyInput;
        private bool hovered, pressed, focused, selected, invalid, busy;
        private int previous = -1;
        internal ToolboxControlKind Kind { get; private set; }
        internal bool Selected => selected;
        internal bool Invalid => invalid;

        internal static ToolboxControlStyle Attach(Selectable control, ToolboxControlKind kind = ToolboxControlKind.Secondary, GameObject? surfaceOwner = null)
        {
            var view = control.GetComponent<ToolboxControlStyle>() ?? control.gameObject.AddComponent<ToolboxControlStyle>();
            var owner = surfaceOwner != null ? surfaceOwner : control.gameObject;
            view.control = control; view.background = surfaceOwner != null ? surfaceOwner.GetComponent<Image>() : control.targetGraphic;
            view.Kind = kind; control.transition = Selectable.Transition.None;
            if (view.background is Image image) ToolboxSurfaceShape.Apply(image);
            view.border = ToolboxOutline.Attach(owner, ToolboxDesignTokens.BorderControl);
            view.focus = ToolboxOutline.Attach(owner, Color.clear, "FocusBorder", 6);
            view.focus.Pixels = 2;
            view.focus.rectTransform.offsetMin = new Vector2(-3, -3);
            view.focus.rectTransform.offsetMax = new Vector2(3, 3);
            view.tmpInput = control as TMP_InputField; view.legacyInput = control as InputField;
            view.texts = control.GetComponentsInChildren<Text>(true);
            view.tmpTexts = control.GetComponentsInChildren<TMP_Text>(true);
            view.previous = -1; view.Refresh();
            return view;
        }

        internal void SetSelected(bool value) { selected = value; Refresh(); }
        internal void SetInvalid(bool value) { invalid = value; Refresh(); }
        internal void SetBusy(bool value) { busy = value; Refresh(); }
        internal void BindIcon(Graphic value) { icon = value; previous = -1; Refresh(); }
        internal void Refresh()
        {
            if (control == null || background == null || border == null) return;
            bool enabled = control.IsInteractable();
            bool isField = Kind == ToolboxControlKind.Field;
            bool editing = isField && (tmpInput != null ? tmpInput.isFocused : legacyInput != null && legacyInput.isFocused);
            bool readOnly = isField && (tmpInput != null ? tmpInput.readOnly : legacyInput != null && legacyInput.readOnly);
            bool hasFocus = focused || editing;
            int state = (enabled ? 1 : 0) | (hovered ? 2 : 0) | (pressed ? 4 : 0) | (hasFocus ? 8 : 0)
                | (selected ? 16 : 0) | (invalid ? 32 : 0) | (busy ? 64 : 0) | (readOnly ? 128 : 0) | (editing ? 256 : 0) | ((int)Kind << 10);
            if (state == previous) return;
            previous = state;
            bool primary = Kind == ToolboxControlKind.Primary;
            bool quiet = Kind == ToolboxControlKind.Quiet || Kind == ToolboxControlKind.Tab || Kind == ToolboxControlKind.Menu;
            var fill = isField ? ToolboxDesignTokens.Field : primary ? ToolboxDesignTokens.Accent : quiet ? Color.clear : ToolboxDesignTokens.Control;
            var edge = quiet ? Color.clear : ToolboxDesignTokens.BorderControl;
            var ink = primary ? ToolboxDesignTokens.AccentInk : ToolboxDesignTokens.Text;
            if (isField && editing) fill = ToolboxDesignTokens.SurfaceRaised;
            if (Kind == ToolboxControlKind.Destructive) edge = ink = ToolboxDesignTokens.Danger;
            if (selected)
            {
                fill = Color.Lerp(ToolboxDesignTokens.SurfaceRaised, ToolboxDesignTokens.Accent, .12f);
                edge = ink = ToolboxDesignTokens.Accent;
            }
            if (enabled && (hovered || hasFocus) && !isField)
            {
                fill = primary ? Color.Lerp(ToolboxDesignTokens.Accent, Color.white, .15f) : ToolboxDesignTokens.Hover;
                if (quiet) edge = ToolboxDesignTokens.BorderControl;
            }
            if (enabled && pressed && !isField) fill = primary ? Color.Lerp(ToolboxDesignTokens.Accent, Color.black, .12f) : ToolboxDesignTokens.Pressed;
            if (!enabled || busy)
            {
                fill = isField ? ToolboxDesignTokens.Field : ToolboxDesignTokens.Surface;
                ink = ToolboxDesignTokens.Disabled; edge = Color.Lerp(ToolboxDesignTokens.BorderControl, ToolboxDesignTokens.Surface, .35f);
            }
            if (invalid) edge = ToolboxDesignTokens.Danger;
            background.color = fill;
            background.CrossFadeColor(Color.white, 0, true, true);
            border.Underline = Kind == ToolboxControlKind.Tab;
            border.Pixels = selected || invalid || border.Underline ? 2 : 1;
            border.color = edge; border.SetVerticesDirty();
            focus.color = hasFocus && enabled ? ToolboxDesignTokens.Focus : Color.clear;
            if (!isField)
            {
                foreach (var text in texts) if (text != null) text.color = ink;
                foreach (var text in tmpTexts) if (text != null) { text.color = ink; if (primary) text.fontStyle |= FontStyles.Bold; }
                if (icon != null) icon.color = ink;
            }
        }
        private void LateUpdate() { Refresh(); }
        public void OnPointerEnter(PointerEventData e) { hovered = true; Refresh(); }
        public void OnPointerExit(PointerEventData e) { hovered = pressed = false; Refresh(); }
        public void OnPointerDown(PointerEventData e) { if (e.button == PointerEventData.InputButton.Left) pressed = true; Refresh(); }
        public void OnPointerUp(PointerEventData e) { pressed = false; Refresh(); }
        public void OnSelect(BaseEventData e) { focused = true; Refresh(); }
        public void OnDeselect(BaseEventData e) { focused = pressed = false; Refresh(); }
        private void OnDisable() { hovered = pressed = focused = false; previous = -1; }
        private void OnEnable() { previous = -1; Refresh(); }
    }
}
