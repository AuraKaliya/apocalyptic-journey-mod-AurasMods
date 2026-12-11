using System.Reflection;
using Terrias;

[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + RegisteredJson.WitchArchivePath, RegisteredJson.WitchArchiveSha256)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + RegisteredJson.FamiliarGrowthPath, RegisteredJson.FamiliarGrowthSha256)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + RegisteredJson.SpiritArtifactsPath, RegisteredJson.SpiritArtifactsSha256)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + RegisteredJson.ProjectionIntentsPath, RegisteredJson.ProjectionIntentsSha256)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + RegisteredJson.SpiritIntentsPath, RegisteredJson.SpiritIntentsSha256)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + RegisteredJson.SpiritTrainingPath, RegisteredJson.SpiritTrainingSha256)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + RegisteredJson.SpiritElementsPath, RegisteredJson.SpiritElementsSha256)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + RegisteredJson.SpiritReactionsPath, RegisteredJson.SpiritReactionsSha256)]

namespace Terrias;

// These constants are shared by runtime registration and metadata-only package verification.
internal static class RegisteredJson
{
    internal const string WitchArchivePath = "Resources/Archive/witches.json";
    internal const string WitchArchiveSha256 = "8ed0498338f2d7c55cb7fa92048e52be074867f7ebbb5101ee5eb84aa4e165a0";

    internal const string FamiliarGrowthPath = "Resources/Familiars/Growth.json";
    internal const string FamiliarGrowthSha256 = "d1b9eb9520a84286b3fb57f7c663b8a38976a12944e68d7538155afc30f19eaa";

    internal const string SpiritArtifactsPath = "Resources/Companions/spirit-artifacts.json";
    internal const string SpiritArtifactsSha256 = "a8621b8a5733a4a47ccfa8d987a821674479cffb3337bcb58c41d8cdaba082fe";

    internal const string ProjectionIntentsPath = "Resources/Companions/projection-intents.json";
    internal const string ProjectionIntentsSha256 = "fb5fce283081e88a82e14e1d6f7997e816bb55e113d8779cb3c334c19e40cce0";

    internal const string SpiritIntentsPath = "Resources/Companions/spirit-intents.json";
    internal const string SpiritIntentsSha256 = "ad9beb96ad20f610ef7711ee43414257bf8d25e541fc84e34e17102f01fc3f8b";

    internal const string SpiritTrainingPath = "Resources/Companions/spirit-training.json";
    internal const string SpiritTrainingSha256 = "6a6c0f6bc521bde93ca14cb4e942b155ce5e44246b03f0a77d56e52a618f6d9c";

    internal const string SpiritElementsPath = "Resources/Companions/spirit-elements.json";
    internal const string SpiritElementsSha256 = "0246e2d104aa2bbbcafd13dc19ca417d376bb544da3d0499f6f6efcf05d0972e";

    internal const string SpiritReactionsPath = "Resources/Companions/spirit-reactions.json";
    internal const string SpiritReactionsSha256 = "98107c23f2180e757a178ecf7d55a7cfc3ed84a44322caef8e4788d35532b215";
}
