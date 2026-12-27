using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Roles;

namespace Terrias.Presentation;

public sealed class ColumbinaPortrait : ICoreModule
{
    private static readonly Version Revision = new(1, 0, 0);
    private static readonly Version PoseRevision = new(1, 1, 0);
    private static Version VersionFor(string path) => path switch
    {
        "Attack.png" or "Skill.png" or "Defend.png" or
        "Ripples/Attack.png" or "Ripples/Skill.png" or "Ripples/Defend.png" => PoseRevision,
        _ => Revision
    };

    public Result<Unit> Activate(ICoreSession session) => NamedRoleSkin.Register(session,
        ColumbinaMoon.Career, "Skin.Columbina.MoonTide", "月归花海",
        MoonTideAssets.Root, MoonTideAssets.Files, VersionFor, null,
        files => new RoleBuffAppearance(ColumbinaMoon.Ripple, 1.05, .80, files["Ripples/Idle.bytes"],
            new[] { "Attack", "Skill", "Defend", "Hit" }.ToDictionary(state => state, state => files["Ripples/" + state + ".png"])));

    public void Deactivate(ModuleStopReason reason) { }
}
