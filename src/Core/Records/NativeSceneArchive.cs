using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Foundation.Storage;

namespace Aura.Core.Records;

internal sealed partial class RecordBook
{
    private readonly HashSet<string> savedVisuals=new(StringComparer.Ordinal);
    private string VisualPath(string digest)
    {
        if(digest==null||digest.Length!=64||digest.Any(c=>!(c>='0'&&c<='9'||c>='a'&&c<='f')))throw new ArgumentException("无效的画面原件摘要。");
        return AtomicFileStore.Resolve(directory,"v/"+digest.Substring(0,28)+".v");
    }
    internal string SaveVisual(byte[] bytes)
    {
        if(bytes.Length==0||bytes.Length>48*1024*1024)throw new InvalidDataException("画面原件大小不在支持范围。");
        string digest=AtomicFileStore.Digest(bytes);
        if(savedVisuals.Contains(digest))return digest;
        string path=VisualPath(digest);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var lease=RecordStore.Lock(path);
        if(RecordStore.Exists(path))ReadVisual(digest);
        else AtomicFileStore.Write(path,bytes);
        savedVisuals.Add(digest);return digest;
    }
    internal byte[] ReadVisual(string digest)
    {
        string path=VisualPath(digest);
        using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(f.Length<=0||f.Length>48*1024*1024)throw new InvalidDataException("原生场景媒体文件大小异常。");
        var data=new byte[(int)f.Length];int used=0;
        while(used<data.Length){int count=f.Read(data,used,data.Length-used);if(count==0)throw new EndOfStreamException();used+=count;}
        if(AtomicFileStore.Digest(data)!=digest)throw new InvalidDataException("原生场景媒体的实际摘要不符。");
        return data;
    }
}
internal sealed partial class AdventureRecordService
{
    private sealed partial class Api : IRecordNativeSceneApi
    {
        private byte[] FrameResource(string owner,string record,string observation,string digest,bool image)
        {
            var view=service.store.Resolve(owner,record);var b=view.Book;
            if(!b.Observations.TryGetValue(observation,out var row)||row.Player!=owner||row.Kind!=RecordObservationKind.NativeScene||
                row.AfterSequence>view.Info.LastSequence||row.Scene==null||row.Scene.Version!=1||
                !row.Scene.Pieces.Any(p=>(image?p.Texture:p.Geometry)==digest))
                throw new FileNotFoundException("该本人视角和封存位置没有引用此画面原件。");
            return b.ReadVisual(digest);
        }
        public Result<byte[]> GetOriginalTexturePng(string recordId,string observationId,string sha256)=>
            Query(owner=>FrameResource(owner,recordId,observationId,sha256,true));
        public Result<RecordedVisualGeometry> GetOriginalGeometry(string recordId,string observationId,string sha256)=>
            Query(owner=>RecordJson.Decode<RecordedVisualGeometry>(AtomicFileStore.ReadUtf8(FrameResource(owner,recordId,observationId,sha256,false))));
    }
}
