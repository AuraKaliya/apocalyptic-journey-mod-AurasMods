using System;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Records;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private sealed partial class Api : IAdventureOverviewApi,IAdventureEvidenceApi
    {
        public Result<AdventureRunSummary> ReadRunSummary(string recordId)=>Query(owner=>
        {
            var resolved=service.store.Resolve(owner,recordId);
            return FillRun(new AdventureRunSummary(),resolved.Book,resolved.Info,owner);
        });
        public Result<AdventureDamageEvidence> ReadDamageEvidence(string recordId)=>Query(owner=>
        {
            var resolved=service.store.Resolve(owner,recordId);
            return DamageEvidence(resolved.Book,resolved.Info.LastSequence);
        });
        public Result<AdventureOverview> ReadOverview(string recordId)=>Query(owner=>
        {
            var resolved=service.store.Resolve(owner,recordId);
            var result=FillRun(new AdventureOverview(),resolved.Book,resolved.Info,owner);
            var evidence=DamageEvidence(resolved.Book,resolved.Info.LastSequence);
            result.Players=evidence.Players;
            result.BestHit=evidence.Hits.Select(h=>(long?)h.HealthLost+h.ShieldAbsorbed).Max();
            return result;
        });
        private static AdventureDamageEvidence DamageEvidence(RecordBook book,long head)
        {
            var players=ContributionStatistics.Query(book,head,new ContributionRange(),ContributionGroup.Player);
            var hits=book.Facts.Values.Select(row=>row.Fact).Where(f=>f.Sequence<=head&&f.Kind==RecordEventKind.EffectSettled&&
                    f.Effect==CombatEffectKind.Damage&&f.Outcome==CombatOutcome.Applied&&f.Before!=null&&
                    f.HealthLost>=0&&f.ShieldAbsorbed>=0&&(f.HealthLost!=0||f.ShieldAbsorbed!=0))
                .Select(f=>new RecordedHit(f.Sequence,f.HealthLost,f.ShieldAbsorbed)).ToArray();
            return new AdventureDamageEvidence(players,Array.AsReadOnly(hits));
        }
        private T FillRun<T>(T result,RecordBook book,RecordInfo info,string owner) where T:AdventureRunSummary
        {
            long head=info.LastSequence;
            var rows=book.Facts.Values.Select(e=>e.Fact).Where(f=>f.Sequence<=head);
            result.Battles=rows.Where(f=>f.Kind==RecordEventKind.BattleOpened&&f.BattleId.Length>0)
                .GroupBy(f=>f.BattleId,StringComparer.Ordinal).Select(g=>g.First())
                .Select(f=>new RecordedBattleLink{Id=f.BattleId,Stage=f.Detail,StartedUtc=f.RecordedUtc}).ToArray();
            var lastState=book.Observations.Values.Where(o=>o.Player==owner&&o.AfterSequence<=head&&o.Journey?.Wallet!=null)
                .OrderByDescending(o=>o.Journey!.Order).Select(o=>o.Journey).FirstOrDefault();
            result.StartedUtc=rows.FirstOrDefault(f=>f.Kind==RecordEventKind.AdventureOpened)?.RecordedUtc??"";
            result.Stage=rows.LastOrDefault(f=>f.Kind==RecordEventKind.MapAdvanced)?.Detail??"";
            result.Status=info.Sealed?"已封存":rows.LastOrDefault()?.Kind==RecordEventKind.AdventureClosed?"已结束":
                ReferenceEquals(service.active,book)&&service.adventure.HasValue?"进行中":"结局未记录";
            result.Wallet=lastState?.Wallet;result.DeckSize=lastState?.DeckSize;result.EquippedRelics=lastState?.EquippedRelics;
            return result;
        }
    }
}
