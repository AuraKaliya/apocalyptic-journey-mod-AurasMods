#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Records;

/// <summary>Record history maintenance: battle evidence, replay trimming and safe deletion of one adventure.</summary>
internal static class RecordHistory
{
    internal static RecordObservation? Policy(RecordBook book,string battle,string owner,long head)
    {
        RecordObservation? exact=null,fallback=null;
        foreach(var item in book.Observations.Values)
        {
            if(item.Kind!=RecordObservationKind.RecordingPolicy||item.BattleId!=battle||item.Player!=owner||item.AfterSequence>head)continue;
            if(item.OperationId=="recording"&&item.StepId=="detail"){exact=item;break;}
            if(fallback==null||string.CompareOrdinal(item.ObservedUtc,fallback.ObservedUtc)>0)fallback=item;
        }
        return exact??fallback;
    }

    internal static bool HasRetention(RecordBook book,string battle,string owner,long head)
    {
        foreach(var item in book.Observations.Values)
            if(item.Kind==RecordObservationKind.Retention&&item.BattleId==battle&&item.Player==owner&&item.AfterSequence<=head)return true;
        return false;
    }

    internal static bool HasPresentation(RecordBook book,string battle,string owner,long head)
    {
        foreach(var item in book.Observations.Values)
            if(item.Kind==RecordObservationKind.BattlePresentation&&item.BattleId==battle&&item.Player==owner&&item.AfterSequence<=head&&
                book.Performances.ContainsKey(item.Id))return true;
        return false;
    }

    internal static bool ReplayRetained(RecordBook book,string battle,string owner,long head)=>
        Policy(book,battle,owner,head)?.Source=="Complete"&&!HasRetention(book,battle,owner,head)&&HasPresentation(book,battle,owner,head);

    internal static IReadOnlyList<string> CompleteBattles(RecordBook book,string owner,long head)
    {
        var result=new List<string>();
        foreach(var item in book.Observations.Values)
        {
            if(item.Kind!=RecordObservationKind.RecordingPolicy||item.Player!=owner||item.AfterSequence>head||string.IsNullOrEmpty(item.BattleId))continue;
            if(result.Contains(item.BattleId))continue;
            if(Policy(book,item.BattleId,owner,head)?.Source!="Complete")continue;
            if(HasRetention(book,item.BattleId,owner,head))continue;
            result.Add(item.BattleId);
        }
        return result;
    }

    internal static long LastBattleSequence(RecordBook book,string battle,long head)
    {
        long last=0;
        foreach(var entry in book.Facts.Values)
        {
            if(entry.Fact.Sequence>head)break;
            if(entry.Fact.BattleId==battle)last=Math.Max(last,entry.Fact.Sequence);
        }
        return last;
    }

    internal static (string Utc,long Sequence) BattleRecency(RecordBook book,string battle,long head)
    {
        string utc="";long sequence=0;
        foreach(var entry in book.Facts.Values)
        {
            if(entry.Fact.Sequence>head)break;
            if(entry.Fact.BattleId!=battle)continue;
            if(entry.Fact.Sequence>=sequence){sequence=entry.Fact.Sequence;utc=entry.Fact.RecordedUtc;}
        }
        return(utc,sequence);
    }

    internal static string RetentionId(string owner,string battle)=>RecordJson.Key(owner,battle,"recording","retention",RecordObservationKind.Retention.ToString());

