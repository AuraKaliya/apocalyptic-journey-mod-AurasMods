using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using static Aura.Core.Workshop.LegacyEditor.LegacyEditorJson;

namespace Aura.Core.Workshop.LegacyEditor;

/// <summary>The archive indexes six independently deduplicated JSON strings per snapshot.</summary>
internal sealed class LegacyHistoryArchive
{
    internal const int CompressedLimit = 16 * 1024 * 1024;
    internal const int Base64Limit = (CompressedLimit + 2) / 3 * 4;
    private const int ExpandedLimit = 128 * 1024 * 1024;
    private readonly string[] values;
    // Attributes including 2048 migration notes, nodes with all numeric fields, original five-field
    // edges, group names, collapsed IDs, and the four-field artwork object. Cache one generation
    // per key so a long undo stack does not pin every intermediate token tree.
    private static readonly int[] PartLimits = { 2080, 1024 * 96 + 2, 4096 * 12 + 2, 128 * 6 + 2, 128 + 2, 10 };
    private readonly (int Index,JToken? Value)[] last = new (int,JToken?)[6];

    internal int[] Current { get; }
    internal int[] Baseline { get; }
    internal IReadOnlyList<int[]> Undo { get; }
    internal IReadOnlyList<int[]> Redo { get; }

    private LegacyHistoryArchive(JObject json)
    {
        var version = Integer(json["Version"],"历史版本");
        if (version!=1) throw new NotSupportedException("不支持旧编辑历史版本 " + version + "。");
        if (json["Values"] is not JArray strings || strings.Count>492) throw Bad("历史共享字段表");
        values=strings.Select(item=>String(item,ExpandedLimit,"历史共享字段")).ToArray();
        Current=Indices(json["Current"]); Baseline=Indices(json["Baseline"]);
        if (json["Undo"] is not JArray undo || json["Redo"] is not JArray redo || undo.Count+redo.Count>40) throw Bad("撤销或重做栈");
        Undo=undo.Select(Indices).ToArray(); Redo=redo.Select(Indices).ToArray();
    }

    private int[] Indices(JToken? value)
    {
        if (value is not JArray vector || vector.Count!=6) throw Bad("历史快照须引用六份字段");
        return vector.Select(v=>{
            long index=Integer(v,"历史字段下标");
            return index>=0 && index<values.Length ? (int)index : throw Bad("历史字段下标越界");
        }).ToArray();
    }

    internal JToken[] Parts(int[] indices)
    {
        var parts=new JToken[PartLimits.Length];
        for(int i=0;i<parts.Length;i++)
        {
            int index=indices[i];
            var previous=last[i];
            if(previous.Index==index && previous.Value!=null)parts[i]=previous.Value;
            else
            {
                parts[i]=Parse(values[index],80,PartLimits[i]);
                last[i]=(index,parts[i]);
            }
        }
        return parts;
    }

    internal static LegacyHistoryArchive Read(string encoded,CancellationToken stop)
    {
        if (encoded.Length>Base64Limit) throw Bad("历史超过 16 MiB 压缩上限");
        byte[] compressed=Convert.FromBase64String(encoded);
        if (compressed.Length<18 || compressed.Length>CompressedLimit) throw Bad("历史 gzip 长度");
        using var source=new MemoryStream(compressed,false);
        using var zip=new GZipStream(source,CompressionMode.Decompress);
        using var bounded=new HistoryStream(zip,stop);
        using var reader=new StreamReader(bounded,Utf8,false,8192,true);
        var archive=Object(Parse(reader,16,ArchiveTokens),"历史归档");
        uint Tail(int at) => (uint)(compressed[at] | compressed[at+1]<<8 | compressed[at+2]<<16 | compressed[at+3]<<24);
        if (Tail(compressed.Length-4)!=(uint)bounded.BytesRead || Tail(compressed.Length-8)!=bounded.Crc)
            throw Bad("历史 gzip 校验和或原长度不同");
        return new LegacyHistoryArchive(archive);
    }

    // A truncated gzip may yield a full JSON body on some Unity Mono versions. Verify its footer independently.
    private sealed class HistoryStream : Stream
    {
        private static readonly uint[] Table=BuildTable();
        private readonly Stream unpacked;
        private readonly CancellationToken stop;
        private uint crc=uint.MaxValue;
        internal long BytesRead {get; private set;}
        internal uint Crc=>~crc;
        internal HistoryStream(Stream stream,CancellationToken stop){unpacked=stream;this.stop=stop;}
        private static uint[] BuildTable()
        {
            var table=new uint[256];
            for(int n=0;n<table.Length;n++)
            {
                uint value=(uint)n;
                for(int bit=0;bit<8;bit++)value=(value>>1)^((value&1)==0?0u:0xEDB88320u);
                table[n]=value;
            }
            return table;
        }
        public override int Read(byte[] buffer,int offset,int count)
        {
            stop.ThrowIfCancellationRequested();
            int read=unpacked.Read(buffer,offset,count);
            if (BytesRead+read>ExpandedLimit) throw Bad("历史超过 128 MiB 展开上限");
            BytesRead+=read;
            for(int i=offset;i<offset+read;i++) crc=(crc>>8)^Table[(crc^buffer[i])&255];
            return read;
        }
        public override bool CanRead=>true;
        public override bool CanSeek=>false;
        public override bool CanWrite=>false;
        public override long Length=>throw new NotSupportedException();
        public override long Position {get=>BytesRead;set=>throw new NotSupportedException();}
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override void Flush() {}
    }
}
