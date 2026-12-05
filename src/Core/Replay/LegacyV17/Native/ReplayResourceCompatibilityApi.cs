using Aura.Core.Replay.LegacyV17.Contract;
using Witch.UI.Window;

namespace Aura.Core.Replay.LegacyV17.Native;

internal static class ReplayResourceCompatibilityApi
{
    internal static string CurrentGameBuild =>
        (typeof(FightUI).Assembly.GetName().Version?.ToString() ?? "unknown")
        + "+" + typeof(FightUI).Assembly.ManifestModule.ModuleVersionId.ToString("N");
}