    internal static bool DeleteAdventure(RecordStore store,string owner,string adventure,Action<string> log)
    {
        string run=store.RecordDirectory(owner,adventure);
        if(!store.IsDirectChild(owner,run,"runs"))throw new InvalidDataException("Adventure record directory is outside this profile.");
        string sealedDirectory=store.SealedDirectory(owner);
        if(Directory.Exists(sealedDirectory))
            foreach(string path in Directory.EnumerateFiles(sealedDirectory,"*.json").OrderBy(p=>p,StringComparer.Ordinal).ToArray())
            {
                string name=Path.GetFileName(path);
                if(name.StartsWith("."))continue;
                SealedView seal;
                try{seal=RecordStore.Read<SealedView>(AtomicFileStore.Resolve(sealedDirectory,name));}
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is JsonException||ex is UnauthorizedAccessException||ex is ArgumentException)
                {
                    Diag.For(log,"records.sealed-view-unavailable")?.Write(("reason",ex.GetBaseException()));
                    continue;
                }
                if(seal.Perspective!=owner||!string.Equals(seal.Adventure,adventure,StringComparison.Ordinal))continue;
                if(string.IsNullOrEmpty(seal.Id)||!store.IsDirectChild(owner,path,"sealed")||
                    !string.Equals(Path.GetFullPath(store.SealedPath(owner,seal.Id)),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
                {
                    Diag.For(log,"records.sealed-view-unavailable")?.Write(("reason","misplaced sealed view"));
                    continue;
                }
                File.Delete(path);
                string lease=path+".lock";
                if(File.Exists(lease))File.Delete(lease);
            }
        if(Directory.Exists(run))Directory.Delete(run,true);
        return true;
    }

    internal static bool RewriteWithoutReplays(RecordStore store,string owner,string adventure,RecordBook source,IReadOnlyCollection<string> trimmed,Action<string> log)
    {
        if(trimmed==null||trimmed.Count==0)return true;
        string? temp=null;
        try
        {
            string run=store.RecordDirectory(owner,adventure);
            if(!store.IsDirectChild(owner,run,"runs"))throw new InvalidDataException("Adventure record directory is outside this profile.");
            if(source.Corrupt.Count>0)return false;
            long head=source.Head;
            var facts=source.Facts.Values.ToArray();
            var checkpoints=source.Checkpoints.Values.OrderBy(cp=>cp.Sequence).ToArray();
            var decisions=source.Decisions.Values.OrderBy(d=>d.Sequence).ToArray();
            var observations=source.Observations.Values.OrderBy(o=>o.AfterSequence).ThenBy(o=>o.Id,StringComparer.Ordinal).ToArray();
            if(facts.Any(e=>e.Fact==null||e.Fact.Sequence<=0||e.Fact.Sequence>head||e.Fact.AdventureId!=source.Header.Adventure))return false;
            if(checkpoints.Any(cp=>cp.Sequence<=0||cp.Sequence>head))return false;
            if(observations.Any(o=>o.AfterSequence<0||o.AfterSequence>head))return false;
            foreach(var decision in decisions)
            {
                if(decision.Simulation==null)return false;
                if(!source.Checkpoints.TryGetValue(decision.Sequence,out var parent)||parent.Battle!=decision.Battle||
                    parent.Perspective!=decision.Perspective||parent.Adventure!=decision.Adventure)return false;
            }
            var trimmedSet=new HashSet<string>(trimmed.Where(b=>!string.IsNullOrEmpty(b)),StringComparer.Ordinal);
            if(trimmedSet.Count==0)return true;
            var keep=new List<RecordObservation>();
            foreach(var item in observations)
            {
                if(item.Kind==RecordObservationKind.BattlePresentation&&trimmedSet.Contains(item.BattleId))continue;
                if(item.Kind==RecordObservationKind.MediaCue&&trimmedSet.Contains(item.BattleId))continue;
                keep.Add(item);
            }
            foreach(string battle in trimmedSet.OrderBy(b=>b,StringComparer.Ordinal))
            {
                long last=LastBattleSequence(source,battle,head);
                if(last<=0)return false;
                string id=RetentionId(owner,battle);
                if(keep.Any(o=>o.Id==id))continue;
                keep.Add(new RecordObservation{Kind=RecordObservationKind.Retention,Player=owner,AdventureId=source.Header.Adventure,BattleId=battle,
                    OperationId="recording",StepId="retention",Source="Trimmed",Detail=ContributionStatistics.RetentionReason,
                    AfterSequence=last,ObservedUtc=RecordJson.Stamp(),Id=id});
            }
            string[] performances=keep.Where(o=>o.Kind==RecordObservationKind.BattlePresentation&&source.Performances.ContainsKey(o.Id))
                .Select(o=>o.Id).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
            temp=Path.Combine(store.RunsDirectory(owner),".rewrite-"+Guid.NewGuid().ToString("N"));
            if(!store.IsDirectChild(owner,temp,"runs"))throw new InvalidDataException("Temporary record directory is outside this profile.");
            Directory.CreateDirectory(temp);
            RecordStore.Write(AtomicFileStore.Resolve(temp,"record.json"),source.Header);
            var copied=CopyResources(run,temp,log);
            var journal=new RecordJournal();
            try
            {
                var target=new RecordBook(temp,source.Header,log,journal);
                int step=0;
                void Pump()
                {
                    if(++step<256)return;
                    step=0;target.Fence();
                }
                foreach(var entry in facts){if(!target.Put(entry))throw new InvalidDataException("Rewritten record rejected an original fact.");Pump();}
                if(head>target.Head)target.Advertise(head);
                foreach(var checkpoint in checkpoints){target.PutCheckpoint(checkpoint);Pump();}
                foreach(var manifest in source.ResourceManifests)
                    if(!copied.Contains(manifest.Digest)){target.PutResources(manifest);Pump();}
                foreach(var decision in decisions){target.PutDecision(decision);Pump();}
                foreach(var item in keep)
                {
                    SceneCommit? state=null;
                    if(item.Kind==RecordObservationKind.BattlePresentation&&source.Performances.TryGetValue(item.Id,out var pose))state=pose;
                    target.PutObservation(item,state);Pump();
                }
                target.Fence();
            }
            finally
            {
                try{journal.Dispose();}catch(Exception ex){Diag.For(log,"records.retention-journal-failed")?.Write(("reason",ex.GetBaseException()));}
            }
            if(!Verify(temp,source.Header,head,facts,checkpoints,decisions,keep,performances,log))return false;
            string backup=Path.Combine(store.RunsDirectory(owner),".backup-"+Guid.NewGuid().ToString("N"));
            if(!store.IsDirectChild(owner,backup,"runs"))throw new InvalidDataException("Backup record directory is outside this profile.");
            store.Evict(source);
            bool movedOld=false,movedNew=false;
            try
            {
                if(Directory.Exists(run)){Directory.Move(run,backup);movedOld=true;}
                Directory.Move(temp,run);movedNew=true;temp=null;
                if(!Verify(run,source.Header,head,facts,checkpoints,decisions,keep,performances,log))
                    throw new InvalidDataException("Rewritten record did not reload as expected.");
                if(movedOld)
                    try{Directory.Delete(backup,true);}
                    catch(Exception ex){Diag.For(log,"records.retention-backup-left")?.Write(("adventure",adventure),("reason",ex.GetBaseException()));}
                return true;
            }
            catch(Exception ex)
            {
                try
                {
                    if(movedNew&&Directory.Exists(run))Directory.Delete(run,true);
                    if(movedOld&&Directory.Exists(backup))Directory.Move(backup,run);
                }
                catch(Exception restore)
                {
                    Diag.For(log,"records.retention-restore-failed")?.Write(("adventure",adventure),("reason",restore.GetBaseException()));
                }
                Diag.For(log,"records.retention-rewrite-failed")?.Write(("adventure",adventure),("reason",ex.GetBaseException()));
                return false;
            }
        }
        catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException||ex is JsonException||ex is ArgumentException||ex is InvalidOperationException||ex is NotSupportedException)
        {
            Diag.For(log,"records.retention-rewrite-failed")?.Write(("adventure",adventure),("reason",ex.GetBaseException()));
            return false;
        }
        finally
        {
            if(temp!=null)
                try{if(Directory.Exists(temp))Directory.Delete(temp,true);}catch(Exception ex){Diag.For(log,"records.retention-cleanup-failed")?.Write(("reason",ex.GetBaseException()));}
        }
    }

