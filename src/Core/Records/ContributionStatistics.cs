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
        private sealed class Total
        {
            private long health,shield;
            private readonly List<long> rows=new List<long>();
            internal void Add(RecordFact f){health=checked(health+f.HealthLost);shield=checked(shield+f.ShieldAbsorbed);rows.Add(f.Sequence);}
            internal ContributionRow Snapshot(string id,int rounds,bool complete)=>
                new ContributionRow(id,health,shield,rounds,complete,Array.AsReadOnly(rows.ToArray()));
        }
        internal static RecordCoverage Coverage(RecordBook book,long head)
        {
            var gaps=new List<RecordGap>();long previous=0;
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
            var checkpoints=book.Checkpoints.Values.Where(c=>c.Sequence<=head).ToArray();
            foreach(var cp in checkpoints)foreach(var kind in cp.Gaps)
                gaps.Add(RecordBook.Gap(cp.Sequence,cp.Sequence,kind,"Unavailable in this perspective's checkpoint."));
            if(head>0)
            {
                // Several local samples (including an overlay) may share one fact. Only a battle
                // with no samples at all has a sequence-wide gap. Resolve actual sample validity,
                // obstruction and expiry on the presentation clock in ReplaySceneTrack.
                var unobserved=new HashSet<string>(battles.Keys,StringComparer.Ordinal);
                foreach(var row in book.Observations.Values)
                {
                    if(unobserved.Count==0)break;
                    if(row.Kind==RecordObservationKind.NativeScene&&row.Scene!=null&&row.Player==book.Header.Perspective&&
                        row.AdventureId==book.Header.Adventure&&!string.IsNullOrEmpty(row.BattleId)&&
                        battles.TryGetValue(row.BattleId,out var range)&&row.AfterSequence>=range.First&&row.AfterSequence<=range.Last)
                        unobserved.Remove(row.BattleId);
                }
                foreach(var id in unobserved)
                {
                    var range=battles[id];
                    gaps.Add(RecordBook.Gap(range.First,range.Last,RecordGapKind.Visual,"这场战斗没有本视角的原生画面记录。"));
                }
                gaps.Add(RecordBook.Gap(1,head,RecordGapKind.Audio,"原生 AudioManager 的实际播放线索可查，完整输出混音及其他播放源未采集。"));
                gaps.Add(RecordBook.Gap(1,head,RecordGapKind.Random,"有回执的 Core 随机流可查，未暴露的宿主随机输入不可重建。"));
                foreach(var cue in book.Observations.Values.Where(o=>o.AfterSequence<=head&&o.Media!=null&&!o.Media.Resolvable))
                    gaps.Add(RecordBook.Gap(Math.Max(1,cue.AfterSequence),Math.Max(1,cue.AfterSequence),RecordGapKind.Audio,cue.Media!.Reason));
            }
            foreach(var gap in gaps)gap.NextCheckpoint=checkpoints.Where(c=>c.Sequence>gap.ThroughSequence&&!c.Gaps.Contains(RecordGapKind.State)).Select(c=>(long?)c.Sequence).FirstOrDefault();
            return new RecordCoverage(Array.AsReadOnly(checkpoints.Select(c=>c.Sequence).ToArray()),Array.AsReadOnly(gaps.OrderBy(x=>x.FromSequence).ToArray()));
        }

        internal static ContributionSummary Query(RecordBook book,long head,ContributionRange range,ContributionGroup group)
        {
            if(range==null||range.FromSequence<1||range.ThroughSequence<range.FromSequence||!Enum.IsDefined(typeof(ContributionGroup),group))
                throw new ArgumentException("Invalid contribution range or grouping.");
            var all=book.Facts.Values.Select(e=>e.Fact).Where(f=>f.Sequence<=head&&
                (range.BattleId==null||range.BattleId==f.BattleId)).ToArray();
            bool InWindow(long seq)=>range.FromSequence<=seq&&seq<=range.ThroughSequence;
            var allRounds=all.Where(f=>f.Kind==RecordEventKind.RoundOpened&&f.RoundId!=null)
                .ToDictionary(f=>(f.BattleId,f.RoundId!),f=>f);
            var selectedRounds=allRounds.Values.Where(f=>InWindow(f.Sequence)&&(range.RoundId==null||f.RoundId==range.RoundId)).ToArray();
            var resolved=all.Where(f=>f.Kind==RecordEventKind.AttributionResolved&&f.AttributionSourceSequence.HasValue)
                .GroupBy(f=>f.AttributionSourceSequence!.Value).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
            var totals=new Dictionary<string,Total>(StringComparer.Ordinal);
            var team=new Total();var opening=new Total();var noOwner=new Total();var unknown=new Total();
            var coverage=Coverage(book,head);
            var scopeFacts=all.Where(f=>f.BattleId.Length>0).ToArray();
            var opened=scopeFacts.FirstOrDefault(f=>f.Kind==RecordEventKind.BattleOpened);
            var closed=scopeFacts.LastOrDefault(f=>f.Kind==RecordEventKind.BattleClosed);
            long first=range.BattleId==null||opened==null?range.FromSequence:Math.Max(range.FromSequence,opened.Sequence);
            long last=Math.Min(head,range.BattleId==null||closed==null?range.ThroughSequence:Math.Min(range.ThroughSequence,closed.Sequence));
            var gaps=coverage.Gaps.Where(g=>g.FromSequence<=last&&g.ThroughSequence>=first).ToList();
            bool denominatorKnown=!gaps.Any(g=>g.AffectsRoundCount);
            if(range.BattleId!=null&&range.RoundId!=null&&selectedRounds.Length==1)denominatorKnown=true;
            foreach(var f in all)
            {
                if(f.Effect!=CombatEffectKind.Damage||f.Before==null||f.HealthLost<0||f.ShieldAbsorbed<0)continue;
                var origin=resolved.TryGetValue(f.Sequence,out var amendment)?amendment:f;
                if(!InWindow(f.Sequence)||range.RoundId!=null&&origin.RoundId!=range.RoundId)continue;
                bool hasRound=origin.RoundId!=null&&allRounds.ContainsKey((origin.BattleId,origin.RoundId));
                if(f.Outcome!=CombatOutcome.Applied)
                {
                    if(f.Outcome==CombatOutcome.Uncertain)unknown.Add(f);
                    continue;
                }
                var target=origin.TargetEffectiveTeam??f.Before.Team;
                if(origin.ExecutorTeam==CombatTeam.Unknown||target==CombatTeam.Unknown){unknown.Add(f);continue;}
                if(origin.ExecutorTeam!=CombatTeam.Players||target!=CombatTeam.Enemies||f.ExecutorId==f.Before.Id)continue;
                if(!hasRound)
                {
                    if(origin.Opening)opening.Add(f);
                    else{unknown.Add(f);denominatorKnown=false;gaps.Add(RecordBook.Gap(f.Sequence,f.Sequence,RecordGapKind.RoundStart,"The original team round was not observed.",true));}
                    continue;
                }
                if(!InWindow(allRounds[(origin.BattleId,origin.RoundId!)].Sequence))
                {
                    denominatorKnown=false;
                    if(!gaps.Any(g=>g.FromSequence==f.Sequence&&g.Kind==RecordGapKind.RoundStart))
                        gaps.Add(RecordBook.Gap(f.Sequence,f.Sequence,RecordGapKind.RoundStart,"所选部分回合包含实扣，原团队回合起点在此序号范围外。",true));
                }
                team.Add(f);
                if(string.IsNullOrEmpty(origin.OwnerId))noOwner.Add(f);
                string key=Group(group==ContributionGroup.DamageType?f:origin,group);
                if(!totals.TryGetValue(key,out var row))totals.Add(key,row=new Total());
                row.Add(f);
            }
            int count=selectedRounds.Length;
            if(group==ContributionGroup.Round||group==ContributionGroup.Battle)
                foreach(var r in selectedRounds){string id=Group(r,group);if(!totals.ContainsKey(id))totals.Add(id,new Total());}
            if(group==ContributionGroup.Battle&&range.RoundId==null)
                foreach(var r in all.Where(f=>f.Kind==RecordEventKind.BattleOpened&&InWindow(f.Sequence)))
                    if(!totals.ContainsKey(r.BattleId))totals.Add(r.BattleId,new Total());
            if(group==ContributionGroup.Player)
                foreach(string player in selectedRounds.SelectMany(r=>r.Party).Distinct(StringComparer.Ordinal))
                    if(!totals.ContainsKey(player))totals.Add(player,new Total());
            int Denominator(string id)=>group==ContributionGroup.Round?selectedRounds.Count(f=>Group(f,group)==id):
                group==ContributionGroup.Battle?selectedRounds.Count(f=>f.BattleId==id):count;
            var rows=totals.Select(pair=>pair.Value.Snapshot(pair.Key,Denominator(pair.Key),denominatorKnown))
                .OrderByDescending(row=>row.HealthLost+row.ShieldAbsorbed).ThenBy(row=>row.Id,StringComparer.Ordinal).ToArray();
            return new ContributionSummary(team.Snapshot("Team",count,denominatorKnown),opening.Snapshot("Opening",0,false),
                noOwner.Snapshot("Unattributed",count,denominatorKnown),unknown.Snapshot("Unverified",0,false),Array.AsReadOnly(rows),Array.AsReadOnly(gaps.ToArray()));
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
