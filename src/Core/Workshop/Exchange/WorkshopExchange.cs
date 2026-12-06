using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Workshop.Graph;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed class SourceFile
    {
        internal readonly Api Binding;
        internal readonly OwnerRef Player;
        internal readonly long Generation;
        internal readonly string Digest;
        internal SourceFile(Api binding,OwnerRef player,long generation,string digest)
        {Binding=binding;Player=player;Generation=generation;Digest=digest;}
    }
    private sealed class Entry
    {
        internal string Id="",Name="",Reason="";
        internal WorkKind Kind=WorkKind.Card;
        internal PublishedResourceRef? Reference;
        internal WorkContent? Body;
        internal WorkImportRow Row(int index)=>new WorkImportRow(index,Id,Name,Kind,Reason,Reference);
    }
    private sealed partial class Api:IWorkshopExchangeApi
    {
        public Result<string> CurrentStatusSource(string statusId)=>Run(false,()=>
            !string.IsNullOrWhiteSpace(statusId)&&statusId.Length<=200&&owner.StatusSource(statusId) is string stamp?
            Result<string>.Success(stamp):Result<string>.Failure(CoreErrorCode.SourceUnavailable,"原状态表或其当前实现不可用。"));
        private bool Current(WorkImportFile? selected)=>selected?.Original is SourceFile original&&ReferenceEquals(original.Binding,this)&&
            access.HasLocalPlayer&&access.LocalPlayer.Equals(original.Player)&&owner.exchangeGeneration==original.Generation&&original.Digest==selected.Sha256;
        public Result<IDisposable> ChooseWorkFile(Action<Result<WorkImportFile>> completed)=>
            Pick("打开作品或旧设计稿库","作品 JSON\0*.json\0\0","",()=>access.HasLocalPlayer?Result<Unit>.Success(Unit.Value):
                Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"需要本机作者档案。"),path=>{using var input=File.OpenRead(path);return Inspect(input);},completed);
        public Result<WorkImportFile> InspectWorkFile(byte[] original)=>Run(true,()=>
        {
            if(original==null||!access.HasLocalPlayer)return Result<WorkImportFile>.Failure(CoreErrorCode.InvalidInput,"需要作品字节和本机作者档案。");
            using var stream=new MemoryStream(original,false);return Inspect(stream);
        });
        private Result<WorkImportFile> Inspect(Stream input)
        {
            var file=WorkshopExchangeFiles.Store(owner.importRoot,access.Provider.Value,access.LocalPlayer.Id,input,".json");
            using var kept=WorkshopExchangeFiles.Read(owner.importRoot,access.Provider.Value,access.LocalPlayer.Id,file.Hash);
            List<Entry> entries;
            try{entries=Parse(kept,-1);}
            catch(Exception e)when(Recoverable(e))
            {entries=new List<Entry>{new Entry{Reason=Brief(e.GetBaseException().Message,384)}};}
            return Result<WorkImportFile>.Success(new WorkImportFile(file.Hash,Array.AsReadOnly(entries.Select((e,i)=>e.Row(i)).ToArray()),
                new SourceFile(this,access.LocalPlayer,owner.exchangeGeneration,file.Hash)));
        }
        public Result<WorkDraft> ImportWork(WorkImportFile selected,int index,string localId)=>Run(true,()=>
        {
            if(!Current(selected))return Result<WorkDraft>.Failure(CoreErrorCode.NotAuthorized,"原文件选择或作者已更换。");
            if(index<0||index>=selected.Rows.Count||!CatalogRules.Identifier(localId))
                return Result<WorkDraft>.Failure(CoreErrorCode.InvalidInput,"请选择原作品与有效的新草稿 ID。");
            if(selected.Rows[index].Issue.Length>0)return Result<WorkDraft>.Failure(CoreErrorCode.InvalidInput,selected.Rows[index].Issue);
            using var input=WorkshopExchangeFiles.Read(owner.importRoot,access.Provider.Value,access.LocalPlayer.Id,selected.Sha256);
            var entries=Parse(input,index);
            if(index>=entries.Count||entries[index].Reason.Length>0||entries[index].Body is not WorkContent body)
                return Result<WorkDraft>.Failure(CoreErrorCode.InvalidInput,index<entries.Count?entries[index].Reason:"原库槽位已经变化。");
            var entry=entries[index];var id=WorkFormat.Id(access.Provider,access.LocalPlayer,entry.Kind,localId);
            var proof=new JObject{["sha256"]=selected.Sha256,["index"]=index,["sourceId"]=entry.Id,
                ["sourceRelease"]=entry.Reference is PublishedResourceRef release?WorkFormat.Reference(release):null};
            var opened=owner.files.Open(WorkshopFiles.Draft,id.LocalId);
            if(opened.IsSuccess)
            {
                using var doc=opened.Value;
                var existing=ReadDraft(doc,id,entry.Kind,localId);
                if(!existing.IsSuccess)return existing;
                if(!JToken.DeepEquals(doc.Data["import"],proof))
                    return Result<WorkDraft>.Failure(CoreErrorCode.Conflict,"已有同 ID 草稿。更换导入 ID 可保留两份作品。");
                return existing;
            }
            if(!WorkshopFiles.Missing(opened.Error))return Result<WorkDraft>.Failure(opened.Error);
            // A never-saved workspace can own this ID without a draft or an index entry.
            // Hold the same writer as OpenEditor until the new draft and its proof are durable.
            var editor = owner.files.Open(WorkshopFiles.Editor, id.LocalId, true, new JObject());
            if (!editor.IsSuccess) return Result<WorkDraft>.Failure(editor.Error);
            using var workspace = editor.Value;
            if (workspace.Revision.Value > 0 && (bool?)workspace.Data["active"] != false)
                return Result<WorkDraft>.Failure(CoreErrorCode.Conflict, "此 ID 已有编辑记录。请继续原工作区或换一个导入 ID。");
            return owner.SaveDraft(access, new WorkDraft(entry.Kind, localId, id, new Revision(0), body), import: proof);
        });
        public Result<string> ExportOriginal(WorkImportFile selected)=>Run(true,()=>Current(selected)?Original(selected.Sha256):
            Result<string>.Failure(CoreErrorCode.NotAuthorized,"原选择已失效。"));
        public Result<string> ExportImportedOriginal(WorkDraft draft)=>Run(true,()=>
        {
            var guard=owner.CheckDraft(access,draft);if(!guard.IsSuccess)return Result<string>.Failure(guard.Error);
            var open=owner.files.Open(WorkshopFiles.Draft,draft.Resource.LocalId);
            if(!open.IsSuccess)return Result<string>.Failure(open.Error);
            using var doc=open.Value;var actual=ReadDraft(doc,draft.Resource,draft.Kind,draft.LocalId);
            if(!actual.IsSuccess)return Result<string>.Failure(actual.Error);
            if(doc.Data["import"] is not JObject proof)return Result<string>.Failure(CoreErrorCode.SourceUnavailable,"此草稿没有导入原件。");
            return Original(WorkFormat.RequiredText(proof,"sha256"));
        });
        private Result<string> Original(string digest)
        {
            using var input=WorkshopExchangeFiles.Read(owner.importRoot,access.Provider.Value,access.LocalPlayer.Id,digest);
            string path=WorkshopExchangeFiles.Store(owner.exportRoot,access.Provider.Value,access.LocalPlayer.Id,input,".original.json").Path;
            return Result<string>.Success(path);
        }
        public Result<string> ExportDraft(WorkDraft draft)=>Run(true,()=>
        {
            var guard=owner.CheckDraft(access,draft);if(!guard.IsSuccess)return Result<string>.Failure(guard.Error);
            var body=WorkFormat.WriteContent(draft.Content);byte[] signed=WorkFormat.Encode(body);
            WorkFormat.ReadContent(body,draft.Kind);
            var value=new JObject{["format"]="Aura.Workshop.File",["version"]=1,["edition"]="draft",["kind"]=draft.Kind.ToString(),
                ["local"]=draft.LocalId,["revision"]=draft.Revision.Value,["source"]=draft.Resource.ToString(),["sha256"]=AtomicFileStore.Digest(signed),["content"]=body};
            return Portable(value);
        });
        public Result<string> ExportRelease(PublishedResourceRef release)=>Run(true,()=>
        {
            if(!access.HasLocalPlayer)return Result<string>.Failure(CoreErrorCode.NotAuthorized,"需要本机作者档案。");
            var resource=owner.resources.ResolveResource(release,owner.storage.Runtime);
            if(!resource.IsSuccess)return Result<string>.Failure(resource.Error);
            if(!WorkFormat.IsWork(resource.Value)||resource.Value.ByteLength>WorkFormat.MaxBytes)
                return Result<string>.Failure(CoreErrorCode.InvalidInput,"所选资源不是受管发布作品。");
            var bytes=owner.resources.ReadPublished(release,owner.storage.Runtime);if(!bytes.IsSuccess)return Result<string>.Failure(bytes.Error);
            if(AtomicFileStore.Digest(bytes.Value)!=release.Sha256)return Result<string>.Failure(CoreErrorCode.Conflict,"发布原件摘要不符。");
            return Portable(new JObject{["format"]="Aura.Workshop.File",["version"]=1,["edition"]="release",["release"]=WorkFormat.Reference(release),
                ["bytes"]=Convert.ToBase64String(bytes.Value)});
        });
        private Result<string> Portable(JObject outer)
        {
            using var bytes=new MemoryStream(AtomicFileStore.Utf8(outer.ToString(Formatting.None)),false);
            return Result<string>.Success(WorkshopExchangeFiles.Store(owner.exportRoot,access.Provider.Value,access.LocalPlayer.Id,bytes,".aurawork.json").Path);
        }
    }
    private static List<Entry> Parse(Stream input,int keep)
    {
        var entries=new List<Entry>();
        void Add(int i,JToken? token,string? error=null)
        {
            if(i!=entries.Count)throw new InvalidDataException("作品文件含多个库清单。");
            var entry=new Entry();
            if (keep >= 0 && i != keep)
            {
                entries.Add(entry);
                return;
            }
            try
            {
                if(token is not JObject row)throw new InvalidDataException(error??"原作品行损坏。");
                entry.Name=row["Name"]?.Type==JTokenType.String?Brief(row.Value<string>("Name")!,100):"";
                string authored=row["Id"]?.Type==JTokenType.String?row.Value<string>("Id")!:"";
                if(!BlueprintPalette.Identifier(authored))throw new InvalidDataException("作品缺少合法的旧身份或 ID 超过 100 个字符。");
                entry.Id=authored;
                if(Encoding.UTF8.GetByteCount(row.ToString(Formatting.None))>WorkshopExchangeFiles.SingleLimit)
                    throw new InvalidDataException("单个旧作品超过 12 MiB。");
                var body=LegacyWorkshopBlueprint.ReadDocument(row);
                WorkFormat.Encode(WorkFormat.WriteContent(body));
                entry.Name=Brief(body.Name,100);if(i==keep)entry.Body=body;
            }
            catch(Exception e)when(InvalidDocument(e)){entry.Reason=Brief(e.GetBaseException().Message,384);}
            entries.Add(entry);
        }
        JObject outer=new WorkFileReader(input,Add,keep).Read();
        if(outer["data"] is JObject||outer["Items"]!=null)
        {
            JObject library=outer;
            if(outer["data"] is JObject data)
            {
                if(outer["Items"]!=null||WorkFormat.Integer(outer,"schemaVersion") is <1 or >3||
                    outer["revision"]?.Type!=JTokenType.Integer||(long)outer["revision"]!<0||outer["updatedUtc"]?.Type!=JTokenType.String||
                    WorkFormat.RequiredText(outer,"updatedBy")!="AuraToolsExp"||WorkFormat.RequiredText(outer,"authorityId")!="AuraToolsExp")
                    throw new InvalidDataException("旧设计稿库的写入者、原信封或版本不符。");
                library=data;
            }
            if(WorkFormat.Integer(library,"SchemaVersion") is <1 or >3||library["Items"]?.Type!=JTokenType.Integer||
                (int)library["Items"]! !=entries.Count)throw new InvalidDataException("不支持此旧设计稿库或条目清单。");
            foreach(var group in entries.Where(e=>e.Id.Length>0).GroupBy(e=>e.Id,StringComparer.Ordinal).Where(g=>g.Count()>1))
                foreach(var e in group){e.Body=null;e.Reason="原库有多个相同的作品 ID。";}
            return entries;
        }
        if(entries.Count!=0||input.Length>WorkshopExchangeFiles.SingleLimit)throw new InvalidDataException("单个作品格式或大小无效。");
        if((string?)outer["Format"]=="AuraTools.CustomCard"){Add(0,outer);return entries;}
        if((string?)outer["format"]!="Aura.Workshop.File"||WorkFormat.Integer(outer,"version")!=1)
            throw new InvalidDataException("未支持的作品文件格式或版本。");
        var single=new Entry();
        try
        {
            if((string?)outer["edition"]=="draft")
            {
                single.Kind=WorkFormat.EnumValue<WorkKind>(outer,"kind");string local=WorkFormat.RequiredText(outer,"local");
                if(!CatalogRules.Identifier(local)||!ResourceId.TryParse(WorkFormat.RequiredText(outer,"source"),out _)||
                    outer["revision"]?.Type!=JTokenType.Integer||(long)outer["revision"]!<0||outer["content"] is not JObject body||
                    AtomicFileStore.Digest(WorkFormat.Encode(body))!=WorkFormat.RequiredText(outer,"sha256"))throw new InvalidDataException("草稿身份、修订或正文摘要不符。");
                single.Id=local;single.Body=WorkFormat.ReadContent(body,single.Kind);
            }
            else if((string?)outer["edition"]=="release")
            {
                if(outer["release"] is not JObject stamp)throw new InvalidDataException("发布原件缺少来源摘要。");
                var release=WorkFormat.Reference(stamp);byte[] data=Convert.FromBase64String(WorkFormat.RequiredText(outer,"bytes"));
                if(AtomicFileStore.Digest(data)!=release.Sha256)throw new InvalidDataException("发布原件摘要不符。");
                var doc=WorkFormat.Decode(data);int schema=WorkFormat.Integer(doc,"schema");single.Kind=WorkFormat.EnumValue<WorkKind>(doc,"kind");
                if(schema is <1 or >4||WorkFormat.RequiredText(doc,"provider")!=release.Id.Provider.Value||WorkFormat.RequiredText(doc,"id")!=release.Id.LocalId||
                    WorkFormat.ParseVersion(WorkFormat.RequiredText(doc,"version"))!=release.Version)throw new InvalidDataException("发布结构或原件身份不符。");
                single.Body=WorkFormat.ReadContent(doc["content"]!,single.Kind);WorkPublication.ValidateShape(schema,single.Body,doc);
                RestoreReleaseSources(single.Body,doc);
                single.Reference=release;single.Id="import."+release.Sha256.Substring(0,24);
            }
            else throw new InvalidDataException("未知的作品导出类型。");
            WorkFormat.Encode(WorkFormat.WriteContent(single.Body));
            single.Name=Brief(single.Body.Name,100);if(keep!=0)single.Body=null;
        }
        catch(Exception e)when(InvalidDocument(e)){single.Reason=Brief(e.GetBaseException().Message,384);single.Body=null;}
        entries.Add(single);return entries;
    }
    private static bool InvalidDocument(Exception e)=>Recoverable(e)||e is NullReferenceException or IndexOutOfRangeException or
        InvalidCastException or KeyNotFoundException or ArithmeticException;
    private static string Brief(string text,int limit)=>text.Length<=limit?text:text.Substring(0,limit-1)+"…";
    private static void RestoreReleaseSources(WorkContent content,JObject doc)
    {
        if(content.Blueprint!=null)
        {
            var signatures=(JObject)doc["statusSources"]!;
            var graph=BlueprintPalette.Compile(content.Blueprint,id=>signatures[id]?.Type==JTokenType.String?signatures.Value<string>(id):null);
            if(!graph.Success||graph.BuffReferences.Count!=signatures.Count)
                throw new InvalidDataException("原发布的蓝图与当时登记的状态来源不同。");
            foreach(var source in graph.BuffReferences)
                content.OriginalReferences.Add(new OriginalWorkReference{Kind="PublishedStatus",Id=source.Key,ObservedVersion=source.Value});
        }
        if(!content.Nodes.Any(n=>n.Kind==WorkNodeKind.Named))return;
        IReadOnlyList<WorkNode>? Frozen(string id,string version)
        {
            if(doc["schemes"]?[id+"@"+version] is not JArray list||list.Count is <1 or >WorkCompiler.EffectBudget)return null;
            var nodes=list.Select(WorkFormat.Node).ToArray();return nodes.All(WorkCompiler.BuiltIn)?nodes:null;
        }
        content.Blueprint=ConvertChains(content,Frozen);
        content.Nodes.Clear();content.Edges.Clear();
        content.ImportReview.Add("已将发布时冻结的具名方案展开为独立节点。");
    }
}
