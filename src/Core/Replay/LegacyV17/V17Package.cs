using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Replay.LegacyV17;

internal sealed class V17Package:IDisposable
{
    private const long MaxPackage=2L*1024*1024*1024;
    private const int MaxEntry=512*1024*1024;
    private readonly ZipArchive archive;
    private readonly Dictionary<string,ZipArchiveEntry> entries=new(StringComparer.Ordinal);
    private readonly Dictionary<string,ReplayPackageEntryV17> manifestRows;
    internal ReplayPackageManifestV17 Manifest {get;}

    internal V17Package(string path)
    {
        var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try
        {
            if(stream.Length<1||stream.Length>MaxPackage)throw new InvalidDataException("旧回放包超过原格式容量。");
            archive=new ZipArchive(stream,ZipArchiveMode.Read);
            if(archive.Entries.Count is <1 or >12000)throw new InvalidDataException("旧回放包条目数无效。");
            long size=0;
            foreach(var entry in archive.Entries)
            {
                if(!entries.TryAdd(entry.FullName,entry)||entry.Length<0||entry.Length>MaxEntry||checked(size+=entry.Length)>MaxPackage)
                    throw new InvalidDataException("旧回放包含重复条目或超过原格式容量。");
            }
            Manifest=ReplayCanonicalJsonV17.DeserializeStrict<ReplayPackageManifestV17>(AtomicFileStore.ReadUtf8(ReadRaw("manifest.json")));
            if(Manifest.Format!="AuraTools.MatchReplay"||Manifest.PackageVersion!=17||Manifest.DocumentVersion!=17||
                Manifest.Entries==null||!Digest(Manifest.DocumentRoot)||!Digest(Manifest.TruthRoot)||!Digest(Manifest.PresentationRoot))
                throw new InvalidDataException("无法读取这个版本的回放清单。");
            manifestRows=new Dictionary<string,ReplayPackageEntryV17>(StringComparer.Ordinal);
            foreach(var row in Manifest.Entries)
            {
                if(row==null||!ValidEntry(row)||!manifestRows.TryAdd(row.Path,row)||!entries.TryGetValue(row.Path,out var actual)||actual.Length!=row.ByteLength)
                    throw new InvalidDataException("旧回放清单路径、身份或长度无效。");
            }
            if(manifestRows.Count!=entries.Count-1||!manifestRows.ContainsKey("document.json.gz")||!manifestRows.ContainsKey("analysis/summary.json.gz"))
                throw new InvalidDataException("旧回放包的附件与清单不一致。");
        }
        catch{stream.Dispose();throw;}
    }
    internal static bool Digest(string? s)=>s!=null&&s.Length==64&&s.All(c=>(c>='a'&&c<='f')||(c>='A'&&c<='F')||(c>='0'&&c<='9'));
    private static bool ValidEntry(ReplayPackageEntryV17 r)
    {
        if(r.ByteLength<0||r.ByteLength>MaxEntry||!Digest(r.Sha256)||string.IsNullOrEmpty(r.Path))return false;
        if(r.Kind=="Document")return r.Path=="document.json.gz";
        if(r.Kind=="Analysis")return r.Path=="analysis/summary.json.gz";
        if(r.Kind=="Asset")return r.Path.Length==75&&r.Path.StartsWith("assets/",StringComparison.Ordinal)&&Digest(r.Path.Substring(7,64))&&
            r.Path.Substring(71) is ".png" or ".wav";
        string prefix=r.Kind switch{"TruthChunk"=>"timeline/truth/","PresentationChunk"=>"timeline/presentation/",
            "TruthCheckpoint"=>"checkpoints/truth/","PresentationCheckpoint"=>"checkpoints/presentation/",_=>""};
        return prefix.Length>0&&r.Path.StartsWith(prefix,StringComparison.Ordinal)&&r.Path.Length==prefix.Length+14&&
            r.Path.EndsWith(".json.gz",StringComparison.Ordinal)&&r.Path.Substring(prefix.Length,6).All(c=>c>='0'&&c<='9');
    }
    private byte[] ReadRaw(string key)
    {
        V17ReadCancellation.Check();
        if(!entries.TryGetValue(key,out var entry))throw new InvalidDataException("缺少原清单或索引。");
        using var input=entry.Open();
        int count=checked((int)entry.Length);var data=new byte[count];
        int at=0;while(at<count){V17ReadCancellation.Check();int read=input.Read(data,at,Math.Min(65536,count-at));if(read==0)throw new EndOfStreamException("回放附件提前结束。");at+=read;}
        if(input.ReadByte()!=-1)throw new InvalidDataException("回放附件实际长度超过目录。");
        return data;
    }
    private byte[] Read(string path)
    {
        var bytes=ReadRaw(path);
        if(!string.Equals(AtomicFileStore.Digest(bytes),manifestRows[path].Sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("旧回放条目摘要错误 "+path);
        return bytes;
    }
    internal ReplayDocumentEnvelopeV17 Header()
    {
        var envelope=ReplayPayloadV17.Decode<ReplayDocumentEnvelopeV17>(Read("document.json.gz"));
        var header=V17Original.CheckHeader(envelope,Manifest.RecordId,Manifest.DocumentRoot);
        if(!V17Original.Same(header.TruthRoot,Manifest.TruthRoot)||!V17Original.Same(header.PresentationRoot,Manifest.PresentationRoot))
            throw new InvalidDataException("旧回放清单的时间线根与原文档不一致。");
        return envelope;
    }
    private IEnumerable<T> Rows<T>(string kind)
    {
        int index=0;
        foreach(var row in manifestRows.Values.Where(i=>i.Kind==kind).OrderBy(i=>i.Path,StringComparer.Ordinal))
        {
            string name=Path.GetFileName(row.Path);
            if(!name.StartsWith(index++.ToString("D6",CultureInfo.InvariantCulture)+".",StringComparison.Ordinal))
                throw new InvalidDataException("旧回放索引不连续 "+row.Path);
            yield return ReplayPayloadV17.Decode<T>(Read(row.Path));
        }
    }
    internal ReplayDocumentV17 ReadDocument(string player,string expected)
    {
        var envelope=Header();V17Original.RequireOwner(envelope,player,expected);
        var doc=envelope.Document;
        var truth=Rows<ReplayJournalChunkV17>("TruthChunk");var presentation=Rows<ReplayJournalChunkV17>("PresentationChunk");
        doc.TruthEvents=ReplayJournalChunkerV17.Decode(ReplayJournalLanesV17.Truth,truth).ToList();
        doc.PresentationEvents=ReplayJournalChunkerV17.Decode(ReplayJournalLanesV17.Presentation,presentation).ToList();
        doc.TruthCheckpoints=Rows<ReplayTruthCheckpointV17>("TruthCheckpoint").ToList();
        doc.PresentationCheckpoints=Rows<ReplayPresentationCheckpointV17>("PresentationCheckpoint").ToList();
        var paths=new HashSet<string>(manifestRows.Values.Where(r=>r.Kind=="Asset").Select(r=>r.Path),StringComparer.Ordinal);
        V17Original.ReadAssets(doc,asset=>
        {
            string path="assets/"+asset.Sha256.ToLowerInvariant()+asset.Extension.ToLowerInvariant();
            if(!paths.Remove(path))throw new InvalidDataException("旧文档声明的原附件缺失或重复。");
            return Read(path);
        });
        if(paths.Count!=0)throw new InvalidDataException("旧回放包含文档未引用的附件。");
        var analysis=ReplayPayloadV17.Decode<JObject>(Read("analysis/summary.json.gz"));
        string? summary=(string?)analysis["RecordId"];
        if(!string.IsNullOrEmpty(summary)&&summary!=doc.Header.RecordId)throw new InvalidDataException("旧分析摘要属于另一场战斗。");
        return V17Original.Verify(envelope);
    }
    public void Dispose()=>archive.Dispose();
}
