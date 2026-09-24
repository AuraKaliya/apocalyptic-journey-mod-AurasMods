using AuraShared.Core;
using AuraSkin.Shared.Infrastructure;
using AuraSkin.Shared.Models;
using AuraSkin.Shared.Services;
using Newtonsoft.Json;

var assertions = 0;
var root = Path.Combine(Path.GetTempPath(), "aura-skin-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);

try
{
    AuraSharedPaths.SkinDirectory = Path.Combine(root, "skins");
    AuraSharedPaths.RegistriesRootDirectory = Path.Combine(root, "registry");
    AuraSharedPaths.ConfigDirectory = Path.Combine(root, "config");
    Directory.CreateDirectory(AuraSharedPaths.SkinDirectory);
    Directory.CreateDirectory(AuraSharedPaths.RegistriesRootDirectory);
    Directory.CreateDirectory(AuraSharedPaths.ConfigDirectory);

    var ownerAPath = CreateSkin("owner-a", "OwnerA", "career_1", "summer", "A Summer");
    var ownerBPath = CreateSkin("owner-b", "OwnerB", "career_1", "summer", "B Summer");
    AuraSharedResourceProtocol.Paths["skin/owner-a"] = ownerAPath;
    AuraSharedResourceProtocol.Paths["skin/owner-b"] = ownerBPath;
    SkinPackageInstaller.ActiveResources.Add(Resource("OwnerA", "skin/owner-a", 10));
    SkinPackageInstaller.ActiveResources.Add(Resource("OwnerB", "skin/owner-b", 20));

    SkinRegistry.Reload();
    var candidates = SkinRegistry.GetCandidates("1", "summer");
    Assert(candidates.Count == 2, "semantic duplicates from different owners are retained");
    Assert(candidates[0].OwnerModId == "OwnerB", "candidate priority is deterministic");
    Assert(SkinRegistry.Find("career_1", "summer")?.OwnerModId == "OwnerB", "bare references use candidate order");
    Assert(SkinRegistry.FindQualified("OwnerA:career_1:summer")?.OwnerModId == "OwnerA", "qualified identity resolves exactly");
    Assert(SkinRegistry.ResolveReference("career_1", "OwnerA:summer")?.OwnerModId == "OwnerA", "legacy owner-qualified reference stays deterministic");

    SkinRegistry.ConfigureCandidateEnablement(true, new[] { "OwnerA:career_1:summer" });
    Assert(SkinRegistry.GetForCareer("career_1").Single().OwnerModId == "OwnerA", "tool-managed candidate enablement filters effective candidates");
    Assert(SkinRegistry.GetAllForCareer("career_1").Count == 2, "candidate enablement does not delete registrations");
    SkinRegistry.ConfigureCandidateEnablement(false, null);
    Assert(SkinRegistry.GetForCareer("career_1").Count == 2, "unconfigured selection keeps content candidates enabled");

    SkinRegistry.ConfigureCandidateOverrides(new[]
    {
        new KeyValuePair<string, bool>("OwnerB:career_1:summer", false)
    });
    Assert(SkinRegistry.Find("career_1", "summer")?.OwnerModId == "OwnerA", "explicit candidate override changes effective resolution only");
    SkinRegistry.ConfigureCandidateEnablement(false, null);

    var manifestPath = Path.Combine(ownerAPath, "skin.json");
    Assert(SkinPaths.ResolveManifestAsset(manifestPath, "Character", false).EndsWith("Character.png", StringComparison.OrdinalIgnoreCase),
        "manifest assets resolve supported implicit extensions");
    File.WriteAllText(Path.Combine(root, "outside.png"), "outside");
    Assert(SkinPaths.ResolveManifestAsset(manifestPath, "../outside.png", false) == "", "manifest assets cannot escape their skin directory");

    AuraSharedConfigStore.Reset();
    SkinSelectionStore.Load();
    SkinSelectionStore.Set("1", " OwnerA:career_1:summer ");
    Assert(SkinSelectionStore.Get("career_1") == "OwnerA:career_1:summer", "selections normalize career ids and trim qualified identities");
    Assert(SkinSelectionStore.TryRemapSelection("career_1", "summer", "OwnerB:career_1:summer"), "explicit remapping accepts a matching legacy suffix");
    Assert(SkinSelectionStore.Get("career_1") == "OwnerB:career_1:summer", "selection remapping persists the new qualified identity");
    SkinSelectionStore.Set("career_1", "");
    Assert(SkinSelectionStore.Get("career_1") == "", "empty selection restores the native default");

    using (var careerScope = SkinScopedSelectionStore.Push(
               "ReplayTest", "career_1", "", "OwnerA:career_1:summer"))
    {
        Assert(SkinScopedSelectionStore.Get("career_1") == "OwnerA:career_1:summer",
            "a runtime skin scope overrides the career without changing persistent selection");
        using (var instanceScope = SkinScopedSelectionStore.Push(
                   "ReplayTest", "career_1", "player-b", "OwnerB:career_1:summer"))
        {
            Assert(SkinScopedSelectionStore.Get("career_1", "player-b") == "OwnerB:career_1:summer"
                   && SkinScopedSelectionStore.Get("career_1", "player-a") == "OwnerA:career_1:summer",
                "instance-scoped replay skin selection wins only for its recorded actor");
        }
        Assert(SkinScopedSelectionStore.Get("career_1", "player-b") == "OwnerA:career_1:summer",
            "disposing an instance scope reveals the enclosing career scope");
    }
    Assert(SkinScopedSelectionStore.Get("career_1") == ""
           && SkinSelectionStore.Get("career_1") == "",
        "disposing replay skin scopes restores the unchanged persistent selection");

    Assert(SkinProtocolCompatibility.IsCompatible(7, 7, 7, 7), "equal skin protocol ranges are compatible");
    Assert(SkinProtocolCompatibility.IsCompatible(9, 7, 10, 8), "overlapping skin protocol ranges are compatible");
    Assert(!SkinProtocolCompatibility.IsCompatible(9, 7, 6, 5), "remote protocols below the local minimum are rejected");
    Assert(!SkinProtocolCompatibility.IsCompatible(9, 7, 12, 10), "remote minimums above the local current version are rejected");
    Assert(!SkinProtocolCompatibility.IsCompatible(9, 7, 7, 8), "invalid remote protocol ranges are rejected");
    Assert(!SkinProtocolCompatibility.IsCompatible(0, 0, 7, 7), "invalid local protocol ranges are rejected");

    Assert(!SkinPackageValidationPolicy.TryValidateManifest(null, out _), "missing package manifests are rejected");
    Assert(!SkinPackageValidationPolicy.TryValidateManifest(Package(schemaVersion: 2), out _), "unsupported package schemas are rejected");
    Assert(!SkinPackageValidationPolicy.TryValidateManifest(Package(packageId: " "), out _), "empty package identities are rejected");
    Assert(!SkinPackageValidationPolicy.TryValidateManifest(Package(packageVersion: 0), out _), "non-positive package versions are rejected");
    Assert(!SkinPackageValidationPolicy.TryValidateManifest(Package(includeResource: false), out _), "packages without resources are rejected");
    Assert(SkinPackageValidationPolicy.TryValidateManifest(Package(), out var packageError) && packageError == "",
        "well-formed package manifests pass preflight validation");

    var packageDirectory = Path.Combine(root, "package");
    var sourceDirectory = Path.Combine(packageDirectory, "character", "summer");
    Directory.CreateDirectory(sourceDirectory);
    Assert(SkinPackageValidationPolicy.TryResolveSourceDirectory(
            packageDirectory,
            "character/summer",
            out var relativeSource,
            out var resolvedSource,
            out var sourceError)
           && relativeSource == "character/summer"
           && Path.GetFullPath(resolvedSource) == Path.GetFullPath(sourceDirectory)
           && sourceError == "",
        "existing relative package sources pass preflight validation");
    Assert(!SkinPackageValidationPolicy.TryResolveSourceDirectory(packageDirectory, "", out _, out _, out _),
        "empty package sources are rejected");
    Assert(!SkinPackageValidationPolicy.TryResolveSourceDirectory(packageDirectory, Path.GetFullPath(sourceDirectory), out _, out _, out _),
        "rooted package sources are rejected");
    Assert(!SkinPackageValidationPolicy.TryResolveSourceDirectory(packageDirectory, "../outside", out _, out _, out _),
        "package source traversal is rejected");
    Assert(!SkinPackageValidationPolicy.TryResolveSourceDirectory(packageDirectory, "character/missing", out _, out _, out _),
        "missing package sources are rejected");

    TestSharing();
    Console.WriteLine($"AuraSkinShared tests passed: {assertions} assertions.");
}
finally
{
    SkinPackageInstaller.ActiveResources.Clear();
    AuraSharedResourceProtocol.Paths.Clear();
    if (Directory.Exists(root))
    {
        Directory.Delete(root, recursive: true);
    }
}

string CreateSkin(string directoryName, string owner, string careerId, string skinId, string name)
{
    var directory = Path.Combine(root, directoryName);
    Directory.CreateDirectory(directory);
    File.WriteAllText(Path.Combine(directory, "Character.png"), owner);
    File.WriteAllText(Path.Combine(directory, "skin.json"), JsonConvert.SerializeObject(new
    {
        schemaVersion = 2,
        enabled = true,
        targetCareerId = careerId,
        skinId,
        name,
        preview = "Character.png",
        assets = new { CareerImage = "Character.png" }
    }));
    return directory;
}

SkinPackageInstaller.RegisteredSkinResource Resource(string owner, string canonicalPath, int priority)
{
    return new SkinPackageInstaller.RegisteredSkinResource
    {
        OwnerModId = owner,
        PackageId = owner + ".Skins",
        PackageVersion = 1,
        Priority = priority,
        TargetCareerId = "career_1",
        SkinId = "summer",
        CanonicalRelativePath = canonicalPath
    };
}

SkinPackageManifest Package(
    int schemaVersion = 1,
    string packageId = "Owner.Skins",
    int packageVersion = 1,
    bool includeResource = true)
{
    return new SkinPackageManifest
    {
        SchemaVersion = schemaVersion,
        PackageId = packageId,
        PackageVersion = packageVersion,
        Resources = includeResource
            ? new List<SkinPackageResource> { new() { Source = "character/summer" } }
            : new List<SkinPackageResource>()
    };
}

void Assert(bool condition, string name)
{
    if (!condition)
    {
        throw new InvalidOperationException("Assertion failed: " + name);
    }
    assertions++;
}

void TestSharing()
{
    var groups = new[] {
        new SkinCharacterGroup { GroupId = "amelia", Name = "阿米莉娅", CareerIds = new() { "career_1", "career_17" } },
        new SkinCharacterGroup { GroupId = "emiya", Name = "厄米娅", CareerIds = new() { "career_6", "career_12", "career_18" } }
    };
    SkinCharacterRegistry.Register("Official", groups, new[] { "career_4", "career_13" });
    SkinCharacterRegistry.Register("Official", groups, new[] { "career_4", "career_13" });
    Assert(SkinRegistry.GetForCareer("17").Count == 2, "group members share existing package candidates without duplicating packages");
    Assert(SkinRegistry.ResolveReference("career_17", "OwnerA:career_1:summer")?.OwnerModId == "OwnerA", "cross-form qualified references preserve their original owner");
    Assert(SkinRegistry.ResolveReference("career_17", "summer", "OwnerA")?.OwnerModId == "OwnerA", "legacy owner references cannot select another owner");
    Assert(SkinRegistry.ResolveReference("career_6", "OwnerA:career_1:summer") == null, "unrelated groups cannot borrow skins");
    Assert(SkinRegistry.GetAllForCareer("career_13").Count == 0 && SkinCharacterRegistry.Members("career_4").Count == 0, "temporary forms are excluded");
    var rejected = false;
    try { SkinCharacterRegistry.Register("Foreign", new[] { new SkinCharacterGroup { GroupId = "collision", CareerIds = new() { "career_1", "Foreign_role" } } }); }
    catch (ArgumentException) { rejected = true; }
    Assert(rejected && SkinCharacterRegistry.Members("career_1").Count == 2, "conflicting foreign group registration is atomic");
    groups[0].CareerIds.Clear();
    Assert(SkinCharacterRegistry.Members("career_1").Count == 2, "caller mutation cannot change registered membership");
    foreach (var id in new[] { "career_1", "career_17", "career_6", "career_12", "career_18", "career_13" })
    {
        AuraSkin.Shared.GameApi.CareerConfigApi.Careers[id] = new DataConfig {
            data = new Dictionary<string,string> { ["Id"] = id, ["Name"] = id, ["Animation"] = "Native/" + id,
                ["Character"] = "Portrait/" + id, ["CareerImage"] = "Portrait/" + id }
        };
        ResourceLoader.Frames["Native/" + id + "/Idle"] = new[] { new UnityEngine.Sprite { name = id } };
    }
    PlayerManager.Instance = new PlayerManager();
    AuraSkin.Shared.Mechanics.SkinRuntime.Initialize();
    Assert(SkinRegistry.GetForCareer("career_17").Any(skin => skin.QualifiedSkinId == "native://BaseGame/career_1"), "native appearances join package candidates");
    Assert(!SkinRegistry.GetForCareer("career_17").Any(skin => skin.QualifiedSkinId == "native://BaseGame/career_17"), "own native appearance is the default, not a duplicate candidate");
    var one = AuraSkin.Shared.GameApi.CareerConfigApi.Careers["career_1"];
    var idol = AuraSkin.Shared.GameApi.CareerConfigApi.Careers["career_17"];
    AuraSkin.Shared.Mechanics.SkinRuntime.Select(one, "native://BaseGame/career_17");
    AuraSkin.Shared.Mechanics.SkinRuntime.Select(idol, "OwnerA:career_1:summer");
    Assert(SkinSelectionStore.Get("career_1") == "native://BaseGame/career_17"
        && SkinSelectionStore.Get("career_17") == "OwnerA:career_1:summer", "each form persists an independent selection");
    AuraSkin.Shared.Mechanics.SkinRuntime.Select(idol, "not-a-skin");
    Assert(SkinSelectionStore.Get("career_17") == "OwnerA:career_1:summer", "invalid selection does not erase an existing choice");
    var native = SkinRegistry.FindQualified("native://BaseGame/career_17")!;
    var rootA = AuraSkin.Shared.Mechanics.SkinRuntime.ResolveAnimationRoot("career_1", "local");
    Assert(SkinAppearanceResources.ResolveAnimationPath(rootA + "/Idle") == "Native/career_17/Idle", "native appearance resolves original resources");
    Assert(SkinAppearanceResources.ResolveAnimationPath(rootA + "/Special") == "Native/career_17/Idle", "missing native action uses the chosen appearance idle and config together");
    Assert(!ResourceLoader.redirectedPaths.ContainsKey("Native/career_1/Idle"), "native addresses are never redirected");
    AuraSkin.Shared.Mechanics.SkinRuntime.ApplyRemoteSelection(new SkinSelectionSnapshot { PlayerId = "remote", CareerId = "career_1" });
    Assert(AuraSkin.Shared.Mechanics.SkinRuntime.GetSelectedSkin("career_1", "remote") == null, "remote default must not inherit the local skin");
    AuraSkin.Shared.Mechanics.SkinRuntime.ApplyRemoteSelection(new SkinSelectionSnapshot { PlayerId = "remote", CareerId = "career_1", SkinId = "native",
        QualifiedSkinId = native.QualifiedSkinId, ContentHash = "wrong" });
    Assert(AuraSkin.Shared.Mechanics.SkinRuntime.GetSelectedSkin("career_1", "remote") == null, "hash mismatch stays at native presentation");
    AuraSkin.Shared.Mechanics.SkinRuntime.ApplyRemoteSelection(new SkinSelectionSnapshot { PlayerId = "remote", CareerId = "career_1", SkinId = "native",
        QualifiedSkinId = "native://BaseGame/career_1" });
    var rootB = AuraSkin.Shared.Mechanics.SkinRuntime.ResolveAnimationRoot("career_1", "remote");
    Assert(rootA != rootB && SkinAppearanceResources.ResolveAnimationPath(rootB + "/Idle") == "Native/career_1/Idle", "same-career players resolve independent animations");
    AuraSkin.Shared.Mechanics.SkinRuntime.Reload();
    Assert(AuraSkin.Shared.Mechanics.SkinRuntime.GetSelectedSkin("career_1", "remote")?.TargetCareerId == "career_1", "catalog reload retains remote selection");
    var emiya = AuraSkin.Shared.GameApi.CareerConfigApi.Careers["career_12"];
    AuraSkin.Shared.Mechanics.SkinRuntime.Select(emiya, "native://BaseGame/career_6");
    Assert(AuraSkin.Shared.Mechanics.SkinRuntime.ResolveAnimationRoot("career_13", "local") == "", "battle transformation leaves native visuals in control");
    Assert(AuraSkin.Shared.Mechanics.SkinRuntime.GetSelectedSkin("career_12", "local")?.TargetCareerId == "career_6", "returning from transformation restores the stored form selection");
    AuraSkin.Shared.Mechanics.SkinRuntime.ConfigurePresentation(false, false);
    Assert(AuraSkin.Shared.Mechanics.SkinRuntime.ResolveAnimationRoot("career_1", "local") == "", "module disable restores native lookup");
    AuraSkin.Shared.Mechanics.SkinRuntime.ConfigurePresentation(true, true);
    Assert(AuraSkin.Shared.Mechanics.SkinRuntime.GetSelectedSkin("career_1", "local")?.TargetCareerId == "career_17", "module reenable retains choices");
    using (AuraSkin.Shared.Mechanics.SkinRuntime.PushScopedSelection("Test", "career_1", "local", ""))
        Assert(AuraSkin.Shared.Mechanics.SkinRuntime.GetSelectedSkin("career_1", "local") == null, "explicit scoped default overrides a persisted custom skin");
    Assert(AuraSkin.Shared.Mechanics.SkinRuntime.GetSelectedSkin("career_1", "local")?.TargetCareerId == "career_17", "scope disposal restores the persistent appearance");
    SkinCharacterRegistry.Register("Content", new[] { new SkinCharacterGroup { GroupId = "amelia", Name = "阿米莉娅", CareerIds = new() { "Content_a", "Content_b" } } });
    foreach (var id in new[] { "Content_a", "Content_b" })
        AuraSkin.Shared.GameApi.CareerConfigApi.Careers[id] = new DataConfig { data = new Dictionary<string,string> { ["Id"] = id, ["Animation"] = "Mod/" + id } };
    AuraSkin.Shared.Mechanics.SkinRuntime.Reload();
    Assert(SkinRegistry.FindQualified("native://Content/Content_a")?.OwnerModId == "Content", "MOD original appearances preserve the content owner");
    Assert(SkinRegistry.ResolveReference("career_1", "native://Content/Content_a") == null, "identical display names in another MOD never join a native group");
    SkinCharacterRegistry.Unregister("Content");
    SkinCharacterRegistry.Unregister("Official");
    Assert(SkinRegistry.ResolveReference("career_17", "OwnerA:career_1:summer") == null
        && SkinSelectionStore.Get("career_17") == "OwnerA:career_1:summer", "unregistering a group removes applicability without destroying retained user data");
}
