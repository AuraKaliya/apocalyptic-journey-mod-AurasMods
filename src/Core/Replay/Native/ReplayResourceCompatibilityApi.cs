namespace Aura.Core.Replay.Native;

internal static class ReplayResourceCompatibilityApi
{
    internal static string CurrentGameBuild=>Hosting.ReviewedHost.ResourceBuild;
}
