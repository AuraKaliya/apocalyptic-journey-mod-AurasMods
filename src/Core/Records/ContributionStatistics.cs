using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Records;

namespace Aura.Core.Records
{
    internal static class ContributionStatistics
    {
        internal const string BasicReason = "本场采用基础记录，仅提供战况摘要。";
        internal const string DetailedReason = "本场采用详细记录，未采集战场画面与声音。";
        internal const string RetentionReason = "本场的完整回放已按保留策略移除，仅保留详细记录。";
        internal const string NoSceneReason = "这场战斗没有本视角的战场表现记录。";
        private sealed class Total
        {
            private long health,shield;
            private long? highestHit;
            private readonly List<long> rows=new List<long>();
            internal void Add(RecordFact f)
            {
                health=checked(health+f.HealthLost);shield=checked(shield+f.ShieldAbsorbed);
                highestHit=Math.Max(highestHit??0,(long)f.HealthLost+f.ShieldAbsorbed);
                rows.Add(f.Sequence);
            }
            internal ContributionRow Snapshot(string id,int rounds,bool complete)=>
                new ContributionRow(id,health,shield,rounds,complete,Array.AsReadOnly(rows.ToArray()),highestHit);
        }
        internal static RecordCoverage Coverage(RecordBook book,long head)
        {
            var gaps=new List<RecordGap>();long previous=book.FirstSequence-1;
            var battles=new Dictionary<string,(long First,long Last)>(StringComparer.Ordinal);
            var assigned=new HashSet<long>(book.Facts.Values.Select(x=>x.Fact).Where(f=>f.Sequence<=head&&f.Kind==RecordEventKind.AttributionResolved&&f.AttributionSourceSequence.HasValue)
                .Select(f=>f.AttributionSourceSequence!.Value));
            foreach(var f in book.Facts.Values.Select(x=>x.Fact).Where(x=>x.Sequence<=head))
            {
                if(!string.IsNullOrEmpty(f.BattleId))
                    battles[f.BattleId]=(battles.TryGetValue(f.BattleId,out var span)?span.First:f.Sequence,f.Sequence);
                if(f.Sequence>previous+1)gaps.Add(RecordBook.Gap(previous+1,f.Sequence-1,RecordGapKind.State,"This perspective has no authoritative events for the interval.",true));
                if(f.Gap.HasValue&&(f.Gap!=RecordGapKind.Attribution||!assigned.Contains(f.Sequence)))gaps.Add(RecordBook.Gap(f.Sequence,f.Sequence,f.Gap.Value,f.Detail,
                    f.Gap==RecordGapKind.RoundStart||f.Gap==RecordGapKind.Storage||f.Kind==RecordEventKind.AdventureResumed&&f.Gap==RecordGapKind.State));
                previous=f.Sequence;
            }
            if(previous<head)gaps.Add(RecordBook.Gap(previous+1,head,RecordGapKind.State,"The end of this authority stream is missing.",true));
            foreach(var g in book.Corrupt.Where(g=>g.FromSequence<=head))gaps.Add(RecordBook.Gap(g.FromSequence,g.ThroughSequence,g.Kind,g.Reason,g.AffectsRoundCount));
            var checkpoints=book.Checkpoints.Values.Where(c=>c.Sequence<=head).Select(book.WithDecision).ToArray();
            foreach(var cp in checkpoints)foreach(var kind in cp.Gaps)
                gaps.Add(RecordBook.Gap(cp.Sequence,cp.Sequence,kind,"Unavailable in this perspective's checkpoint."));
            if(head>0)
            {
                // Only a battle with no local presentation state has a sequence-wide visual gap.
                var unobserved=new HashSet<string>(battles.Keys,StringComparer.Ordinal);
                var basic=new HashSet<string>(StringComparer.Ordinal);
                var detailed=new HashSet<string>(StringComparer.Ordinal);
                var complete=new HashSet<string>(StringComparer.Ordinal);
                var trimmed=new HashSet<string>(StringComparer.Ordinal);
                foreach(var row in book.Observations.Values)
                {
                    if(row.AfterSequence>head)continue;
                    if(row.Kind==RecordObservationKind.RecordingPolicy)
                    {
                        if(row.Source=="Basic")basic.Add(row.BattleId);
                        else if(row.Source=="Detailed")detailed.Add(row.BattleId);
                        else if(row.Source=="Complete")complete.Add(row.BattleId);
                    }
                    else if(row.Kind==RecordObservationKind.Retention&&!string.IsNullOrEmpty(row.BattleId))trimmed.Add(row.BattleId);
                    else if(row.Kind==RecordObservationKind.RecordingGap)
                    {
                        long at=Math.Max(1,row.AfterSequence);
                        string reason=string.IsNullOrWhiteSpace(row.Detail)?"记录已关闭，关闭期间未采集。":row.Detail;
                        if(!gaps.Any(g=>g.Kind==RecordGapKind.Recording&&g.FromSequence==at&&g.Reason==reason))
                            gaps.Add(RecordBook.Gap(at,at,RecordGapKind.Recording,reason,false));
                    }
                    if(row.Kind==RecordObservationKind.BattlePresentation&&book.Performances.TryGetValue(row.Id,out var pose)&&
                        pose.State!=null&&row.Player==book.Header.Perspective&&
                        row.AdventureId==book.Header.Adventure&&!string.IsNullOrEmpty(row.BattleId)&&
                        battles.TryGetValue(row.BattleId,out var range)&&row.AfterSequence>=range.First&&row.AfterSequence<=range.Last)
                        unobserved.Remove(row.BattleId);
                }
                foreach(var id in unobserved)
                {
                    var range=battles[id];
                    gaps.Add(RecordBook.Gap(range.First,range.Last,RecordGapKind.Visual,
                        trimmed.Contains(id)?RetentionReason:
                        basic.Contains(id)?BasicReason:
                        detailed.Contains(id)?DetailedReason:NoSceneReason));
                }
                gaps.Add(RecordBook.Gap(book.FirstSequence,head,RecordGapKind.Audio,complete.Count==0
                    ?"本记录未采集声音；完整记录才包含音轨。"
                    :"原生 AudioManager 的实际播放线索可查，完整输出混音及其他播放源未采集。"));
                gaps.Add(RecordBook.Gap(book.FirstSequence,head,RecordGapKind.Random,"有回执的 Core 随机流可查，未暴露的宿主随机输入不可重建。"));
                foreach(var cue in book.Observations.Values.Where(o=>o.AfterSequence<=head&&o.Media!=null&&!o.Media.Resolvable))
                    gaps.Add(RecordBook.Gap(Math.Max(1,cue.AfterSequence),Math.Max(1,cue.AfterSequence),RecordGapKind.Audio,cue.Media!.Reason));
            }
            foreach(var gap in gaps)gap.NextCheckpoint=checkpoints.Where(c=>c.Sequence>gap.ThroughSequence&&!c.Gaps.Contains(RecordGapKind.State)).Select(c=>(long?)c.Sequence).FirstOrDefault();
            return new RecordCoverage(Array.AsReadOnly(checkpoints.Select(c=>c.Sequence).ToArray()),Array.AsReadOnly(gaps.OrderBy(x=>x.FromSequence).ToArray()));
        }

