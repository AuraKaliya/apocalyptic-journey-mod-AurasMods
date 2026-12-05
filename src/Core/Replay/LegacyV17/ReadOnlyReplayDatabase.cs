using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;
using Aura.Foundation.Storage;

namespace Aura.Core.Replay.LegacyV17;

/// <summary>Only the original Windows SQLite file and its declared V17 tables are read. All rows in one playback request use one SQLite snapshot.</summary>
internal sealed class ReadOnlyReplayDatabase:IDisposable
{
    private readonly string root;
    private readonly ReadOnlySqlite db;
    internal ReadOnlyReplayDatabase(string root){this.root=root;db=new ReadOnlySqlite(AtomicFileStore.Resolve(root,"MatchRecords.sqlite3"));}
    internal IEnumerable<(string Id,string Root,Func<byte[]> Header)> Headers()
    {
        using var rows=db.Query("SELECT record_id,document_root,document_payload FROM replay_documents WHERE document_version=17 AND document_state='Ready' ORDER BY record_id");
        while(rows.Next())yield return(rows.Text(0),rows.Text(1),()=>rows.Blob(2));
    }
    internal ReplayDocumentV17 ReadDocument(string id,string expected,string player)
    {
        ReplayDocumentEnvelopeV17 document;
        using(var row=db.Query("SELECT document_root,document_payload FROM replay_documents WHERE record_id=? AND document_version=17 AND document_state='Ready'",id))
        {
            if(!row.Next())throw new InvalidDataException("原数据库中这份封存记录已不存在。");
            document=ReplayPayloadV17.Decode<ReplayDocumentEnvelopeV17>(row.Blob(1));
            V17Original.CheckHeader(document,id,row.Text(0));V17Original.RequireOwner(document,player,expected);
        }
        var doc=document.Document;
        doc.TruthEvents=ReadLane(id,true);doc.PresentationEvents=ReadLane(id,false);
        doc.TruthCheckpoints=Points<ReplayTruthCheckpointV17>(id,true,p=>p.CheckpointSha256,p=>p.EventSequence,p=>p.TimeTicks);
        doc.PresentationCheckpoints=Points<ReplayPresentationCheckpointV17>(id,false,p=>p.CheckpointSha256,p=>p.EventSequence,p=>p.TimeTicks);
        V17Original.ReadAssets(doc,asset=>
        {
            string file=AtomicFileStore.Resolve(root,"Attachments/"+asset.Sha256.ToLowerInvariant()+asset.Extension.ToLowerInvariant());
            if(!File.Exists(file)||new FileInfo(file).Length!=asset.ByteLength)throw new InvalidDataException("原数据库附件缺失或长度已变 "+asset.Sha256);
            using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length!=asset.ByteLength)throw new InvalidDataException("旧附件在读取前发生变化。");
            var bytes=new byte[checked((int)input.Length)];
            for(int at=0;at<bytes.Length;){int read=input.Read(bytes,at,bytes.Length-at);if(read==0)throw new EndOfStreamException();at+=read;}
            return bytes;
        });
        return V17Original.Verify(document);
    }
    private List<T> Points<T>(string id,bool truth,Func<T,string> hash,Func<T,long> sequence,Func<T,long> time)
    {
        string table=truth?"replay_truth_checkpoints":"replay_presentation_checkpoints";
        using var rows=db.Query("SELECT event_sequence,time_ticks,sha256,payload FROM "+table+" WHERE record_id=? ORDER BY event_sequence",id);
        var result=new List<T>();
        while(rows.Next())
        {
            V17ReadCancellation.Check();
            if(result.Count>=ReplayLimitsV17.MaximumCheckpoints)throw new InvalidDataException("原检查点数目超限。");
            var item=ReplayPayloadV17.Decode<T>(rows.Blob(3));
            if(sequence(item)!=rows.Integer(0)||time(item)!=rows.Integer(1)||!V17Original.Same(hash(item),rows.Text(2)))throw new InvalidDataException("原检查点与旧数据库索引不同。");
            result.Add(item);
        }
        return result;
    }
    private List<ReplayJournalEventV17> ReadLane(string id,bool truth)
    {
        string table=truth?"replay_truth_chunks":"replay_presentation_chunks",lane=truth?ReplayJournalLanesV17.Truth:ReplayJournalLanesV17.Presentation;
        IEnumerable<ReplayJournalChunkV17> Chunks()
        {
            using var q=db.Query("SELECT chunk_index,first_sequence,last_sequence,first_time_ticks,last_time_ticks,previous_chunk_sha256,sha256,payload FROM "+
                table+" WHERE record_id=? ORDER BY chunk_index",id);
            while(q.Next())yield return new ReplayJournalChunkV17{Lane=lane,ChunkIndex=checked((int)q.Integer(0)),FirstSequence=q.Integer(1),LastSequence=q.Integer(2),
                FirstTimeTicks=q.Integer(3),LastTimeTicks=q.Integer(4),PreviousChunkSha256=q.Text(5),Sha256=q.Text(6),Payload=q.Blob(7)};
        }
        return ReplayJournalChunkerV17.Decode(lane,Chunks()).ToList();
    }
    public void Dispose()=>db.Dispose();
}
