namespace Aura.Core.Hosting;

// These identify one inspected Windows player. Unknown assemblies keep their actual
// identity. A matching Steam label alone never grants access to replay resources.
internal static class ReviewedHost
{
    internal const string SteamBuild="27493125";
    internal const string WitchModule="c4b462703c954ed484a286ddda685893";
    internal const string CatalogSha256="706CD446D7688EFEEA7A62D5178304FB7B4B4C484CBB676F805E583411A2B665";
    internal static readonly string LoadedModule=typeof(FightManager).Module.ModuleVersionId.ToString("N");
    internal static readonly string RecordBuild=LoadedModule==WitchModule?SteamBuild:LoadedModule;
    internal static readonly string ResourceBuild=(typeof(FightManager).Assembly.GetName().Version?.ToString()??"unknown")+"+"+LoadedModule;
}