        internal static ContributionSummary Query(RecordBook book,long head,ContributionRange range,ContributionGroup group,bool compact=false)
        {
            if(range==null||range.FromSequence<1||range.ThroughSequence<range.FromSequence||!Enum.IsDefined(typeof(ContributionGroup),group)||
                range.Team is not (CombatTeam.Players or CombatTeam.Enemies))
                throw new ArgumentException("Invalid contribution range or grouping.");
            var counter=book.Contributions.Get(book,head,range,group);
            var coverage=compact&&book.Head==head&&book.Facts.Count==head-(book.FirstSequence-1)&&book.Corrupt.Count==0
                ?book.Contributions.StatisticsCoverage:Coverage(book,head);
            return counter.Snapshot(coverage,head);
        }

        // Only requested groupings are kept hot. A late page or attribution correction invalidates the
        // cached sums. The next read folds the original facts once, including all known corrections.
        internal sealed class Index
        {
            private readonly Dictionary<(string? Battle,CombatTeam Team,ContributionGroup Group,long First,string? Round),Rollup> hot=new();
            private readonly List<RecordGap> statisticalGaps=new();
            internal RecordCoverage StatisticsCoverage=>new RecordCoverage(Array.Empty<long>(),statisticalGaps);
            private long through;
            internal void Added(RecordFact fact)
            {
                if(fact.Gap is RecordGapKind.RoundStart or RecordGapKind.Storage||
                    fact.Kind==RecordEventKind.AdventureResumed&&fact.Gap==RecordGapKind.State)
                    statisticalGaps.Add(RecordBook.Gap(fact.Sequence,fact.Sequence,fact.Gap.Value,fact.Detail,true));
                if(fact.Sequence<=through||fact.Kind==RecordEventKind.AttributionResolved)
                    hot.Clear();
                else foreach(var item in hot.Values)item.Append(fact);
                through=Math.Max(through,fact.Sequence);
            }
            internal Rollup Get(RecordBook book,long head,ContributionRange range,ContributionGroup group)
            {
                var key=(range.BattleId,range.Team,group,range.FromSequence,range.RoundId);
                bool live=head==book.Head&&range.ThroughSequence==long.MaxValue;
                if(live&&hot.TryGetValue(key,out var cached))return cached;
                var value=new Rollup(range,group);
                var rows=book.Facts.Values.Select(e=>e.Fact).Where(f=>f.Sequence<=head&&
                    (range.BattleId==null||range.BattleId==f.BattleId)).ToArray();
                var resolved=rows.Where(f=>f.Kind==RecordEventKind.AttributionResolved&&f.AttributionSourceSequence.HasValue)
                    .GroupBy(f=>f.AttributionSourceSequence!.Value).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
                foreach(var row in rows)value.ObserveRound(row);
                foreach(var row in rows)value.Add(row,resolved.TryGetValue(row.Sequence,out var origin)?origin:row);
                if(live)
                {
                    if(hot.Count>=12)hot.Clear();
                    hot.Add(key,value);
                }
                return value;
            }
        }

