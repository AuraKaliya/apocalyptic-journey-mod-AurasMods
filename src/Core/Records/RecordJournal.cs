using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Records;
using Aura.Foundation.Storage;

namespace Aura.Core.Records;

// Only frozen DTOs cross the writer boundary. No Unity objects, observers or player sessions.
internal sealed class JournalRow
{
    public ArchivedFact? Fact;
    public ArchivedCheckpoint? Point;
    public ArchivedCheckpoint? Decision;
    public RecordObservation? Local;
    public SceneCommit? Scene;
    public RecordResources? Resources;
    public long Advertised;
}
internal sealed class RecordJournal : IDisposable
{
    private sealed class Batch
    {
        public int Version=1;
        public string Adventure="",Perspective="";
        public long Number,Head;
        public JournalRow[] Rows=Array.Empty<JournalRow>();
    }
    private sealed class Pending
    {
        internal StreamState Stream=null!;
        internal JournalRow Row=null!;
        internal long Head;
        internal bool Measure;
    }
    internal sealed class StreamState
    {
        internal readonly string Directory,Adventure,Perspective;
        internal long Number,Ticket,DurableHead,FailedAt=long.MaxValue;
        internal string? Failure;
        // Worker-owned. A rejected new submission must not discard the prefix already accepted.
        internal bool WriteFailed;
        // Keep the weakly cached book alive. Only the host thread may inspect it.
        internal readonly RecordBook Book;
        internal StreamState(string directory,ArchiveHeader header,long number,long head,RecordBook lifetime)
        {
            Book=lifetime;Directory=directory;Adventure=header.Adventure;Perspective=header.Perspective;
            Number=number;DurableHead=head;
        }
        internal void Fail(long head,string message)
        {
            head=Math.Max(1,head);
            long old;
            do{old=Interlocked.Read(ref FailedAt);if(old<=head)break;}
            while(Interlocked.CompareExchange(ref FailedAt,head,old)!=old);
            Interlocked.CompareExchange(ref Failure,message,null);
        }
    }
    private const int MaxBytes=32*1024*1024;
    private readonly OrderedBatchQueue<Pending> queue;
    private readonly ConcurrentQueue<StreamState> failures=new();
    internal void ReportFailures(Action<string> log)
    {
        while(failures.TryDequeue(out var state))state.Book.CheckStorage(log);
    }
    private long totalBytes,batches,writeTicks,peakTicks,largestBatch,pointBytes,decisionBytes;
    internal int Backlog=>queue.Backlog;
    internal long Completed=>queue.Completed;
    internal string Metrics=>" batches="+Interlocked.Read(ref batches)+" bytes="+Interlocked.Read(ref totalBytes)+
        " storageMs="+(Interlocked.Read(ref writeTicks)*1000/Stopwatch.Frequency)+" slowestBatchMs="+
        (Interlocked.Read(ref peakTicks)*1000/Stopwatch.Frequency)+" largestBatchBytes="+Interlocked.Read(ref largestBatch)+
        " sampledCheckpointJsonBytes="+Interlocked.Read(ref pointBytes)+" sampledDecisionJsonBytes="+Interlocked.Read(ref decisionBytes)+" backlog="+Backlog;
    internal RecordJournal()
    {
        queue=new OrderedBatchQueue<Pending>(1024,64,350,Write,Failed);
    }
    internal void Submit(StreamState stream,JournalRow row,long head)
    {
        if(Volatile.Read(ref stream.Failure)!=null)return;
        if(queue.TrySubmit(new Pending{Stream=stream,Row=row,Head=head,Measure=RecordPerformance.Active!=null},out var ticket))stream.Ticket=ticket;
        else
        {
            stream.Fail(head,"记录缓冲已满，后续事件仅在内存中可用。");
            failures.Enqueue(stream);
        }
    }
    internal void Flush()=>queue.RequestFlush();
    internal void Fence(StreamState stream)
    {
        if(!queue.WaitFor(stream.Ticket,4000))throw new IOException("记录批次尚未保存，暂时不能封存。");
        if(Volatile.Read(ref stream.Failure) is string reason)throw new IOException(reason);
    }
    public void Dispose()=>queue.Dispose();
    private void FailWrite(StreamState state,long head,Exception e)
    {
        if(state.WriteFailed)return;
        state.WriteFailed=true;state.Fail(head,e.GetBaseException().Message);failures.Enqueue(state);
    }
    private void Failed(Pending[] rows,Exception e)
    {
        foreach(var pending in rows)FailWrite(pending.Stream,pending.Head,e);
    }
    private void Write(Pending[] pending)
    {
        foreach(var group in pending.GroupBy(p=>p.Stream))
        {
            var state=group.Key;
            if(state.WriteFailed)continue;
            try
            {
                var start=Stopwatch.GetTimestamp();
                var batch=new Batch{Adventure=state.Adventure,Perspective=state.Perspective,Number=state.Number+1,
                    Head=group.Last().Head,Rows=group.Select(p=>p.Row).ToArray()};
                var json=AtomicFileStore.Utf8(RecordJson.Encode(batch));
                if(json.Length>MaxBytes)throw new InvalidDataException("战斗记录批次超出上限。");
                using var output=new MemoryStream();
                output.Write(AtomicFileStore.Utf8(AtomicFileStore.Digest(json)),0,64);
                using(var zip=new GZipStream(output,CompressionLevel.Fastest,true))zip.Write(json,0,json.Length);
                string file=PathFor(state.Directory,batch.Number,batch.Head);
                if(File.Exists(file))throw new IOException("记录批次身份冲突。");
                AtomicFileStore.Write(file,output.ToArray());
                state.Number=batch.Number;
                Interlocked.Exchange(ref state.DurableHead,batch.Head);
                Interlocked.Add(ref totalBytes,output.Length);Interlocked.Increment(ref batches);
                if(output.Length>largestBatch)Interlocked.Exchange(ref largestBatch,output.Length);
                long elapsed=Stopwatch.GetTimestamp()-start;
                Interlocked.Add(ref writeTicks,elapsed);
                if(elapsed>peakTicks)Interlocked.Exchange(ref peakTicks,elapsed);
            }
            catch(Exception e){FailWrite(state,group.First().Head,e);continue;}
            // Telemetry is best effort. It cannot turn a successful storage receipt into a failure.
            foreach(var item in group)
            {
                if(!item.Measure)continue;
                var point=item.Row.Decision??item.Row.Point;
                if(point==null)continue;
                try
                {
                    long bytes=System.Text.Encoding.UTF8.GetByteCount(RecordJson.Encode(point));
                    if(item.Row.Decision!=null)Interlocked.Add(ref decisionBytes,bytes);
                    else Interlocked.Add(ref pointBytes,bytes);
                }
                catch(Exception){break;}
            }
        }
    }
    private static string PathFor(string directory,long number,long head)=>AtomicFileStore.Resolve(directory,
        "journal/"+number.ToString("D19",CultureInfo.InvariantCulture)+"-"+head.ToString("D19",CultureInfo.InvariantCulture)+".r1");
    private static IEnumerable<string> Files(string directory)
    {
        string folder=AtomicFileStore.Resolve(directory,"journal");
        return Directory.Exists(folder)?Directory.EnumerateFiles(folder,"*.r1").OrderBy(s=>s,StringComparer.Ordinal):Array.Empty<string>();
    }
    private static (long Number,long Head) Identity(string file)
    {
        string[] parts=Path.GetFileNameWithoutExtension(file).Split('-');
        if(parts.Length!=2||parts[0].Length!=19||parts[1].Length!=19||
            !long.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out long number)||number<1||
            !long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out long head))
            throw new InvalidDataException("无效的战斗记录批次名称。");
        return (number,head);
    }
    internal static string? Last(string directory,ref long head)
    {
        foreach(var file in Files(directory).Reverse())
        {
            try{head=Math.Max(head,Identity(file).Head);return file;}
            catch(InvalidDataException){continue;}
        }
        return null;
    }
    internal static long LastNumber(string directory)
    {
        long number=0;
        foreach(var file in Files(directory))
        {
            try{number=Math.Max(number,Identity(file).Number);}
            catch(InvalidDataException){continue;}
        }
        return number;
    }
    internal static long Load(string directory,ArchiveHeader header,Action<JournalRow[],long> apply,Action<long,string> gap)
    {
        long previous=0;
        foreach(var file in Files(directory))
        {
            (long Number,long Head) id;
            try{id=Identity(file);}
            catch(InvalidDataException e){gap(0,e.Message);continue;}
            if(id.Number!=previous+1)gap(id.Head,"记录批次不连续。");
            previous=Math.Max(previous,id.Number);
            try
            {
                string path=PathFor(directory,id.Number,id.Head);
                using var input=File.OpenRead(path);
                var hash=new byte[64];
                if(input.Length>MaxBytes+65536||input.Read(hash,0,64)!=64)throw new InvalidDataException("记录批次头损坏。");
                using var zip=new GZipStream(input,CompressionMode.Decompress);
                using var output=new MemoryStream();
                var buffer=new byte[16384];int n;
                while((n=zip.Read(buffer,0,buffer.Length))>0)
                {
                    if(output.Length+n>MaxBytes)throw new InvalidDataException("记录解压长度超出上限。");
                    output.Write(buffer,0,n);
                }
                var bytes=output.ToArray();
                if(AtomicFileStore.Digest(bytes)!=AtomicFileStore.ReadUtf8(hash))throw new InvalidDataException("记录批次摘要不符。");
                var batch=RecordJson.Decode<Batch>(AtomicFileStore.ReadUtf8(bytes));
                if(batch.Version!=1||batch.Adventure!=header.Adventure||batch.Perspective!=header.Perspective||
                    batch.Number!=id.Number||batch.Head!=id.Head||batch.Rows.Length is <1 or >64)
                    throw new InvalidDataException("记录批次的玩家、冒险或序号不符。");
                apply(batch.Rows,batch.Head);
            }
            catch(Exception e){gap(id.Head,e.GetBaseException().Message);}
        }
        return previous;
    }
}

