using System;
using Aura.Core.Api.Content;

namespace Terrias.Presentation;

// Orbit and notation hold independent registrations of these same two assets.
internal static class RoleVisualResources
{
    internal static readonly ResourceDescriptor Effects = new ResourceDescriptor(
        "Original.RoleEffects", ResourceKind.Other, new Version(1, 0, 0), "Resources/Media/RoleVisuals/terrias_visuals",
        "b1c5fd8eef331874793c910298e238d6f8a483c736cf8ce53b47207be2a8abdc", ResourceSyncPolicy.SyncFromHost);
    internal static readonly ResourceDescriptor Noise = new ResourceDescriptor(
        "Orbit.Noise", ResourceKind.Image, new Version(1, 0, 0), "Resources/Media/RoleVisuals/WunaOrbitTrailNoise.png",
        "17602c577e39579b1d833704a49506f03cf117ab25835017c8f1a1c50f9da10e", ResourceSyncPolicy.SyncFromHost);
}
