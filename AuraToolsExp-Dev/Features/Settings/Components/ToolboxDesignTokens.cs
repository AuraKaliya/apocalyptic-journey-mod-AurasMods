using UnityEngine;

namespace AuraTools.DetailUi
{
    /// <summary>Canonical product UI tokens, shared by tool pages, workshop controls and acceptance players.</summary>
    internal static class ToolboxDesignTokens
    {
        internal static readonly Color Canvas = Hex(0x0e1120);
        internal static readonly Color Surface = Hex(0x161c2e);
        internal static readonly Color SurfaceRaised = Hex(0x202840);
        internal static readonly Color Field = Hex(0x101525);
        internal static readonly Color Control = Hex(0x242b43);
        internal static readonly Color Hover = Hex(0x303b58);
        internal static readonly Color Pressed = Hex(0x1a2238);
        internal static readonly Color BorderSubtle = Hex(0x343e59);
        internal static readonly Color BorderControl = Hex(0x7e8ba7);
        internal static readonly Color Accent = Hex(0xd4b475);
        internal static readonly Color AccentInk = Hex(0x100e20);
        internal static readonly Color Focus = Hex(0xead49f);
        internal static readonly Color Text = Hex(0xf1efe5);
        internal static readonly Color Muted = Hex(0xaeb5cf);
        internal static readonly Color Disabled = Hex(0x818ca7);
        internal static readonly Color Success = Hex(0x82d3ae);
        internal static readonly Color Warning = Hex(0xe5bd76);
        internal static readonly Color Danger = Hex(0xf09a9a);
        internal const float ControlHeight = 40;
        internal const float ControlRadius = 4;
        internal const float PanelRadius = 8;
        internal static Color Hex(uint value) => new Color((value >> 16) / 255f, ((value >> 8) & 255) / 255f, (value & 255) / 255f, 1);
    }
}
