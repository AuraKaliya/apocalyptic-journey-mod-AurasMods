using UnityEngine;
using AuraTools.DetailUi;

namespace AuraToolsExp.Dll.Features.Settings;

internal static class ToolboxVisualSpec
{
    internal const float CategoryWidth = 168f;
    internal const float CategoryHeight = 48f;
    internal const float HeaderHeight = 60f;
    internal const float ModuleRowHeight = 78f;
    internal const float ModuleIconSize = 46f;
    internal const float IconButtonSize = 42f;
    internal const float CheckboxSize = 32f;
    internal const float SearchWidth = 252f;
    internal const float Spacing = 8f;

    internal const float TitleSize = 20f;
    internal const float StatusSize = 16f;
    internal const float DescriptionSize = 14f;
    internal const float CategorySize = 16f;
    internal const float CountSize = 14f;

    internal static readonly Color Workspace = ToolboxDesignTokens.Canvas;
    internal static readonly Color Row = ToolboxDesignTokens.Surface;
    internal static readonly Color RowHighlighted = ToolboxDesignTokens.SurfaceRaised;
    internal static readonly Color Control = ToolboxDesignTokens.Control;
    internal static readonly Color Text = ToolboxDesignTokens.Text;
    internal static readonly Color MutedText = ToolboxDesignTokens.Muted;
    internal static readonly Color Accent = ToolboxDesignTokens.Accent;
    internal static readonly Color Success = ToolboxDesignTokens.Success;
    internal static readonly Color Warning = ToolboxDesignTokens.Warning;
    internal static readonly Color Error = ToolboxDesignTokens.Danger;
    internal static readonly Color Disabled = ToolboxDesignTokens.Disabled;
}
