#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Records;
using Aura.Core.Replay.Contract;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    internal static (IReadOnlyList<AdventureGrowthChange> Changes,bool More) GrowthPage(AdventureJournalEntry[] entries,int skip,int count)
    {
        // Skip whole journal entries without allocating view rows. The latest
        // wallet and duration belong to the resolved snapshot, not this page.
        var page=new List<AdventureGrowthChange>(count);
        bool more=false;
        foreach(var entry in entries)
        {
            if(skip>=entry.Changes.Count){skip-=entry.Changes.Count;continue;}
            for(int i=skip;i<entry.Changes.Count;i++)
            {
                if(page.Count==count){more=true;break;}
                var change=entry.Changes[i];
                page.Add(new AdventureGrowthChange{TimeUtc=entry.TimeUtc,Event=entry.Event,Title=entry.Title,Container=change.Container,
                    Definition=change.Definition,Instance=change.Instance,Before=change.Before,After=change.After});
            }
            if(more)break;
            skip=0;
        }
        return (page.AsReadOnly(),more);
    }

    private sealed partial class Api : IAdventureOverviewApi,IAdventureEvidenceApi
    {
        public Result<AdventureRunSummary> ReadRunSummary(string recordId)=>Query(owner=>
        {
            var resolved=service.ResolveForRead(owner,recordId);
            return FillRun(new AdventureRunSummary(),resolved.Book,resolved.Info,owner);
        });
        public Result<AdventureDamageEvidence> ReadDamageEvidence(string recordId)=>Query(owner=>
        {
            var resolved=service.ResolveForRead(owner,recordId);
            return DamageEvidence(resolved.Book,resolved.Info.LastSequence);
        });
        public Result<AdventureOverview> ReadOverview(string recordId)=>Query(owner=>
        {
            var resolved=service.ResolveForRead(owner,recordId);
            var result=FillRun(new AdventureOverview(),resolved.Book,resolved.Info,owner);
            var evidence=DamageEvidence(resolved.Book,resolved.Info.LastSequence);
            result.Players=evidence.Players;
            result.BestHit=evidence.Hits.Select(h=>(long?)h.HealthLost+h.ShieldAbsorbed).Max();
            return result;
        });
        public Result<AdventureGrowth> ReadGrowth(string recordId,int skip=0,int count=32)=>Query(owner=>
        {
            if(skip<0||count<1||count>100)throw new ArgumentException("成长页大小或位置无效。");
            var resolved=service.ResolveForRead(owner,recordId);
            var book=resolved.Book;var info=resolved.Info;long head=info.LastSequence;
            var entries=book.Observations.Values
                .Where(o=>o.Player==owner&&o.Kind==RecordObservationKind.AdventureJournal&&o.Journey!=null&&o.AfterSequence<=head)
                .Select(o=>o.Journey!).OrderBy(e=>e.Order).ThenBy(e=>e.Session,StringComparer.Ordinal).ToArray();
            var (page,more)=GrowthPage(entries,skip,count);
            var latest=entries.LastOrDefault();
            var duration=service.ReadDuration(book,info);
            return new AdventureGrowth{Changes=page,HasMore=more,
                PlayedMilliseconds=duration.Milliseconds,PartialDuration=duration.Partial,
                Wallet=latest?.Wallet,DeckSize=latest?.DeckSize,EquippedRelics=latest?.EquippedRelics};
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
            var rows=book.Facts.Values.Select(e=>e.Fact).Where(f=>f.Sequence<=head).ToArray();
            var marks=service.store.Favorites(owner);
            // The first visible fact fixes the order even when a guest started recording mid-battle.
            var byBattle=rows.Where(f=>f.BattleId.Length>0).GroupBy(f=>f.BattleId,StringComparer.Ordinal);
            var local=book.Observations.Values.Where(o=>o.Player==owner&&o.AfterSequence<=head&&
                o.Kind is RecordObservationKind.BattleMember or RecordObservationKind.BattleEnemy or RecordObservationKind.BattlePresentation)
                .ToLookup(o=>o.BattleId,StringComparer.Ordinal);
            result.Battles=byBattle.Select(group=>
                {
                    var facts=group.ToArray();
                    var opened=facts.FirstOrDefault(row=>row.Kind==RecordEventKind.BattleOpened);
                    var outcome=facts.LastOrDefault(row=>row.Kind==RecordEventKind.BattleResult);
                    var policy=RecordHistory.Policy(book,group.Key,owner,head);
                    var visible=local[group.Key];
                    var seats=visible.Where(o=>o.Kind==RecordObservationKind.BattleMember&&o.Target.Length!=0)
                        .GroupBy(o=>o.Target).Select(g=>g.First()).ToDictionary(o=>o.Target,o=>new RecordedParticipant(o.Target,o.Detail,o.Source));
                    string enemy=visible.FirstOrDefault(o=>o.Kind==RecordObservationKind.BattleEnemy)?.Source??"";
                    if(seats.Count==0||enemy.Length==0)
                    {
                        // Earlier complete recordings can identify seats by the captured layout and its own catalog.
                        foreach(var observation in visible.Where(o=>o.Kind==RecordObservationKind.BattlePresentation))
                        {
                            if(!book.Performances.TryGetValue(observation.Id,out var scene)||scene.Catalog==null||
                               scene.State?.PerspectivePlayerId!=owner)continue;
                            foreach(var unit in scene.State.Entities)
                            {
                                var shape=scene.Catalog.Entities.FirstOrDefault(e=>e.DescriptorId==unit.DescriptorId);
                                if(shape==null)continue;
                                if(shape.Archetype==ReplayEntityArchetypes.EnemyCombatant&&enemy.Length==0)enemy=shape.Provenance.StableContentId;
                                if(shape.Archetype==ReplayEntityArchetypes.PlayerCombatant&&unit.OwnerPlayerId.Length>0&&
                                   facts.Any(row=>row.Party.Contains(unit.OwnerPlayerId)))
                                    seats.TryAdd(unit.OwnerPlayerId,new RecordedParticipant(unit.OwnerPlayerId,"",shape.Provenance.StableContentId));
                            }
                            break;
                        }
                    }
                    return new RecordedBattleLink{Id=group.Key,StartedUtc=opened?.RecordedUtc??"",Stage=opened?.Detail??"",
                        Members=Array.AsReadOnly(seats.Values.ToArray()),Enemy=enemy,
                        Result=outcome?.Detail??"",Detail=policy?.Source??"",Favorite=marks.IsBattleFavorite(info.Id,group.Key),
                        ReplayRetained=RecordHistory.ReplayRetained(book,group.Key,owner,head),
                        Rounds=facts.Count(row=>row.Kind==RecordEventKind.RoundOpened)};
                }).ToArray();
            var lastState=book.Observations.Values.Where(o=>o.Player==owner&&o.AfterSequence<=head&&o.Journey?.Wallet!=null)
                .OrderByDescending(o=>o.Journey!.Order).Select(o=>o.Journey).FirstOrDefault();
            result.StartedUtc=rows.FirstOrDefault(f=>f.Kind==RecordEventKind.AdventureOpened)?.RecordedUtc??"";
            result.Stage=rows.LastOrDefault(f=>f.Kind==RecordEventKind.MapAdvanced)?.Detail??"";
            result.Status=info.Sealed?"已封存":Settled(book)?"已结束":
                ReferenceEquals(service.active,book)&&service.adventure.HasValue?"进行中":"结局未记录";
            var duration=service.ReadDuration(book,info);
            result.DurationMilliseconds=duration.Milliseconds;result.DurationPartial=duration.Partial;
            result.Favorite=marks.IsRecordFavorite(info.Id);result.HasFavorites=marks.HasFavorites(info.Id);
            result.Result=rows.LastOrDefault(f=>f.Kind==RecordEventKind.BattleResult)?.Detail??"";
            result.Wallet=lastState?.Wallet;result.DeckSize=lastState?.DeckSize;result.EquippedRelics=lastState?.EquippedRelics;
            return result;
        }
    }
}
