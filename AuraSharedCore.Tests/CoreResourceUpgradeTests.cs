using AuraShared.Core;

internal static partial class CoreTestSuite
{
    public static void TestResourcePackageUpgradeActivation()
    {
        var root = Path.Combine(tempRoot, "upgrade-activation");
        var sources = Path.Combine(sourceRoot, "upgrade-activation");
        Directory.CreateDirectory(sources);
        File.WriteAllText(Path.Combine(sources, "a.png"), "unchanged image");
        File.WriteAllText(Path.Combine(sources, "b.png"), "previous image");
        using var storage = new AuraSharedStorageCoordinator(root);
        var packages = new AuraSharedPackageCoordinator(storage);
        var previous = new AuraSharedRegistrationCoordinator(storage, packages, "before-upgrade");
        var manifest = new AuraSharedRegistrationManifestV4
        {
            OwnerModId = "Tool", ParticipantKind = AuraSharedParticipantKinds.Tool,
            PackageId = "Tool.Defaults", PackageVersion = 4,
            Resources = new[] { "a", "b" }.Select(id => new AuraSharedResourceDeclarationV4
            {
                ModuleId = "CG", FeatureId = "Feast", ScopeType = "Role", ScopeId = "role-" + id,
                ScopeOwnerModId = "Game", ResourceId = id, Source = id + ".png", FileName = "content.png",
                OriginKind = AuraSharedOriginKinds.ToolRegistered, WriterId = "Tool", DefaultEnabled = true
            }).ToList()
        };
        Assert(previous.Register("Tool", manifest, sources).Activated, "previous resource package is installed and active");
        var scope = manifest.Resources[0].Scope;
        previous.WriteUserOverride(scope, "LocalUser", new AuraSharedLocalOverrideV4 { Enabled = false }, 0);
        var userPath = Path.Combine(root, "CG/Role/role-a/Feast/aura.user.json");
        var userBytes = File.ReadAllBytes(userPath);
        File.WriteAllText(Path.Combine(sources, "manual.png"), "player's own image");
        Assert(previous.UpsertManualResource("Tool", new AuraSharedManualResourceRequestV4
        {
            OwnerModId = "Tool", WriterId = "LocalUser", SourcePath = Path.Combine(sources, "manual.png"),
            Resource = new AuraSharedResourceDeclarationV4
            {
                ModuleId = "CG", FeatureId = "Feast", ScopeType = "Role", ScopeId = "role-a",
                ScopeOwnerModId = "Game", ResourceId = "manual.local", Kind = AuraSharedResourceKinds.File,
                Source = "manual.png", FileName = "content.png"
            }
        }).Success, "player-owned resources coexist with shipped defaults");
        File.WriteAllText(Path.Combine(sources, "b.png"), "updated image");
        var next = new AuraSharedRegistrationCoordinator(storage, packages, "after-upgrade");
        var rejected = next.Register("Tool", manifest, sources);
        var query = new AuraSharedCatalogQueryV4 { ModuleId = "CG", FeatureId = "Feast", OwnerModId = "Tool" };
        Assert(!rejected.Success && !rejected.Activated
               && rejected.Items.Any(item => item.ResourceId == "b" && item.Status == "Conflict")
               && !next.QueryCatalog(query).Entries.Any(item => item.Active),
            "same-version changed content prevents activation of even the unchanged package member");
        manifest.PackageVersion = 5;
        var upgraded = next.Register("Tool", manifest, sources);
        var available = next.QueryCatalog(query).Entries.Where(item => item.Active && item.Available).ToArray();
        Assert(upgraded.Success && upgraded.Activated && available.Length == 2
               && available.Any(item => item.Resource.ResourceId == "a")
               && File.ReadAllText(Path.Combine(root, "CG/Role/role-b/Feast/Tool/b/content.png")) == "updated image",
            "higher resource version activates the complete catalog and installs the changed image");
        Assert(File.ReadAllBytes(userPath).SequenceEqual(userBytes)
               && File.ReadAllText(Path.Combine(root, "CG/Role/role-a/Feast/Tool/manual.local/content.png")) == "player's own image",
            "resource upgrades preserve player overrides and imported files");
        Assert(next.Register("Tool", manifest, sources).Success,
            "re-registering the upgraded package is idempotent");
    }
}
