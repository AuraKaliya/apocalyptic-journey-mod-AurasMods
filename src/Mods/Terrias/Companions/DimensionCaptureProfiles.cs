using Aura.Core.Api.Companions;

namespace Terrias.Companions;

internal static class DimensionCaptureProfiles
{
    internal static readonly CaptureTerminalProfile[] Forms=
    {
        // The Demon King's native phase changes replace its row, not its dictionary identity.
        new CaptureTerminalProfile("enemy_10051","*",CaptureRetirementMode.Captured).WithDictionaryEntry("enemy_10048"),
        new CaptureTerminalProfile("enemy_10052","*",CaptureRetirementMode.Captured).WithDictionaryEntry("enemy_10048"),
        new CaptureTerminalProfile("*","*",CaptureRetirementMode.Captured),
    };
}
