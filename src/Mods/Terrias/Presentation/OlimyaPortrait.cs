using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Roles;

namespace Terrias.Presentation;

public sealed class OlimyaPortrait : ICoreModule
{
    private static readonly Version Revision = new(1, 0, 0);
    private static readonly Version AnimationRevision = new(1, 1, 0);
    private static Version VersionFor(string path) => path switch
    {
        "Status.png" or "Avatar.png" or "ChoiceIcon.png" => Revision,
        _ => path.StartsWith("Live2D/", StringComparison.Ordinal) ? Revision : AnimationRevision
    };

    public Result<Unit> Activate(ICoreSession session) => NamedRoleSkin.Register(session,
        OlimyaGold.Career, "Skin.Olimya.Invitation", "鎏金邀约",
        InvitationAssets.Root, InvitationAssets.Files, VersionFor,
        () => new PortraitGaze("ArtMeshLayer5", "ArtMeshLayer10"),
        files => new RoleBuffAppearance(OlimyaGold.FalseGold, 1.12, .82, files["Butterflies/Idle.bytes"],
            new[] { "Attack", "Skill", "Defend", "Hit" }.ToDictionary(state => state, state => files["Butterflies/" + state + ".png"])));

    public void Deactivate(ModuleStopReason reason) { }
}
