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

    // Short list-facing reason for the same evidence order that leaves Mvp unavailable. Null means an Mvp is shown.
    internal static string? Missing(ContributionSummary summary)
    {
        if(!summary.Team.OutputDpt.HasValue)
            return summary.Team.StartedRounds==0?"尚无可确认的团队回合分母":"部分回合起点缺失";
        if(summary.Unattributed.Sequences.Count!=0)return "含未归属步骤";
        if(summary.Unverified.Sequences.Count!=0)return "有阵营、结算或原轮次待核对";
        if(summary.Gaps.Any(g=>g.AffectsRoundCount||g.Kind is RecordGapKind.Attribution or RecordGapKind.Storage))return "相关记录有缺口";
        return Mvp(summary)==null?"没有正生命伤害候选":null;
    }
}
