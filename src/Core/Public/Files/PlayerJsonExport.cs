using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.State;

/// <summary>Optional player export facet of the system-file service, paired with IPlayerJsonFiles.</summary>
public interface IPlayerJsonExport
{
    /// <summary>
    /// Save one portable UTF-8 object up to 2 MiB under Exports/Json for this provider and player.
    /// The display name is a label, never a path. No existing file is replaced. Returns the file name.
    /// </summary>
    Result<string> ExportJson(ScopeRef scope,string displayName,string json);
}
