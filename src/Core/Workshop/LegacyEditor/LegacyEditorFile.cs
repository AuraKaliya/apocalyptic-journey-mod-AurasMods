using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop.Graph;
using Newtonsoft.Json.Linq;
using static Aura.Core.Workshop.LegacyEditor.LegacyEditorJson;

namespace Aura.Core.Workshop.LegacyEditor;

internal static class LegacyEditorFile
{
    private const int OriginalDocumentLimit=12*1024*1024;
    // The owner file also contains an escaped document, a base64 history and the original pending input buffers.
    private const long SourceLimit=224L*1024*1024;
    internal static LegacyCardEditorSession Read(string path,OwnerRef author, CancellationToken stop)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,32768,FileOptions.SequentialScan);
        if(stream.Length>SourceLimit)throw Bad("文件超过旧编辑器各字段合计的容量");
        string digest;
        using(var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var block=new byte[128*1024];
            int count;
            while((count=stream.Read(block,0,block.Length))>0){stop.ThrowIfCancellationRequested();hash.AppendData(block,0,count);}
            digest=BitConverter.ToString(hash.GetHashAndReset()).Replace("-","").ToLowerInvariant();
        }
        stream.Position=0;
        using var reader=new SourceReader(stream,stop);
        var root=Object(Parse(reader,80,EditorTokens),"编辑状态");
        stop.ThrowIfCancellationRequested();
        long sourceRevision=0;
        if(root["data"]!=null || root["authorityId"]!=null || root["updatedBy"]!=null || root["revision"]!=null)
        {
            Version(root,"schemaVersion",1);
            sourceRevision=Integer(root["revision"],"来源修订");
            if(sourceRevision<=0 || String(root["authorityId"],80,"原写入者")!="AuraToolsExp" ||
                String(root["updatedBy"],80,"原更新者")!="AuraToolsExp" ||
                !DateTime.TryParseExact(String(root["updatedUtc"],64,"原写入时间"),"O",CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,out var utc) || utc.Kind!=DateTimeKind.Utc)throw Bad("旧工坊原写入者或原修订");
            root=Object(root["data"],"旧工坊外信封");
        }
        if(root.Property("Document")==null && root.Property("History")==null)throw Bad("没有旧编辑器的 Document 或 History");
        Version(root,"SchemaVersion",1);
        var view=View(root);
        view.PixelRgba=WorkshopService.LegacyPixelColor(view.PixelColor);
        string history=Text(root,"History",LegacyHistoryArchive.Base64Limit);
        if(root["Document"]==null||root["Document"]!.Type==JTokenType.Null)
        {
            if(history.Length!=0 || view.PendingInputs.Count!=0)throw Bad("空会话含编辑历史或待提交字段");
            return new LegacyCardEditorSession(author,digest,sourceRevision,"",0,null,null,
                Array.Empty<WorkContent>(),Array.Empty<WorkContent>(),view);
        }
        string text=String(root["Document"],OriginalDocumentLimit,"作品");
        if(Utf8.GetByteCount(text)>OriginalDocumentLimit)throw Bad("原作品超过 12 MiB");
        var document=Object(Parse(text,80),"作品");
        if(String(document["Format"],100,"作品格式")!="AuraTools.CustomCard")throw Bad("作品格式");
        long schema=Integer(document["SchemaVersion"],"作品版本");
        if(schema<1 || schema>5)throw new NotSupportedException("不支持旧作品结构 "+schema+"。");
        string id=String(document["Id"],100,"原作品 ID");
        long revision=document["Revision"]==null ? 0 : Integer(document["Revision"],"原作品修订");
        if(revision<0)throw Bad("负数作品修订");
        if(document["Graph"] is JObject graph)
        {
            view.HasGraphView=Flag(graph,"HasView");
            view.GraphZoom=Coordinate(graph,"Zoom",1);
            view.GraphPanX=Coordinate(graph,"PanX",24);view.GraphPanY=Coordinate(graph,"PanY",24);
            view.CanApplyGraphView=view.HasGraphView && schema>=3 &&
                (schema>=4 || graph["Nodes"] is JArray oldNodes && oldNodes.OfType<JObject>().All(n=>n["Version"]!=null && Integer(n["Version"],"节点版本")>=2));
        }
        var current=LegacyWorkshopBlueprint.ReadDocument((JObject)document.DeepClone());
        if(history.Length==0)return new LegacyCardEditorSession(author,digest,sourceRevision,id,revision,current,
            LegacyWorkshopBlueprint.ReadDocument((JObject)document.DeepClone()),Array.Empty<WorkContent>(),Array.Empty<WorkContent>(),view);
        if(schema==1)throw new NotSupportedException("最早的规则作品使用 Rules 保存逻辑，所附六段节点历史没有可核对的同版原图。");
        var archive=LegacyHistoryArchive.Read(history,stop);
        var snapshots=new LegacyEditorSnapshots(document);
        snapshots.VerifyCurrent(archive.Parts(archive.Current));
        WorkContent Restore(int[] indices)
        {stop.ThrowIfCancellationRequested();return snapshots.Convert(archive.Parts(indices));}
        return new LegacyCardEditorSession(author,digest,sourceRevision,id,revision,current,Restore(archive.Baseline),
            Array.AsReadOnly(archive.Undo.Select(Restore).ToArray()),Array.AsReadOnly(archive.Redo.Select(Restore).ToArray()),view);
    }

    private sealed class SourceReader : StreamReader
    {
        private readonly CancellationToken stop;

        internal SourceReader(Stream source,CancellationToken stop) : base(source,Utf8,true,32768,true)
        {
            this.stop=stop;
        }

        public override int Read(char[] buffer,int index,int count)
        {
            stop.ThrowIfCancellationRequested();
            return base.Read(buffer,index,count);
        }
    }

    private static void Version(JObject obj,string key,int fallback)
    {
        long value=obj[key]==null ? fallback : Integer(obj[key],key);
        if(value!=1)throw new NotSupportedException("不支持旧编辑记录 "+key+" 版本 "+value+"。");
    }
}
