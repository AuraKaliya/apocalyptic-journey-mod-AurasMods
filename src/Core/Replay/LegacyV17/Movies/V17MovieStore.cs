using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Aura.Core.Api.Records;
using Aura.Core.Records;
using Aura.Core.Replay.LegacyV17.Contract;
using Aura.Foundation.Storage;

namespace Aura.Core.Replay.LegacyV17.Movies;

internal sealed class V17MovieStore
{
    private readonly string root,record,digest,player;
    internal V17MovieStore(string gameData,string record,string digest,string player)
    {root=LegacyRecordPaths.OriginalDirectory(gameData);this.record=record;this.digest=digest;this.player=player;}

    private bool Confirm(ReadOnlySqlite db)
    {
        using var q=db.Query("SELECT document_root,document_payload FROM replay_documents WHERE record_id=? AND document_version=17 AND document_state='Ready'",record);
        if(!q.Next())return false;
        string identity=q.Text(0,64);
        if(!V17Original.Same(identity,digest))throw new InvalidDataException("旧库中同名记录的原件摘要已不同。");
        var envelope=ReplayPayloadV17.Decode<ReplayDocumentEnvelopeV17>(q.Blob(1));
        V17Original.CheckHeader(envelope,record,identity);
        V17Original.RequireOwner(envelope,player,digest);
        return true;
    }
    private string OriginalFile(string media,string stored)
    {
        // The original importer and video exporter both use Media/<recordId>/<job GUID N>.mp4.
        if(string.IsNullOrWhiteSpace(record)||record=="."||record==".."||record.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
           !Guid.TryParseExact(media,"N",out _)||!string.Equals(stored.Replace('\\','/'),"Media/"+record+"/"+media+".mp4",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("旧录像与原记录的媒体目录或作业名不一致。");
        return AtomicFileStore.Resolve(root,stored.Replace('\\','/'));
    }
    private const string Columns="SELECT m.media_id,m.created_utc,m.duration_ms,m.width,m.height,m.frames_per_second,m.file_bytes,m.sha256,m.file_path, "+
        "(SELECT j.profile_id FROM replay_export_jobs j WHERE j.job_id=m.media_id AND j.record_id=m.record_id AND lower(j.output_sha256)=lower(m.sha256)) "+
        "FROM replay_media m WHERE m.record_id=? AND m.media_kind='Video' AND m.media_format='MP4' AND m.media_state='Ready'";
    private (HistoricalReplayMovie Row,string Path) Row(ReadOnlySqlite.Statement q)
    {
        string media=q.Text(0,64),created=q.Text(1,160),hash=q.Text(7,64);
        long duration=q.Integer(2),bytes=q.Integer(6);int width=checked((int)q.Integer(3)),height=checked((int)q.Integer(4));
        if(!double.TryParse(q.Text(5,64),NumberStyles.Float,CultureInfo.InvariantCulture,out var fps)||!double.IsFinite(fps)||fps<=0||
            duration<=0||duration>TimeSpan.MaxValue.Ticks/TimeSpan.TicksPerMillisecond||width<=0||height<=0||bytes<16||!V17Package.Digest(hash))
            throw new InvalidDataException("原登记的时长、画幅、帧率、字节数或摘要无效。");
        string file=OriginalFile(media,q.Text(8,2048));
        var origin = Origin(q.Text(9,100), width, height, fps);
        return(new HistoricalReplayMovie(media,created,duration,width,height,fps,bytes,hash,origin),file);
    }

    internal static HistoricalMovieOrigin Origin(string profile, int width, int height, double fps)
    {
        const string codec = "mp4-mpeg4-aac-bt709.v1";
        if (profile == "mp4-mpeg4-aac-bt709.import.v1") return HistoricalMovieOrigin.NormalizedImport;
        if (profile == codec) return HistoricalMovieOrigin.OriginalExport;

        // Match the original exporter and the tolerance used by its MP4 verifier.
        double rate = Math.Round(fps);
        if ((width, height) is not ((1280, 720) or (1920, 1080)) || rate is < 1 or > 60 || Math.Abs(rate - fps) > .01)
            return HistoricalMovieOrigin.Registered;
        string prefix = FormattableString.Invariant($"{codec}.{width}x{height}.{ReplayDecisionTimelineV17.Profile}.{rate}fps.");
        if (!profile.StartsWith(prefix, StringComparison.Ordinal)) return HistoricalMovieOrigin.Registered;
        return profile.Substring(prefix.Length) is "audio.hud" or "audio.clean" or "silent.hud" or "silent.clean"
            ? HistoricalMovieOrigin.OriginalExport : HistoricalMovieOrigin.Registered;
    }

    internal HistoricalReplayMovieList List()
    {
        var items=new List<HistoricalReplayMovie>();var issues=new List<string>();
        string database=AtomicFileStore.Resolve(root,"MatchRecords.sqlite3");
        if(!File.Exists(database))return new HistoricalReplayMovieList(items,issues);
        using var db=new ReadOnlySqlite(database);
        if(!Confirm(db))return new HistoricalReplayMovieList(items,issues);
        using var q=db.Query(Columns+" ORDER BY created_utc DESC,media_id",record);
        while(q.Next())
        {
            V17ReadCancellation.Check();
            try
            {
                var row=Row(q);
                if(!File.Exists(row.Path)||new FileInfo(row.Path).Length!=row.Row.Bytes)
                    throw new InvalidDataException("本人旧目录中的原 MP4 缺失或字节数不同。");
                items.Add(row.Row);
            }
            catch(Exception ex)when(V17Library.Recoverable(ex)||ex is OverflowException)
            {issues.Add("录像行 "+(items.Count+issues.Count+1).ToString(CultureInfo.InvariantCulture)+"　"+ex.GetBaseException().Message);}
        }
        return new HistoricalReplayMovieList(items,issues);
    }

    internal FileStream Open(HistoricalReplayMovie choice)
    {
        string database=AtomicFileStore.Resolve(root,"MatchRecords.sqlite3");
        using var db=new ReadOnlySqlite(database);
        if(!Confirm(db))throw new InvalidDataException("原记录与本人录像的关联已失效。");
        using var q=db.Query(Columns+" AND media_id=?",record,choice.Id);
        if(!q.Next())throw new InvalidDataException("原录像记录已经撤回或改版。");
        var (now,path)=Row(q);
        if(!V17Original.Same(now.Sha256,choice.Sha256)||now.Bytes!=choice.Bytes||now.Width!=choice.Width||now.Height!=choice.Height||
           now.DurationMilliseconds!=choice.DurationMilliseconds||now.FramesPerSecond!=choice.FramesPerSecond||now.CreatedUtc!=choice.CreatedUtc||now.Origin!=choice.Origin)
            throw new InvalidDataException("所选的原录像已经更换，请重新读取。");
        var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,128*1024,FileOptions.SequentialScan);
        try
        {
            if(source.Length!=choice.Bytes)throw new InvalidDataException("原录像的字节数已变。");
            using var sha=SHA256.Create();
            var buffer=new byte[128*1024];int count;
            while((count=source.Read(buffer,0,buffer.Length))!=0)
            {V17ReadCancellation.Check();sha.TransformBlock(buffer,0,count,buffer,0);}
            sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
            if(!V17Original.Same(BitConverter.ToString(sha.Hash!).Replace("-",""),choice.Sha256))
                throw new InvalidDataException("原录像的完整 SHA-256 与旧库不符。");
            V17MovieBox.Check(source);source.Position=0;
            return source;
        }
        catch{source.Dispose();throw;}
    }
}