    private static HashSet<string> CopyResources(string run,string temp,Action<string> log)
    {
        var copied=new HashSet<string>(StringComparer.Ordinal);
        try
        {
            string from=Path.Combine(run,"resources");
            if(!Directory.Exists(from))return copied;
            string to=Path.Combine(temp,"resources");
            foreach(string file in Directory.EnumerateFiles(from,"*.json").OrderBy(f=>f,StringComparer.Ordinal))
            {
                string name=Path.GetFileName(file);
                if(name.StartsWith("."))continue;
                string digest=Path.GetFileNameWithoutExtension(name);
                if(digest.Length!=64||!digest.All(Uri.IsHexDigit))continue;
                Directory.CreateDirectory(to);
                string destination=Path.Combine(to,name);
                if(!File.Exists(destination))File.Copy(file,destination);
                copied.Add(digest);
            }
        }
        catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException||ex is ArgumentException||ex is NotSupportedException)
        {Diag.For(log,"records.retention-resources-unavailable")?.Write(("reason",ex.GetBaseException()));}
        return copied;
    }

    private static bool Verify(string directory,ArchiveHeader header,long head,ArchivedFact[] facts,ArchivedCheckpoint[] checkpoints,
        ArchivedCheckpoint[] decisions,IReadOnlyList<RecordObservation> keep,string[] performances,Action<string> log)
    {
        var check=new RecordBook(directory,header,log);
        if(check.Head!=head||check.Corrupt.Count!=0||check.HasPendingWrites||!check.HasArchive)return false;
        if(check.Facts.Count!=facts.Length||!check.Facts.Keys.SequenceEqual(facts.Select(e=>e.Fact.Sequence)))return false;
        if(check.Checkpoints.Count!=checkpoints.Length||!check.Checkpoints.Keys.SequenceEqual(checkpoints.Select(cp=>cp.Sequence)))return false;
        if(check.Decisions.Count!=decisions.Length||!check.Decisions.Keys.OrderBy(k=>k).SequenceEqual(decisions.Select(d=>d.Sequence)))return false;
        if(check.Observations.Count!=keep.Count||!check.Observations.Keys.OrderBy(k=>k,StringComparer.Ordinal).SequenceEqual(keep.Select(o=>o.Id).OrderBy(k=>k,StringComparer.Ordinal)))return false;
        if(!check.Performances.Keys.OrderBy(k=>k,StringComparer.Ordinal).SequenceEqual(performances))return false;
        return true;
    }
}
