using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal static class DamageHistoryScore
{
    // The original out-of-run evaluator ranks positive health damage. Player IDs are only used as a stable tie-breaker.
    internal static string? Mvp(ContributionSummary summary)
    {
        if(!summary.Team.OutputDpt.HasValue||summary.Unattributed.Sequences.Count!=0||summary.Unverified.Sequences.Count!=0||
            summary.Gaps.Any(g=>g.AffectsRoundCount||g.Kind is RecordGapKind.Attribution or RecordGapKind.Storage))return null;
        return summary.Rows.Where(row=>row.Id!="Unattributed"&&row.HealthLost>0)
            .OrderByDescending(row=>row.HealthLost).ThenBy(row=>row.Id,StringComparer.OrdinalIgnoreCase)
            .ThenBy(row=>row.Id,StringComparer.Ordinal).Select(row=>row.Id).FirstOrDefault();
    }

    // Correlate a player's settlements with the source grouping. Other players may use the same card.
    internal static IEnumerable<(string Source,long Amount)> SourceTotals(ContributionRow member,
        IReadOnlyList<ContributionRow> sources,IReadOnlyList<RecordedHit> hits)
    {
        var owned=new HashSet<long>(member.Sequences);
        var values=hits.Where(h=>owned.Contains(h.Sequence))
            .ToDictionary(h=>h.Sequence,h=>(long)h.HealthLost+h.ShieldAbsorbed);
        foreach(var source in sources)
        {
            long part=source.Sequences.Where(values.ContainsKey).Sum(seq=>values[seq]);
            if(part>0)yield return (source.Id,part);
        }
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
