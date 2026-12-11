using System;
using System.Linq;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal static class DamageHistoryScore
{
    // The original out-of-run evaluator ranks positive health damage. Player ID is the stable display fallback in these records.
    internal static string? Mvp(ContributionSummary summary)
    {
        if(!summary.Team.OutputDpt.HasValue||summary.Unattributed.Sequences.Count!=0||summary.Unverified.Sequences.Count!=0||
            summary.Gaps.Any(g=>g.AffectsRoundCount||g.Kind is RecordGapKind.Attribution or RecordGapKind.Storage))return null;
        return summary.Rows.Where(row=>row.Id!="Unattributed"&&row.HealthLost>0)
            .OrderByDescending(row=>row.HealthLost).ThenBy(row=>row.Id,StringComparer.OrdinalIgnoreCase)
            .ThenBy(row=>row.Id,StringComparer.Ordinal).Select(row=>row.Id).FirstOrDefault();
    }
}
