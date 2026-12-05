using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;

namespace Aura.Core.Replay
{
    internal sealed class ReplayTimeline
    {
        internal readonly PlaybackSession Session;
        internal readonly RecordInfo Record;
        private readonly RecordFact[] facts;
        private readonly Dictionary<long, int> indices;
        private readonly Dictionary<long, RecordCheckpoint> checkpoints;
        private readonly int[] bases;
        private readonly string?[] rounds;
        private readonly Func<long,IReadOnlyList<RecordedUnit>>? historicalUnits;

        internal ReplayTimeline(RecordInfo record,RecordFact[] facts,Dictionary<long,RecordCheckpoint> checkpoints,RecordCoverage coverage,
            Func<long,IReadOnlyList<RecordedUnit>>? historicalUnits=null)
        {
            this.historicalUnits=historicalUnits;
            Record = record; this.facts = facts; this.checkpoints = checkpoints;
            indices = new Dictionary<long, int>(); bases = new int[facts.Length]; rounds = new string?[facts.Length];
            var segments = new List<ReplaySegment>();
            var gaps = new List<RecordGap>(coverage.Gaps);
            var blocked = coverage.Gaps.Where(g => g.Kind == RecordGapKind.State || g.Kind == RecordGapKind.Storage).OrderBy(g => g.FromSequence).ToArray();
            int first = -1, anchor = -1, nextGap = 0;
            long blockedThrough = -1;
            var units = new Dictionary<string, RecordedUnit>(StringComparer.Ordinal);
            string? round = null;
            void Finish(int end)
            {
                if (first >= 0)
                    segments.Add(new ReplaySegment(facts[first].BattleId, facts[first].Sequence, facts[end].Sequence,
                        facts[first].PresentationMilliseconds, facts[end].PresentationMilliseconds));
                first = -1; anchor = -1; units.Clear();
            }
            for (int i = 0; i < facts.Length; i++)
            {
                var f = facts[i];
                indices.Add(f.Sequence, i);
                bool nextBattle = i == 0 || f.BattleId != facts[i - 1].BattleId;
                bool discontinuity = nextBattle || i > 0 && (facts[i - 1].Sequence + 1 != f.Sequence ||
                    f.PresentationMilliseconds < facts[i - 1].PresentationMilliseconds);
                if (discontinuity) { Finish(i - 1); round = null; }
                if (f.Kind == RecordEventKind.RoundOpened) round = f.RoundId;
                rounds[i] = round;
                while (nextGap < blocked.Length && blocked[nextGap].FromSequence <= f.Sequence)
                    blockedThrough = Math.Max(blockedThrough, blocked[nextGap++].ThroughSequence);
                bool gap = f.Sequence <= blockedThrough;
                bool verified = checkpoints.TryGetValue(f.Sequence, out var cp) && cp.BattleId == f.BattleId &&
                    !cp.Gaps.Contains(RecordGapKind.State) && !cp.Gaps.Contains(RecordGapKind.Storage) && cp.Units.Select(u => u.Id).Distinct().Count() == cp.Units.Count;
                if (gap || f.BattleId.Length == 0) Finish(i - 1);
                if (verified && f.BattleId.Length > 0)
                {
                    units = cp!.Units.ToDictionary(u => u.Id, StringComparer.Ordinal);
                    anchor = i;
                    if (first < 0) first = i;
                }
                else if (first >= 0 && !Apply(units, f))
                {
                    Finish(i - 1);
                    gaps.Add(new RecordGap { FromSequence = f.Sequence, ThroughSequence = f.Sequence, Kind = RecordGapKind.State,
                        Reason = "结算前态、单位代次或状态变动无法与上一个已知时点对账。" });
                }
                bases[i] = anchor;
                if (f.Kind == RecordEventKind.BattleClosed) Finish(i);
            }
            Finish(facts.Length - 1);
            for (int i = 0; i < facts.Length; i++)
            {
                if (bases[i] >= 0 || facts[i].BattleId.Length == 0) continue;
                int begin = i;
                while (i + 1 < facts.Length && bases[i + 1] < 0 && facts[i + 1].BattleId == facts[begin].BattleId) i++;
                if (!gaps.Any(g => g.Kind == RecordGapKind.State && g.FromSequence == facts[begin].Sequence && g.ThroughSequence == facts[i].Sequence))
                    gaps.Add(new RecordGap { FromSequence = facts[begin].Sequence, ThroughSequence = facts[i].Sequence,
                        Kind = RecordGapKind.State, Reason = "这段战斗没有可连续核对的公开单位状态。" });
            }
            foreach (var g in gaps.Where(g => g.Kind == RecordGapKind.State && !g.NextCheckpoint.HasValue))
                g.NextCheckpoint = segments.Where(s => s.FirstSequence > g.ThroughSequence).Select(s => (long?)s.FirstSequence).FirstOrDefault();
            Session = new PlaybackSession(record.Id, record.Perspective, segments, gaps.OrderBy(g => g.FromSequence).ToArray());
        }

