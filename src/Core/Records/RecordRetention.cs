#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Newtonsoft.Json;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private sealed class RetentionCandidate
    {
        internal RecordInfo Row=null!;
        internal RecordBook Book=null!;
        internal string Adventure="";
        internal string[] Related=Array.Empty<string>();
    }

    /// <summary>Applies profile retention limits. Favorites, live, temporary and unfinished records are protected.
    /// Automatic passes only report through diagnostics; explicit passes still return a failure instead of throwing.</summary>
    internal Result<Unit> ApplyRetention(bool manual)
    {
        try
        {
            if(closed)return Result<Unit>.Success(Unit.Value);
            if(!core.HasLocalPlayer)return Result<Unit>.Success(Unit.Value);
            string owner=core.LocalPlayer.Id;
            var rows=store.List(owner).Where(row=>row.Readable&&!row.Sealed&&row.Id==row.AdventureId).ToArray();
            if(rows.Length==0)return Result<Unit>.Success(Unit.Value);
            var marks=store.Favorites(owner);
            marks.RequireReadable();
            var related=new Dictionary<string,string[]>(StringComparer.Ordinal);
            foreach(var row in rows)related[row.AdventureId]=store.RelatedIds(owner,row.AdventureId).ToArray();
            var candidates=new List<RetentionCandidate>();
            foreach(var row in rows)
            {
                if(ProtectedByFavorites(related[row.AdventureId],marks))continue;
                RecordBook view;
                try{view=store.Resolve(owner,row.Id).Book;}
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException||ex is JsonException)
                {
                    Diag.For(log,"records.retention-skipped")?.Write(("adventure",row.AdventureId),("reason",ex.GetBaseException().Message));
                    continue;
                }
                if(InUse(view))continue;
                if(!Settled(view,related[row.AdventureId]))continue;
                candidates.Add(new RetentionCandidate{Row=row,Book=view,Adventure=row.AdventureId,Related=related[row.AdventureId]});
            }
            // 1. Oldest finished adventures beyond the adventure limit are removed with their sealed views.
            int maxAdventures=Math.Max(0,RetentionMaxAdventures);
            var ordered=candidates.OrderByDescending(c=>c.Row.UpdatedUtc,StringComparer.Ordinal).ThenBy(c=>c.Row.Id,StringComparer.Ordinal).ToArray();
            var kept=new List<RetentionCandidate>();
            for(int index=0;index<ordered.Length;index++)
            {
                var candidate=ordered[index];
                if(index<maxAdventures||InUse(candidate.Book)){kept.Add(candidate);continue;}
                try
                {
                    RecordHistory.DeleteAdventure(store,owner,candidate.Adventure,log);
                    store.Evict(candidate.Book);
                    var current=store.Favorites(owner);
                    bool changed=false;
                    foreach(string id in candidate.Related)changed|=current.RemoveRecord(id);
                    if(changed)store.SaveFavorites(owner,current);
                    Diag.For(log,"records.retention-pruned")?.Write(("adventure",candidate.Adventure),("manual",manual));
                }
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException||ex is JsonException)
                {
                    Diag.For(log,"records.retention-prune-failed")?.Write(("adventure",candidate.Adventure),("reason",ex.GetBaseException().Message));
                    kept.Add(candidate);
                }
            }
            // 2. Complete battle replays across the remaining records keep only the newest configured count.
            int maxReplays=Math.Max(0,RetentionMaxReplays);
            var battles=new List<(RetentionCandidate Record,string Battle,string Utc,long Sequence)>();
            foreach(var candidate in kept)
            {
                if(InUse(candidate.Book))continue;
                long head=candidate.Book.Head;
                foreach(string battle in RecordHistory.CompleteBattles(candidate.Book,owner,head))
                {
                    if(RecordHistory.LastBattleSequence(candidate.Book,battle,head)<=0)continue;
                    var recency=RecordHistory.BattleRecency(candidate.Book,battle,head);
                    battles.Add((candidate,battle,recency.Utc,recency.Sequence));
                }
            }
            var trimmed=battles.OrderByDescending(b=>b.Utc,StringComparer.Ordinal).ThenByDescending(b=>b.Sequence)
                .ThenByDescending(b=>b.Record.Adventure,StringComparer.Ordinal).ThenByDescending(b=>b.Battle,StringComparer.Ordinal).Skip(maxReplays).ToArray();
            foreach(var group in trimmed.GroupBy(b=>b.Record.Adventure,StringComparer.Ordinal))
            {
                var candidate=group.First().Record;
                if(InUse(candidate.Book))continue;
                var remove=group.Select(b=>b.Battle).Distinct(StringComparer.Ordinal).ToArray();
                if(RecordHistory.RewriteWithoutReplays(store,owner,candidate.Adventure,candidate.Book,remove,log))
                    Diag.For(log,"records.retention-trimmed")?.Write(("adventure",candidate.Adventure),("battles",remove.Length),("manual",manual));
            }
            return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception ex)
        {
            Diag.For(log,"records.retention-failed")?.Write(("reason",ex.GetBaseException()));
            return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);
        }
    }

    /// <summary>Current local retention settings and the counts they are evaluated against. Read-only.</summary>
    internal RecordRetentionInfo ReadRetentionInfo()
    {
        var info=new RecordRetentionInfo{Enabled=CaptureEnabled,Detail=PreferredDetail,MaxAdventures=RetentionMaxAdventures,MaxReplays=RetentionMaxReplays};
        if(!core.HasLocalPlayer)return info;
        string owner=core.LocalPlayer.Id;
        var rows=store.List(owner);
        var canonical=rows.Where(row=>row.Readable&&!row.Sealed&&row.Id==row.AdventureId).ToArray();
        var marks=store.Favorites(owner);
        int replays=0,favoriteAdventures=0,favoriteBattles=0;
        foreach(var row in canonical)
        {
            var related=store.RelatedIds(owner,row.AdventureId);
            bool favorite=false;
            var battles=new HashSet<string>(StringComparer.Ordinal);
            foreach(string id in related)
            {
                if(marks.IsRecordFavorite(id))favorite=true;
                foreach(string battle in marks.BattlesFor(id))battles.Add(battle);
            }
            if(favorite)favoriteAdventures++;
            favoriteBattles+=battles.Count;
            try
            {
                var view=store.Resolve(owner,row.Id);
                replays+=RecordHistory.CompleteBattles(view.Book,owner,view.Info.LastSequence).Count;
            }
            catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException||ex is JsonException)
            {Diag.For(log,"records.retention-count-unavailable")?.Write(("adventure",row.AdventureId),("reason",ex.GetBaseException().Message));}
        }
        info.Adventures=canonical.Length;info.CompleteReplays=replays;
        info.FavoriteAdventures=favoriteAdventures;info.FavoriteBattles=favoriteBattles;
        return info;
    }

    private static bool ProtectedByFavorites(string[] related,RecordFavorites marks)
    {
        foreach(string id in related)
            if(marks.IsRecordFavorite(id)||marks.HasFavorites(id))return true;
        return false;
    }

    // A finished adventure has a sealed view or an observed closure. Interrupted unsealed records stay protected.
    private static bool Settled(RecordBook book,string[] related)
    {
        if(book.Corrupt.Count>0)return false;
        if(related.Length>1)return true;
        return book.Facts.Values.Any(entry=>entry.Fact.Kind==RecordEventKind.AdventureClosed);
    }

    private bool InUse(RecordBook book)
    {
        if(book==null)return true;
        if(IsLiveRecord(book)||IsTemporaryRecord(book))return true;
        if(!book.HasArchive||!book.PersistWrites||book.HasPendingWrites)return true;
        if(!book.Persisted(book.Submitted))return true;
        if(journey!=null&&ReferenceEquals(journey.Book,book))return true;
        string owner=book.Header.Perspective,adventure=book.Header.Adventure;
        bool Same(RecordBook? other)=>other!=null&&other.Header.Perspective==owner&&other.Header.Adventure==adventure;
        if(Same(active)||Same(replicaArchive)||Same(temporaryBook))return true;
        if(journey!=null&&Same(journey.Book))return true;
        foreach(var queue in closingDelivery.Values)
            foreach(var item in queue)
                if(Same(item.Book))return true;
        return false;
    }
}
