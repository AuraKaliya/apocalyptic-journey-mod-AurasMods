using System.Collections.Generic;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    public sealed class CompanionOrigin
    {
        public string? IndividualId { get; }
        public string? PlayId { get; }
        public string? EffectStep { get; }
        public CompanionOrigin(string? individualId=null,string? playId=null,string? effectStep=null)
        { IndividualId=individualId;PlayId=playId;EffectStep=effectStep; }
    }

    public sealed class CompanionProjection
    {
        public CombatUnitRef Unit { get; }
        public string Definition { get; }
        public OwnerRef? Owner { get; }
        public OwnerRef? Controller { get; }
        public CompanionOrigin? Origin { get; }
        public OperationId? CreatedBy { get; }
        internal CompanionProjection(CombatUnitRef unit,string definition,OwnerRef? owner,OwnerRef? controller,CompanionOrigin? origin,OperationId? operation)
        { Unit=unit;Definition=definition;Owner=owner;Controller=controller;Origin=origin;CreatedBy=operation; }
    }

    public interface ICompanionProjectionApi
    {
        Result<IReadOnlyList<CompanionProjection>> GetUnits(ScopeRef battle);
        Result<CompanionProjection> GetUnit(CombatUnitRef unit);
        Result<StepId> ProjectUnit(IStagingContext transaction,OwnerRef player,string definition,CompanionOrigin origin);
        Result<CompanionProjection> GetProjectionResult(ScopeRef battle,OperationId operation);
    }
}