internal sealed partial class RecordBook
{
    private readonly Dictionary<string,RecordResources> resourceCache=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,SceneCommit> Performances=new(StringComparer.Ordinal);
    internal long Submitted=>stream?.Ticket??0;
    internal bool Persisted(long ticket)=>stream==null?HasArchive&&PersistWrites&&!HasPendingWrites:
        journal!=null&&journal.Completed>=ticket&&Volatile.Read(ref stream.Failure)==null;
    internal void Fence()
    {
        if(HasPendingWrites)throw new IOException("记录仍有尚未持久化的内容，暂时不能封存。");
        if(stream!=null&&journal!=null)journal.Fence(stream);
    }
    internal void CheckStorage(Action<string> log)
    {
        if(stream==null||Volatile.Read(ref stream.Failure) is not string error||failed)return;
        failed=true;
        long start=Math.Max(1,Math.Min(Head,Interlocked.Read(ref stream.FailedAt)));
        Corrupt.Add(Gap(start,Math.Max(Head,start),RecordGapKind.Storage,error,true));
        Diag.For(log, "records.storage-failed")?.Write(
            ("adventure", Header.Adventure), ("after", Interlocked.Read(ref stream.DurableHead)), ("reason", error));
    }
    private bool failed;
    internal void Queue(JournalRow row)
    {
        if(journal!=null&&stream!=null)journal.Submit(stream,row,Head);
        else Pending(row);
    }
    private bool relayOnly;
    internal bool HasRelayFacts { get; private set; }
    internal void BeginRelay(){PersistWrites=false;relayOnly=true;}
    internal void ResumeArchive(){PersistWrites=true;relayOnly=false;}
    internal void Pending(JournalRow row)
    {
        if(row==null)throw new ArgumentNullException(nameof(row));
        // Rows applied while loading a journal are already durable; only new writes wait for Attach.
        if(loading)return;
        // Keep the host sequence available to guests while retaining only structural gaps locally.
        if(relayOnly&&row.Resources==null&&row.Fact?.Fact.Kind!=RecordEventKind.CoverageGap)
        {
            HasRelayFacts=true;
            if(row.Fact!=null)relayFacts.Add(row.Fact.Fact.Sequence);
            if(row.Point!=null)relayPoints.Add(row.Point.Sequence);
            if(row.Local!=null)relayObservations.Add(row.Local.Id);
            return;
        }
        pending.Add(row);
    }
    // Stage at most one batch. If the final row is malformed, no earlier row in that batch becomes visible.
    private void ApplyBatch(JournalRow[] rows,long head)
    {
        var staged=new RecordBook(directory,Header);
        foreach(var row in rows)
        {
            int parts=(row.Fact!=null?1:0)+(row.Local!=null?1:0)+(row.Point!=null?1:0)+(row.Resources!=null?1:0)+
                (row.Decision!=null?1:0)+(row.Advertised>0?1:0);
            if(parts!=1||row.Scene!=null&&row.Local?.Kind!=RecordObservationKind.BattlePresentation||
                row.Fact!=null&&(row.Fact.Fact.Sequence>head||Facts.ContainsKey(row.Fact.Fact.Sequence)||Contains(row.Fact.Fact))||
                row.Local!=null&&(row.Local.AfterSequence>head||Observations.ContainsKey(row.Local.Id))||
                row.Point!=null&&(row.Point.Sequence<=0||row.Point.Sequence>head||Checkpoints.ContainsKey(row.Point.Sequence)||
                    staged.Checkpoints.ContainsKey(row.Point.Sequence))||row.Advertised>head)
                throw new InvalidDataException("批次含有重复、错配或超出范围的记录。");
            if(row.Decision is { } point)
            {
                if(point.Sequence<=0||point.Sequence>head||Decisions.ContainsKey(point.Sequence)||staged.Decisions.ContainsKey(point.Sequence))
                    throw new InvalidDataException("试算决策序号无效。");
                if(Checkpoints.TryGetValue(point.Sequence,out var known))staged.Checkpoints[point.Sequence]=known;
            }
            staged.Apply(row);
        }
        foreach(var row in rows)Apply(row);
    }
    private void Apply(JournalRow row)
    {
        if(row.Fact!=null)
        {
            if(Facts.ContainsKey(row.Fact.Fact.Sequence))throw new InvalidDataException("重复事件序号。");
            Index(row.Fact.Fact.Sequence,row.Fact);
        }
        else if(row.Point!=null)IndexCheckpoint(row.Point.Sequence,row.Point);
        else if(row.Resources!=null)
        {
            if(ResourceDigest(row.Resources)!=row.Resources.Digest)throw new InvalidDataException("记录资源摘要不符。");
            resourceCache[row.Resources.Digest]=row.Resources;
        }
        else if(row.Local!=null)
        {
            var observation=row.Local;
            if(!ValidObservation(observation))throw new InvalidDataException("本地表现身份错误。");
            Protect(observation.Draw);
            Observations.Add(observation.Id,observation);
            if(row.Scene!=null&&observation.Kind==RecordObservationKind.BattlePresentation)Performances.Add(observation.Id,row.Scene);
        }
        else if(row.Advertised>0)Head=Math.Max(Head,row.Advertised);
        else if(row.Decision!=null)PutDecision(row.Decision);
        else throw new InvalidDataException("空记录批次项。");
    }
}
