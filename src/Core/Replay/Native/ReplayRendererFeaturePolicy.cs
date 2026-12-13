using Aura.Core.Replay.Contract;
using System;

namespace Aura.Core.Replay.Native;

internal enum ReplayRendererFeatureDisposition
{
    RetainOwnedClone,
    ExcludeFromReplay,
    RejectProfile
}

internal sealed class ReplayRendererFeatureDecision
{
    internal string FeatureType { get; set; } = "";
    internal bool SourceActive { get; set; }
    internal ReplayRendererFeatureDisposition Disposition { get; set; }
    internal bool RequiresIntermediateColor { get; set; }
    internal string Reason { get; set; } = "";
}

internal static class ReplayRendererFeaturePolicy
{
    internal const string FullScreenPassRendererFeature =
        "UnityEngine.Rendering.Universal.FullScreenPassRendererFeature";
    internal const string UiBlurGrabPassFeature = "UIBlurGrabPassFeature";

    internal static ReplayRendererFeatureDecision Decide(string featureType, bool sourceActive)
    {
        var normalized = (featureType ?? "").Trim();
        if (normalized.Length == 0)
            return Reject(normalized, sourceActive, "renderer-feature-type-missing");
        if (!sourceActive)
            return new ReplayRendererFeatureDecision
            {
                FeatureType = normalized,
                SourceActive = false,
                Disposition = ReplayRendererFeatureDisposition.ExcludeFromReplay,
                Reason = "source-feature-inactive"
            };
        if (string.Equals(normalized, FullScreenPassRendererFeature, StringComparison.Ordinal))
            return new ReplayRendererFeatureDecision
            {
                FeatureType = normalized,
                SourceActive = true,
                Disposition = ReplayRendererFeatureDisposition.RetainOwnedClone,
                RequiresIntermediateColor = true,
                Reason = "render-graph-full-screen-pass-with-owned-intermediate-color"
            };
        if (string.Equals(normalized, UiBlurGrabPassFeature, StringComparison.Ordinal)
            || normalized.EndsWith("." + UiBlurGrabPassFeature, StringComparison.Ordinal))
            return new ReplayRendererFeatureDecision
            {
                FeatureType = normalized,
                SourceActive = true,
                Disposition = ReplayRendererFeatureDisposition.ExcludeFromReplay,
                Reason = "main-camera-ui-blur-pass-has-no-render-graph-implementation"
            };
        return Reject(normalized, sourceActive, "unknown-active-renderer-feature");
    }

    private static ReplayRendererFeatureDecision Reject(
        string featureType,
        bool sourceActive,
        string reason) => new()
    {
        FeatureType = featureType,
        SourceActive = sourceActive,
        Disposition = ReplayRendererFeatureDisposition.RejectProfile,
        Reason = reason
    };
}
