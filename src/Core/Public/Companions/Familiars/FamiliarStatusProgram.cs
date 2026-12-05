using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

public enum FamiliarStatusProgram { OriginalBlessingAddsOwnerStatus, OriginalBlessingAddsEnemyBundle, OwnerRoundCountsEnemyDebuffs }

public sealed class FamiliarStatusProgramRule
{
    public string Plan { get; }
    public string EffectKind { get; }
    public string Version { get; }
    public FamiliarStatusProgram Program { get; }
    public string OriginalBlessing { get; }
    public IReadOnlyList<string> ExcludedStatuses { get; }
    public FamiliarStatusProgramRule(string plan,string effectKind,string version,FamiliarStatusProgram program,string originalBlessing="",
        IEnumerable<string>? excludedStatuses=null)
    {
        Plan=plan;EffectKind=effectKind;Version=version;Program=program;OriginalBlessing=originalBlessing;
        ExcludedStatuses=Array.AsReadOnly((excludedStatuses??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(s=>s,StringComparer.Ordinal).ToArray());
    }
}

public interface IFamiliarStatusProgramApi
{
    Result<Revision> RegisterStatusProgram(FamiliarStatusProgramRule rule,Revision? expected=null);
    Result<Unit> WithdrawStatusProgram(string plan,string effectKind,Revision expected);
}