        internal sealed class Rollup
        {
            private readonly ContributionRange range;
            private readonly ContributionGroup group;
            private readonly List<RecordFact> starts=new();
            private readonly Dictionary<(string,string),RecordFact> allRounds=new();
            private readonly Dictionary<string,Total> totals=new(StringComparer.Ordinal);
            private readonly Total team=new(),opening=new(),noOwner=new(),unknown=new();
            private readonly List<RecordGap> gaps=new();
            private RecordFact? closed;
            internal Rollup(ContributionRange range,ContributionGroup group){this.range=range;this.group=group;}
            private bool InWindow(long seq)=>range.FromSequence<=seq&&seq<=range.ThroughSequence;
            internal void ObserveRound(RecordFact f)
            {
                if(group==ContributionGroup.Battle&&range.RoundId==null&&f.BattleId.Length>0&&InWindow(f.Sequence)&&!totals.ContainsKey(f.BattleId))
                    totals.Add(f.BattleId,new Total());
                if(f.Kind==RecordEventKind.RoundOpened&&f.RoundId!=null)allRounds[(f.BattleId,f.RoundId)]=f;
                if(f.Kind==RecordEventKind.BattleOpened)starts.Add(f);
                if(f.Kind==RecordEventKind.BattleClosed)closed=f;
            }
            internal void Append(RecordFact f)
            {
                if(range.BattleId!=null&&f.BattleId!=range.BattleId)return;
                ObserveRound(f);Add(f,f);
            }
            internal void Add(RecordFact f,RecordFact origin)
            {
                if(f.Effect!=CombatEffectKind.Damage||f.Before==null||f.HealthLost<0||f.ShieldAbsorbed<0)return;
                if(!InWindow(f.Sequence)||range.RoundId!=null&&origin.RoundId!=range.RoundId)return;
                bool hasRound=origin.RoundId!=null&&allRounds.ContainsKey((origin.BattleId,origin.RoundId));
                if(f.Outcome!=CombatOutcome.Applied)
                {
                    if(f.Outcome==CombatOutcome.Uncertain)unknown.Add(f);
                    return;
                }
                var target=origin.TargetEffectiveTeam??f.Before.Team;
                if(origin.ExecutorTeam==CombatTeam.Unknown||target==CombatTeam.Unknown){unknown.Add(f);return;}
                if(range.Team==CombatTeam.Players)
                {
                    if(origin.ExecutorTeam!=CombatTeam.Players||target!=CombatTeam.Enemies||f.ExecutorId==f.Before.Id)return;
                }
                else if(origin.ExecutorTeam!=CombatTeam.Enemies||target!=CombatTeam.Players)return;
                if(!hasRound)
                {
                    if(origin.Opening)opening.Add(f);
                    else{unknown.Add(f);gaps.Add(RecordBook.Gap(f.Sequence,f.Sequence,RecordGapKind.RoundStart,"The original team round was not observed.",true));}
                    return;
                }
                if(!InWindow(allRounds[(origin.BattleId,origin.RoundId!)].Sequence))
                {


                        gaps.Add(RecordBook.Gap(f.Sequence,f.Sequence,RecordGapKind.RoundStart,"所选部分回合包含实扣，原团队回合起点在此序号范围外。",true));
                }
                team.Add(f);
                if(string.IsNullOrEmpty(origin.OwnerId))noOwner.Add(f);
                string key=Group(group==ContributionGroup.DamageType?f:origin,group);
                if(!totals.TryGetValue(key,out var row))totals.Add(key,row=new Total());
                row.Add(f);
            }
            internal ContributionSummary Snapshot(RecordCoverage coverage,long head)
            {
                var opened=starts.FirstOrDefault();
                long first=range.BattleId==null||opened==null?range.FromSequence:Math.Max(range.FromSequence,opened.Sequence);
                long last=Math.Min(head,range.BattleId==null||closed==null?range.ThroughSequence:Math.Min(range.ThroughSequence,closed.Sequence));
                var gaps=coverage.Gaps.Where(g=>g.FromSequence<=last&&g.ThroughSequence>=first).ToList();
                var selectedRounds=allRounds.Values.Where(f=>InWindow(f.Sequence)&&(range.RoundId==null||f.RoundId==range.RoundId)).ToArray();
                bool denominatorKnown=!gaps.Any(g=>g.AffectsRoundCount)||(range.BattleId!=null&&range.RoundId!=null&&selectedRounds.Length==1);
                foreach(var gap in this.gaps)
                {
                    denominatorKnown=false;
                    if(!gaps.Any(g=>g.FromSequence==gap.FromSequence&&g.Kind==gap.Kind))gaps.Add(gap);
                }
                int count=selectedRounds.Length;
                if(group==ContributionGroup.Round||group==ContributionGroup.Battle)
                    foreach(var r in selectedRounds){string id=Group(r,group);if(!totals.ContainsKey(id))totals.Add(id,new Total());}
                if(group==ContributionGroup.Player)
                    foreach(string player in selectedRounds.SelectMany(r=>r.Party).Distinct(StringComparer.Ordinal))
                        if(!totals.ContainsKey(player))totals.Add(player,new Total());
                int Denominator(string id)=>group==ContributionGroup.Round?selectedRounds.Count(f=>Group(f,group)==id):
                    group==ContributionGroup.Battle?selectedRounds.Count(f=>f.BattleId==id):count;
                var rows=group==ContributionGroup.Round
                    ?allRounds.Values.OrderBy(r=>r.Sequence).Select(r=>Group(r,group)).Where(totals.ContainsKey).Distinct(StringComparer.Ordinal)
                        .Select(id=>totals[id].Snapshot(id,Denominator(id),denominatorKnown)).ToArray()
                    :totals.Select(pair=>pair.Value.Snapshot(pair.Key,Denominator(pair.Key),denominatorKnown))
                        .OrderByDescending(row=>row.HealthLost+row.ShieldAbsorbed).ThenBy(row=>row.Id,StringComparer.Ordinal).ToArray();
                return new ContributionSummary(team.Snapshot("Team",count,denominatorKnown),opening.Snapshot("Opening",0,false),
                    noOwner.Snapshot("Unattributed",count,denominatorKnown),unknown.Snapshot("Unverified",0,false),Array.AsReadOnly(rows),Array.AsReadOnly(gaps.ToArray()));
            }
        }
        private static string Group(RecordFact fact,ContributionGroup by)
        {
            switch(by)
            {
                case ContributionGroup.Player:return fact.OwnerId??"Unattributed";
                case ContributionGroup.Executor:return fact.ExecutorId+"/"+fact.ExecutorGeneration?.ToString(CultureInfo.InvariantCulture);
                case ContributionGroup.Source:return fact.Source.Length==0?"Unattributed":fact.Source;
                case ContributionGroup.DamageType:return fact.ActualType;
                case ContributionGroup.Battle:return fact.BattleId;
                default:return fact.BattleId+"/"+fact.RoundId;
            }
        }
    }
}
