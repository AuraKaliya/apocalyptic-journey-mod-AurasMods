using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Roles;

namespace Terrias.Presentation;

public sealed class LoneerPortrait : ICoreModule
{
    private static readonly Version Revision = new(1, 0, 0);
    private static readonly Version ArtworkRevision = new(1, 1, 0);
    private static readonly Version ClockRevision = new(1, 2, 0);
    private static Version VersionFor(string path) => path switch
    {
        "Clock.bytes" => ClockRevision,
        "Live2D/Loneer.model3.json" or "Live2D/Poster.png" or "Live2D/Loneer.moc3" => ArtworkRevision,
        "Status.png" => Revision,
        _ => path.StartsWith("Live2D/", StringComparison.Ordinal) ? Revision : ArtworkRevision
    };

    public Result<Unit> Activate(ICoreSession session) => NamedRoleSkin.Register(session,
        LoneerMorning.Career, "Skin.Loneer.Starlake", "湖中晨星",
        StarlakeAssets.Root, StarlakeAssets.Files, VersionFor,
        () => new PortraitGaze("ArtMeshLayer4", "ArtMeshLayer8"),
        files => new RoleBuffAppearance(LoneerMorning.Clock, files["Clock.bytes"],
            new RoleBuffLevels(12, 3, refillSamples: 12, refillSeconds: .60, openingSamples: 18, openingSeconds: .90), .18));

    public void Deactivate(ModuleStopReason reason) { }
}
