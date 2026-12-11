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
    internal Replay.StructuredTrack FreezePresentation(string owner,string record,long through,IReadOnlyList<RecordObservation> observations)
    {
        var view=store.Resolve(owner,record);
        if(!core.HasLocalPlayer||core.LocalPlayer.Id!=owner||view.Info.Perspective!=owner||through>view.Info.LastSequence)
            throw new InvalidDataException("战场表现的视角或封存位置不匹配。");
        var rows=new List<(RecordObservation,SceneCommit)>();
        foreach(var row in observations)
            if(row.Kind==RecordObservationKind.BattlePresentation&&row.Player==owner&&row.AfterSequence<=through&&
                view.Book.Observations.TryGetValue(row.Id,out var original)&&original.AfterSequence==row.AfterSequence&&
                original.BattleId==row.BattleId&&view.Book.Performances.TryGetValue(original.Id,out var data))
                rows.Add((original,data));
        return new Replay.StructuredTrack(rows,PresentationMedia,core.Runtime,RecordContent);
    }
    internal Func<string,byte[]> FreezeSceneFiles(string owner,string record,long through,IReadOnlyList<RecordObservation> observations)
    {
        var original=store.Resolve(owner,record);
        if(original.Info.Perspective!=owner||through>original.Info.LastSequence)throw new InvalidDataException("原录像视角或封存位置不匹配。");
        var references=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in observations)
        {
            if(row.Kind!=RecordObservationKind.NativeScene||row.Scene==null||row.AfterSequence>through||row.Player!=owner)continue;
            if(!original.Book.Observations.TryGetValue(row.Id,out var source)||source.Player!=owner||source.AfterSequence!=row.AfterSequence||
                source.BattleId!=row.BattleId||source.Scene==null||source.Kind!=RecordObservationKind.NativeScene)continue;
            foreach(var part in source.Scene.Pieces){references.Add(part.Geometry);references.Add(part.Texture);}
        }
        var book=original.Book;
        return key=>references.Contains(key)?book.ReadVisual(key):throw new InvalidDataException("当前录像视角没有引用该画面原件。");
    }
    private sealed partial class Api : IRecordNativeSceneApi
    {
        private byte[] FrameResource(string owner,string record,string observation,string digest,bool image)
        {
            var view=service.store.Resolve(owner,record);var b=view.Book;
            if(!b.Observations.TryGetValue(observation,out var row)||row.Player!=owner||row.Kind!=RecordObservationKind.NativeScene||
                row.AfterSequence>view.Info.LastSequence||row.Scene==null||row.Scene.Version is not (1 or 2)||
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