        internal static Result<ReplayTimeline> Open(IRecordApi records, RecordInfo record)
        {
            var coverage = records.GetCoverage(record.Id);
            if (!coverage.IsSuccess) return Result<ReplayTimeline>.Failure(coverage.Error);
            var all = new List<RecordFact>(); long cursor = 0;
            while (cursor < record.LastSequence)
            {
                var page = records.QueryRecords(record.Id, cursor, 512);
                if (!page.IsSuccess) return Result<ReplayTimeline>.Failure(page.Error);
                if (page.Value.Count == 0) break;
                foreach (var f in page.Value)
                {
                    if (f.Sequence > record.LastSequence) break;
                    if (f.Sequence <= cursor) return Result<ReplayTimeline>.Failure(CoreErrorCode.NeedsReconciliation, "记录的逻辑序号未递增。");
                    all.Add(f); cursor = f.Sequence;
                }
                if (page.Value.Count < 512 || page.Value[page.Value.Count - 1].Sequence > record.LastSequence) break;
            }
            var points = new Dictionary<long, RecordCheckpoint>();
            foreach (long sequence in coverage.Value.Checkpoints.Where(n => n <= record.LastSequence))
            {
                var cp = records.GetCheckpoint(record.Id, sequence);
                if (cp.IsSuccess && cp.Value.Sequence == sequence) points[sequence] = cp.Value;
            }
            return Result<ReplayTimeline>.Success(new ReplayTimeline(record, all.ToArray(), points, coverage.Value));
        }

        private static bool SameState(RecordedUnit a, RecordedUnit b) => a.Id == b.Id && a.Generation == b.Generation &&
            a.Health == b.Health && a.MaximumHealth == b.MaximumHealth && a.Shield == b.Shield &&
            a.Name == b.Name && a.Team == b.Team && a.Dead == b.Dead && a.Buffs.Count == b.Buffs.Count &&
            a.Buffs.OrderBy(s=>s.Id,StringComparer.Ordinal).Select(s=>(s.Id,s.Level)).SequenceEqual(
                b.Buffs.OrderBy(s=>s.Id,StringComparer.Ordinal).Select(s=>(s.Id,s.Level)));

        private static bool Apply(Dictionary<string, RecordedUnit> units, RecordFact f)
        {
            if (f.Kind != RecordEventKind.EffectSettled && f.Kind != RecordEventKind.UnitRetired) return true;
            var before = f.Before; var after = f.After;
            if (f.Outcome == CombatOutcome.Uncertain || (f.Evidence & CombatEvidence.NativeUnit) == 0 ||
                before == null || after == null || before.Id != after.Id || before.Generation != after.Generation ||
                !units.TryGetValue(before.Id, out var current) || !SameState(current, before) && !SameState(current, after)) return false;
            if (f.Effect == CombatEffectKind.AddBuff || f.Effect == CombatEffectKind.RemoveBuff)
            {
                if (string.IsNullOrEmpty(f.BuffId) || (f.Evidence & CombatEvidence.NativeBuffLevel) == 0) return false;
                if ((before.Buffs.FirstOrDefault(b=>b.Id==f.BuffId)?.Level??0)!=f.BuffBefore ||
                    (after.Buffs.FirstOrDefault(b=>b.Id==f.BuffId)?.Level??0)!=f.BuffAfter) return false;
            }
            units[after.Id] = after;
            if (f.Kind == RecordEventKind.UnitRetired && f.FinalDefeat == true) units.Remove(after.Id);
            return true;
        }

