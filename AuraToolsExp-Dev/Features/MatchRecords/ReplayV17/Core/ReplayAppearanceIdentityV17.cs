using System;

namespace AuraToolsExp.Dll.Features.MatchRecords.ReplayV17.Core;

internal static class ReplayAppearanceIdentityV17
{
    // Provenance remains the gameplay role. Different recorded appearances need
    // different presentation descriptors even when two players share that role.
    internal static string Entity(string contentDescriptorId, string qualifiedSkinId, string contentHash)
        => string.IsNullOrWhiteSpace(qualifiedSkinId) && string.IsNullOrWhiteSpace(contentHash) ? contentDescriptorId
            : contentDescriptorId + ":appearance:"
              + ReplayCanonicalJsonV17.Sha256Text(qualifiedSkinId + "\n" + contentHash).Substring(0, 24);
}
