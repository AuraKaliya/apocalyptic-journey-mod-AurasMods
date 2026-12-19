using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api
    {
        private Result<Unit> ImportRights(Entry entry)
        {
            var body=entry.Body!;
            if(entry.Reference is {} source)
            {
                bool mine=Mine(source);
                if(!mine&&entry.Permission==CardPermission.GameOnly)
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"此发布原件仅供游戏使用，未开放再创作。");
                body.PersonalOnly=!mine&&entry.Permission==CardPermission.Personal;
                if(body.Art!=null)body.Art.Source="shared";
            }
            body.Origin=(entry.Reference is {} release?"导入发布原件 · "+release.Version:"导入设计稿")+" · "+entry.Name;
            body.PersonalNote="";
            return Result<Unit>.Success(Unit.Value);
        }

        private Result<Entry> CardEntry(WorkImportFile selected,int index,bool edit)
        {
            if(!Current(selected)||index<0||index>=selected.Rows.Count)
                return Result<Entry>.Failure(CoreErrorCode.NotAuthorized,"原文件选择或本机作者已更换。");
            using var input=WorkshopExchangeFiles.Read(owner.importRoot,access.Provider.Value,access.LocalPlayer.Id,selected.Sha256);
            var entries=Parse(input,index);
            if(index>=entries.Count||entries[index].Kind!=WorkKind.Card||entries[index].Body==null||entries[index].Reason.Length>0)
                return Result<Entry>.Failure(CoreErrorCode.InvalidInput,"无法读取这张卡牌。请检查作品文件。");
            var entry=entries[index];
            var rights=ImportRights(entry);
            if(!rights.IsSuccess&&edit)return Result<Entry>.Failure(rights.Error);
            return Result<Entry>.Success(entry);
        }

        public Result<CardImport> InspectCard(WorkImportFile file,int index)
        {
            var batch=InspectCards(new[]{(file,index)});
            return batch.IsSuccess?batch.Value[0]:Result<CardImport>.Failure(batch.Error);
        }
        public Result<IReadOnlyList<Result<CardImport>>> InspectCards(IReadOnlyList<(WorkImportFile File,int Index)> requests)=>Run(false,()=>
        {
            if(requests==null||!access.HasLocalPlayer)
                return Result<IReadOnlyList<Result<CardImport>>>.Failure(CoreErrorCode.InvalidInput,"请先选择本机作者和导入文件。");
            var opened=owner.files.Open(WorkshopFiles.Index,"library");
            JToken[] rows=Array.Empty<JToken>();
            if(opened.IsSuccess)
            {
                using var store=opened.Value;
                rows=Entries(store,"drafts").Properties().Select(p=>p.Value).Where(row=>
                    (string?)row["provider"]==access.Provider.Value&&(string?)row["kind"]=="Card"&&row["import"] is JObject)
                    .OrderByDescending(v=>(long?)v["saved"]).ToArray();
            }
            else if(!WorkshopFiles.Missing(opened.Error))return Result<IReadOnlyList<Result<CardImport>>>.Failure(opened.Error);
            var results=requests.Select(item=>Run(false,()=>InspectOne(item.File,item.Index,rows))).ToArray();
            return Result<IReadOnlyList<Result<CardImport>>>.Success(Array.AsReadOnly(results));
        });
        private Result<CardImport> InspectOne(WorkImportFile file,int index,JToken[] rows)
        {
            var grant=CardEntry(file,index,false);
            if(!grant.IsSuccess)return Result<CardImport>.Failure(grant.Error);
            var entry=grant.Value;
            string existing="";
            bool exact=false;
            JObject? previous=null;
            foreach(var row in rows)
            {
                var prior=(JObject)row["import"]!;
                exact=(string?)prior["sha256"]==file.Sha256&&(int?)prior["index"]==index;
                if(exact||existing.Length==0&&(string?)prior["origin"]==entry.OriginId)
                {existing=WorkFormat.RequiredText(row,"local");previous=prior;}
                if(exact)break;
            }
            var id=WorkFormat.Id(access.Provider,access.LocalPlayer,WorkKind.Card,"preview");
            var preview=new WorkDraft(WorkKind.Card,"preview",id,new Revision(0),entry.Body!){PreviewOnly=true};
            bool allowed=entry.Reference==null||entry.Permission!=CardPermission.GameOnly||Mine(entry.Reference.Value);
            if(!allowed)
            {
                // Restricted originals only supply the frozen face, never a graph that could be extracted as a fragment.
                var face=entry.Body!;
                var shown=new WorkContent{Name=face.Name,Description=face.Description,Cost=face.Cost,Rarity=face.Rarity,
                    GameIcon=face.GameIcon,Note=face.Note,Retain=face.Retain,Burnout=face.Burnout,Art=face.Art,PersonalOnly=true,
                    Blueprint=new WorkBlueprint{Targeted=face.Blueprint?.Targeted==true}};
                preview=new WorkDraft(WorkKind.Card,"preview",id,new Revision(0),shown){PreviewOnly=true};
            }
            var result=new CardImport(preview,existing,exact,allowed){Signature=entry.Signature};
            if(allowed&&!exact&&previous!=null&&(string?)previous["sha256"] is {} hash&&(int?)previous["index"] is {} ordinal)
            {
                try
                {
                    using var bytes=WorkshopExchangeFiles.Read(owner.importRoot,access.Provider.Value,access.LocalPlayer.Id,hash);
                    var prior=Parse(bytes,ordinal).ElementAtOrDefault(ordinal);
                    if(prior?.Body!=null&&prior.OriginId==entry.OriginId&&prior.Kind==WorkKind.Card&&ImportRights(prior).IsSuccess)
                    {
                        result.PriorOriginal=new WorkDraft(WorkKind.Card,"preview",id,new Revision(0),prior.Body){PreviewOnly=true};
                        result.PriorVersion=prior.Reference?.Version;
                    }
                }
                catch(Exception e)when(Recoverable(e)){owner.log("Card import comparison unavailable: "+e.Message);}
            }
            return Result<CardImport>.Success(result);
        }

        public Result<WorkEditSession> ImportCard(WorkImportFile file,int index)=>Run(true,()=>
        {
            var grant=CardEntry(file,index,true);
            if(!grant.IsSuccess)return Result<WorkEditSession>.Failure(grant.Error);
            var proof=new JObject{["sha256"]=file.Sha256,["index"]=index,["origin"]=grant.Value.OriginId};
            return NewCopy(grant.Value.Body!,proof);
        });

        public Result<IDisposable> ChooseCards(Action<Result<IReadOnlyList<WorkImportFile>>> completed)=>
            Pick<IReadOnlyList<WorkImportFile>>("选择卡牌作品","作品 JSON\0*.json\0\0","",AuthorReady,selection=>
            {
                var files=new List<WorkImportFile>();
                foreach(var path in selection.Split('\0'))
                {
                    try
                    {
                        using var stream=File.OpenRead(path);
                        var read=Inspect(stream);
                        if(read.IsSuccess){files.Add(read.Value);continue;}
                    }
                    catch(Exception ex)when(Recoverable(ex))
                    { Diag.For(owner.log,"work.file-unavailable")?.Write(("reason",ex.GetBaseException())); }
                    files.Add(new WorkImportFile("",new[]{new Entry{Reason="文件不可读或超出容量。"}.Row(0)},new object()));
                }
                return Result<IReadOnlyList<WorkImportFile>>.Success(files.AsReadOnly());
            },completed,true);
        private Result<Unit> AuthorReady()=>access.HasLocalPlayer?Result<Unit>.Success(Unit.Value):
            Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"需要本机作者档案。");

        public Result<WorkBlueprint> PreviewFragment(string fragment)=>Run(false,()=>ReadFragment(fragment));

        public Result<Unit> RenameFragment(WorkSavedFragment fragment,string name)=>Run(true,()=>
        {
            if(!ValidName(name))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请填写有效片段名。");
            var opened=OpenFragments(true);
            if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
            using var file=opened.Value;
            int pos=ReadFragments(file).FindIndex(item=>item.Id==fragment.Id&&item.Fragment==fragment.Fragment&&item.Name==fragment.Name);
            if(pos<0)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"片段已经变化。");
            var row=WorkFormat.Array(file.Data,"items")[pos]!;
            row["name"]=name;row["digest"]=FragmentDigest(fragment.Id,name,fragment.NodeCount,fragment.Fragment);
            return owner.files.Commit("RenameFragment",file);
        });

        public Result<string> ExportFragment(WorkSavedFragment fragment)=>Run(true,()=>
        {
            var saved=ListFragments();
            if(!saved.IsSuccess||!saved.Value.Any(f=>f.Id==fragment.Id&&f.Fragment==fragment.Fragment&&f.Name==fragment.Name))
                return Result<string>.Failure(CoreErrorCode.StaleRevision,"片段已经变化，请重新选择。");
            var envelope=new JObject{["format"]="Aura.Workshop.Fragment",["version"]=1,["name"]=fragment.Name,["fragment"]=fragment.Fragment};
            using var bytes=new MemoryStream(AtomicFileStore.Utf8(envelope.ToString(Formatting.None)),false);
            return Result<string>.Success(WorkshopExchangeFiles.Store(owner.exportRoot,access.Provider.Value,access.LocalPlayer.Id,bytes,".aurafragment.json").Path);
        });

        public Result<IDisposable> ChooseFragment(Action<Result<WorkSavedFragment>> completed)=>
            Pick("选择蓝图片段","蓝图片段\0*.json\0\0","",AuthorReady,path=>
            {
                using var stream=File.OpenRead(path);
                var data=WorkFileReader.Read(stream);
                if((string?)data["format"]!="Aura.Workshop.Fragment"||WorkFormat.Integer(data,"version")!=1)
                    return Result<WorkSavedFragment>.Failure(CoreErrorCode.InvalidInput,"请选择独立的蓝图片段文件。");
                return StoreFragment(WorkFormat.RequiredText(data,"name"),WorkFormat.RequiredText(data,"fragment"));
            },completed);
    }
}
