using AuraUi.Shared;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.Settings;

internal static class AuraToolsUiTheme
{
    private const string StyleId = "AuraToolsExp:arcane";

    public static AuraUiTheme Current { get; } = AuraUiStyleRegistry.RegisterDerived(
        StyleId,
        AuraUiStyleIds.Default,
        theme =>
        {
            theme.Background = ToolboxVisualSpec.Workspace;
            theme.Panel = ToolboxVisualSpec.Row;
            theme.Control = ToolboxVisualSpec.Control;
            theme.ControlHighlighted = ToolboxVisualSpec.RowHighlighted;
            theme.Accent = ToolboxVisualSpec.Accent;
            theme.Text = ToolboxVisualSpec.Text;
            theme.MutedText = ToolboxVisualSpec.MutedText;
            theme.Typography.TitleSize = 24f;
            theme.Typography.SectionSize = 20f;
            theme.Typography.BodySize = 16f;
            theme.Typography.HintSize = 14f;
            theme.Typography.ButtonSize = 16f;
            theme.Typography.MinimumSize = 14f;
            theme.Metrics.SmallSpacing = 8f;
            theme.Metrics.Spacing = 12f;
            theme.Metrics.LargeSpacing = 24f;
            theme.Metrics.ButtonHeight = 40f;
            theme.Metrics.InputHeight = 40f;
            theme.Metrics.CornerPadding = 12f;
        });
}
