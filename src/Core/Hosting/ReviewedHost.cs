namespace Aura.Core.Hosting;

// These identify one inspected Windows player. Unknown assemblies keep their actual
// identity. A matching Steam label alone never grants access to replay resources.
internal static class ReviewedHost
{
    internal const string SteamBuild="27595138";
    internal const string WitchModule="c8bdf28f10c147b19d521d3b789986db";
    internal const string CatalogSha256="67EFB87C92EF304CE007B33DDFF3713DBE34DE643C97D26184234C1E4654A971";
    internal static readonly string LoadedModule=typeof(FightManager).Module.ModuleVersionId.ToString("N");
    internal static readonly string RecordBuild=LoadedModule==WitchModule?SteamBuild:LoadedModule;
    internal static readonly string ResourceBuild=(typeof(FightManager).Assembly.GetName().Version?.ToString()??"unknown")+"+"+LoadedModule;
}
