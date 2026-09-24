using System;
using AuraUi.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class GameApp
{
    public static GameApp Instance;
    public TMP_FontAsset MainFontAsset;
}
public sealed class RoleTable { public static RoleTable Instance; public DataConfig Career; }
namespace AuraSkin.Shared.Hooks
{
    public static class SkinUiRuntime { public static void RefreshEntryVisuals(Witch.UI.Window.GameEntryUI entry, DataConfig career) { } }
}
namespace UiRaycastSafetyShared
{
    public static class UiRaycastSafeDestroyRuntime
    {
        public static void DisableAndHide(GameObject value, string source, Action<string> log) => value.SetActive(false);
        public static void ScrubGraphicRegistryForFrames(int frames, string source, Action<string> log) { }
    }
}
namespace AuraUi.Shared
{
    public enum AuraUiButtonSoundStyle { Pure }
    public sealed class AuraUiButtonSoundRelay : MonoBehaviour { public void Configure(Button button, AuraUiButtonSoundStyle style) { } }
}
namespace AuraTools.DetailUi
{
    public enum ToolboxControlKind { Primary }
    public sealed class ToolboxControlStyle : MonoBehaviour
    {
        public static ToolboxControlStyle Attach(Button button, ToolboxControlKind kind = ToolboxControlKind.Primary)
            => button.GetComponent<ToolboxControlStyle>() ?? button.gameObject.AddComponent<ToolboxControlStyle>();
        public void SetSelected(bool value) { }
        public void SetBusy(bool value) { }
    }
}
namespace AuraToolsExp.Dll.Features.Settings
{
    internal static class ToolboxVisualSpec { internal static readonly Color Text = Color.white; }
    internal static class ToolboxSurfaceV2
    {
        internal static Image ApplyControl(GameObject root)
        {
            var image = root.AddComponent<Image>(); image.color = new Color(.1f,.1f,.15f); return image;
        }
    }
    internal static class ToolboxTooltipTrigger { internal static void Attach(GameObject root, string reason) { } }
    // The button and TMP creation/measurement are production code; unrelated
    // window hosting, audio and decoration are outside this boundary fixture.
    internal static class AuraToolsUi
    {
        internal static GameObject CreateLayout(string name, Transform parent) => AuraUiComponents.CreateLayout(name, parent);
        internal static LayoutElement EnsureLayoutElement(GameObject root) => AuraUiComponents.EnsureLayoutElement(root);
        internal static void RunConfigAction(Action action) => action();
        internal static TextMeshProUGUI AddTmpFillText(Transform parent, string text, int size, TextAnchor anchor, Color color)
            => AuraUiComponents.ConfigureTmpText(AuraUiComponents.CreateLayout("Text", parent), text, size, 14, anchor, color);
    }
}