        internal ReplaySegment? Segment(long sequence) =>
            Session.Segments.FirstOrDefault(s => s.FirstSequence <= sequence && sequence <= s.LastSequence);
        internal Result<ReplayAnalysisPoint> Analysis(long sequence,IReadOnlyList<RecordObservation> observations)
        {
            var span=Segment(sequence);
            if(span==null)return Result<ReplayAnalysisPoint>.Failure(CoreErrorCode.SourceUnavailable,"这一步缺少可还原状态。");
            var cp=checkpoints.Values.Where(p=>p.Sequence>=span.FirstSequence&&p.Sequence<=sequence&&p.BattleId==span.BattleId&&p.Simulation!=null)
                .OrderByDescending(p=>p.Sequence).FirstOrDefault();
            if(cp==null)return Result<ReplayAnalysisPoint>.Failure(CoreErrorCode.SourceUnavailable,"本次打开的区间没有获准的历史手牌与规则检查点。");
            long end=checkpoints.Keys.Where(n=>n>cp.Sequence&&n<=span.LastSequence).DefaultIfEmpty(span.LastSequence).Min();
            var random=new List<ReplayRandomEvidence>();
            for(int i=indices[cp.Sequence];i<=indices[end];i++)
                if(facts[i].Draw is RecordedDraw draw)random.Add(new ReplayRandomEvidence(facts[i].Sequence,facts[i].OperationId,false,draw));
            foreach(var o in observations.Where(o=>o.Player==Session.Perspective&&o.BattleId==span.BattleId&&o.AfterSequence>=cp.Sequence&&o.AfterSequence<=end&&o.Draw!=null))
                random.Add(new ReplayRandomEvidence(o.AfterSequence,o.OperationId,true,o.Draw!));
            return Result<ReplayAnalysisPoint>.Success(new ReplayAnalysisPoint(cp,random.OrderBy(x=>x.Sequence).ToArray(),OriginalPlay(cp,end,observations)));
        }
        private ReplayRecordedPlay? OriginalPlay(RecordCheckpoint start,long end,IReadOnlyList<RecordObservation> observations)
        {
            var window=new ArraySegment<RecordFact>(facts,indices[start.Sequence]+1,indices[end]-indices[start.Sequence]);
            var payment=window.FirstOrDefault(f=>f.Kind==RecordEventKind.CardPaid);
            if(payment==null)return null;
            string? gap=null,card=null;
            bool sameOwner=payment.OwnerId==Session.Perspective;
            if(!sameOwner)gap="下一次实付属于其他玩家，其手牌不在本视角内。";
            else if(string.IsNullOrEmpty(payment.ActionId))gap="实付缺少原行动身份。";
            else
            {
                var proof=observations.Where(o=>o.Kind==RecordObservationKind.PhysicalCardPlay&&o.Player==Session.Perspective&&
                    o.BattleId==start.BattleId&&o.PlayId==payment.ActionId&&o.OperationId==payment.OperationId&&o.Source==payment.Source&&
                    o.Target==(payment.TargetId??"")&&!string.IsNullOrEmpty(o.CardInstance)).Select(o=>o.CardInstance!).Distinct(StringComparer.Ordinal).ToArray();
                if(proof.Length==1&&start.Simulation!.Hand.Any(c=>c.InstanceId==proof[0]&&c.DefinitionId==payment.Source))card=proof[0];
                else gap="起始手牌与原实付之间没有唯一的物理牌见证。";
            }
            bool SameAction(RecordFact f)=>payment.ActionId!=null&&f.ActionId==payment.ActionId&&f.OwnerId==payment.OwnerId;
            var settlements=window.Where(f=>IsSettlement(f)&&SameAction(f)).ToArray();
            bool independent=window.Any(f=>f.Kind==RecordEventKind.RoundOpened||f.Kind==RecordEventKind.BattleClosed||
                (IsSettlement(f)||f.Kind==RecordEventKind.ActionSettled||f.Kind==RecordEventKind.CardPaid||f.Kind==RecordEventKind.CardEffectProgress)&&
                !SameAction(f));
            var closing=checkpoints.TryGetValue(end,out var point)&&point.Sequence>start.Sequence&&point.BattleId==start.BattleId&&point.Simulation!=null?point:null;
            bool progressed=window.Any(f=>f.Kind==RecordEventKind.CardEffectProgress&&SameAction(f)&&f.ResolvedSegments>0);
            if(independent)gap??="记录区间夹有另一个行动或回合变化，无法把区间总变化归给这一张牌。";
            if(payment.CardDelayed!=false||!progressed)gap??="本区间没有即时整步生效的回执，单列已观察到的结算。";
            if(closing==null)gap??="缺少同一视角的结束检查点，只能比较有原件的字段。";
            return new ReplayRecordedPlay(payment,card,settlements,independent||gap!=null?null:closing,gap);
        }
        private static bool IsSettlement(RecordFact f)=>f.Kind==RecordEventKind.EffectSettled||f.Kind==RecordEventKind.UnitRetired;

        internal long Time(long sequence) => facts[indices[sequence]].PresentationMilliseconds;
        internal long SequenceAt(long milliseconds, long first, long last)
        {
            int low = indices[first], high = indices[last];
            while (low < high)
            {
                int mid = low + (high - low + 1) / 2;
                if (facts[mid].PresentationMilliseconds <= milliseconds) low = mid; else high = mid - 1;
            }
            return facts[low].Sequence;
        }
        internal Result<ReplayFrame> Frame(long sequence, long? time = null)
        {
            if (!indices.TryGetValue(sequence, out int index) || bases[index] < 0)
                return Result<ReplayFrame>.Failure(CoreErrorCode.SourceUnavailable, "该步缺少可还原状态。请选择已列出的连续区间。");
            if(historicalUnits!=null)
                return Result<ReplayFrame>.Success(new ReplayFrame(time??Time(sequence),rounds[index],historicalUnits(sequence),facts[index]));
            int start = bases[index];
            var units = checkpoints[facts[start].Sequence].Units.ToDictionary(u => u.Id, StringComparer.Ordinal);
            for (int i = start + 1; i <= index; i++) if (!Apply(units, facts[i]))
                return Result<ReplayFrame>.Failure(CoreErrorCode.NeedsReconciliation, "该步的原始结算与检查点不一致。");
            return Result<ReplayFrame>.Success(new ReplayFrame(time ?? Time(sequence), rounds[index], Array.AsReadOnly(units.Values
                .OrderBy(u => u.Team).ThenBy(u => u.Id, StringComparer.Ordinal).ToArray()), facts[index]));
        }
    }
}
