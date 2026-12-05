using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>The original committed card must match the selected effect's value. Its amount and origin parameter are sealed with the adventure.</summary>
public interface IFamiliarPaidOriginApi
{
    Result<Revision> RegisterPaidOrigin(string plan, string effectKind, string version, Revision? expected = null);
    Result<Unit> WithdrawPaidOrigin(string plan, string effectKind, Revision expected);
}
