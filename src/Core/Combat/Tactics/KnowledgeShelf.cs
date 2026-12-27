using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using static Aura.Core.Combat.Tactics.KnowledgeFormat;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalService
{
    private KnowledgeVolume[]? shelf;
    // Consent belongs to an installed copy. Never serialize the local instance into a shared archive.
    private sealed class PersonalBook
    {
        public string Instance {get;set;}="";
        public KnowledgeLibrary Data {get;set;}=null!;
    }
    private KnowledgeLibrary[]? personal;
    private Dictionary<string,string> instances=new();
    private string personalRevision="";
    private bool unreadable;
    private int libraryGeneration;
    private static readonly Lazy<KnowledgeLibrary> gameIndex=new(()=>
    {
        using var file=typeof(TacticalService).Assembly.GetManifestResourceStream("Aura.Knowledge.Game.json");
        using var reader=new StreamReader(file??throw new InvalidDataException("Missing game knowledge"));
        return TacticalBook.Decode(reader.ReadToEnd()).Single();
    });
    internal Func<IEnumerable<(string provider,string version,string kind,string id,string title,string description)>>? NativeLibrary;
    private string BookFile=>AtomicFileStore.Resolve(root,"Libraries/"+AtomicFileStore.Key(profile)+".json");
    private void ResetLibrary(){shelf=null;personal=null;instances.Clear();personalRevision="";unreadable=false;libraryGeneration++;}
    internal void InvalidateBooks()
    {
        shelf=null;libraryGeneration++;
        if(current==null)return;
        if(current.Advice.Pending!=null)current.Stale("知识来源已变化，请重新咨询。");
        current.InvalidateAdvice();current.InvalidateProjection();
    }
    private void LoadPersonal()
    {
        if(personal!=null)return;
        try
        {
            if(!File.Exists(BookFile)){personal=Array.Empty<KnowledgeLibrary>();return;}
            Require(new FileInfo(BookFile).Length<=MaxFile,"本地知识文件过大。");
            var bytes=File.ReadAllBytes(BookFile);
            var saved=Decode<PersonalBook[]>(AtomicFileStore.ReadUtf8(bytes));
            Require(saved.Length<=48&&saved.All(s=>s!=null&&Id(s.Instance)&&s.Data!=null),"本地资料无效。");
            var data=saved.Select(s=>s.Data).ToArray();
            Require(data.Length<=48&&data.All(d=>d!=null)&&data.Select(d=>d.Id).Distinct().Count()==data.Length,"本地知识库无效。");
            foreach(var library in data)Validate(library,true);
            instances=saved.ToDictionary(s=>s.Data.Id,s=>s.Instance);
            personal=data;personalRevision=AtomicFileStore.Digest(bytes);
        }
        catch(Exception e) when(Expected(e)){unreadable=true;personal=Array.Empty<KnowledgeLibrary>();}
    }

    private string CurrentBuild=>simulations.HasNativeSource?ReviewedHost.RecordBuild:ReviewedHost.SteamBuild;
    private KnowledgeVolume[] Shelf()
    {
        if(shelf!=null)return shelf;
        LoadPersonal();
        var list=new List<KnowledgeVolume>{new("Game",Knowledge.RegisteredCopy("Game",gameIndex.Value))};
        list.AddRange(Knowledge.Volumes);
        var native=NativeLibrary?.Invoke().GroupBy(x=>x.provider).ToDictionary(g=>g.Key,g=>g.ToArray());
        foreach(var name in Knowledge.Owners.Concat(native?.Keys.AsEnumerable()??Enumerable.Empty<string>()).Distinct())
        {
            if(name is "" or "Personal" or "Unknown"||list.Any(x=>x.Key==name+"/Rules"))continue;
            var book=new KnowledgeLibrary{Id="Rules",Title=name+" · 战斗规则",Summary="当前模组的定义与机制",Author=name};
            if(native!=null&&native.TryGetValue(name,out var all))
            {
                book.Version=all[0].version;
                foreach(var row in all.Take(2048))
                {
                    string reference=row.kind+":"+row.id;
                    book.Entries.Add(new KnowledgeArticle{Id=AtomicFileStore.Key(reference),Chapter="当前定义",Title=Short(row.title,80),
                        Summary="当前允许的内容定义",Kind=KnowledgeKind.Reference,Objects=new(){reference},Evidence="当前游戏表",
                        Body=Short(string.IsNullOrWhiteSpace(row.description)?"仅有定义，特殊机制待确认。":row.description,3500)});
                }
            }
            if(!book.Entries.Any())book.Version="1.0.0";
            list.Add(new KnowledgeVolume(name,book,declared:Knowledge.Owners.Contains(name)));
        }
        for(int i=0;i<list.Count;i++)
        {
            var volume=list[i];var data=volume.Data;
            var facts=data.Id=="Rules"?Knowledge.Entries(volume.Provider).ToDictionary(x=>x.Definition):new Dictionary<string,TacticalKnowledge>();
            if(volume.Provider=="Game"&&native==null)continue;
            var copy=TacticalProfiles.Copy(data);
            if(native!=null&&data.Id is "Rules" or "Wiki")
            {
                var allowed=new HashSet<string>(native.TryGetValue(volume.Provider,out var rows)?rows.Select(x=>x.kind+":"+x.id):Array.Empty<string>());
                copy.Entries.RemoveAll(a=>a.Objects.Count>0&&!a.Objects.All(allowed.Contains));
                var kept=new HashSet<string>(copy.Entries.Select(e=>e.Id));
                foreach(var entry in copy.Entries)entry.Related.RemoveAll(k=>!kept.Contains(k));
            }
            // Only the first typed reference denotes the subject. Other references are links.
            if(volume.Provider!="Game")
                foreach(var article in copy.Entries)
                    if(article.Kind==KnowledgeKind.Mechanism)article.Kind=KnowledgeKind.Guide;
            foreach(var fact in facts.Values)
            {
                string reference="Card:"+fact.Definition;
                var prior=copy.Entries.Find(a=>a.Objects.FirstOrDefault()==reference||a.Objects.FirstOrDefault()=="Buff:"+fact.Definition);
                if(prior==null)
                {
                    if(native!=null)continue;
                    prior=new KnowledgeArticle{Id=AtomicFileStore.Key(reference),Chapter="机制",Title=fact.Title,Objects=new(){reference}};
                    copy.Entries.Add(prior);
                }
                prior.Kind=KnowledgeKind.Mechanism;prior.Body=fact.Detail;
                if(prior.Evidence.Length==0)prior.Evidence="内容模块声明";
                if(fact.Resource!=""&&!prior.Objects.Contains("Buff:"+fact.Resource))prior.Objects.Add("Buff:"+fact.Resource);
            }
            list[i]=new KnowledgeVolume(volume.Provider,copy,declared:volume.Declared);
        }
        list.AddRange(personal!.Select(b=>new KnowledgeVolume("Personal",b,true,instances[b.Id])));
        var owners=new HashSet<string>();
        int count;
        do
        {
            count=owners.Count;
            foreach(var v in list)
                if(!v.Personal&&v.Data.Entries.Count!=0&&(v.Data.GameBuild==""||v.Data.GameBuild==CurrentBuild)&&v.Data.Requires.All(owners.Contains))
                    owners.Add(v.Provider);
        }while(count!=owners.Count);
        foreach(var v in list)
        {
            v.Reason=v.Data.GameBuild!=""&&v.Data.GameBuild!=CurrentBuild?"游戏版本不匹配":
                v.Data.Requires.Any(p=>!owners.Contains(p))?"缺少依赖 · "+string.Join("、",v.Data.Requires.Where(p=>!owners.Contains(p))):
                v.Data.Entries.Count==0?"当前无可用条目":"";
        }
        return shelf=list.ToArray();
    }
    internal static string Short(string value,int length)=>value.Length<=length?value:value.Substring(0,char.IsHighSurrogate(value[length-2])?length-2:length-1)+"…";
    private LibraryInfo[] DescribeLibraries(TacticalOptions draft)
    {
        var all=Shelf().Select(v=>v.Info(draft)).ToList();
        foreach(var old in draft.Libraries.Where(c=>!c.Key.StartsWith("Personal/",StringComparison.Ordinal)&&all.All(v=>v.Key!=c.Key)))
            all.Add(new LibraryInfo{Key=old.Key,Title=old.Title,Unavailable="来源未加载",Enabled=false});
        if(unreadable)all.Add(new LibraryInfo{Key="Personal/Damaged",Title="本地资料",Unavailable="文件异常，已保留原件"});
        return all.ToArray();
    }
    private KnowledgeVolume LookupVolume(string key)=>Shelf().FirstOrDefault(v=>v.Key==key)??throw new InvalidDataException("来源未加载。");
    private sealed class BookConflict:Exception { }
    private sealed partial class Bound
    {
        private Result<T> LibraryCall<T>(Func<T> action,bool write=false)
        {
            var check=Check(write:write);
            if(!check.IsSuccess)return Result<T>.Failure(check.Error);
            try{return Result<T>.Success(action());}
            catch(BookConflict){return Result<T>.Failure(CoreErrorCode.Conflict,"这会撤回当前查阅的资料并停止分析。已发送的请求仍可能计费，确认继续？");}
            catch(Exception e) when(Expected(e))
            {
                string reason=e is InvalidDataException&&e.Message.Length<110&&!e.Message.Contains("\\")?e.Message:"无法读取或保存知识库，请检查格式、权限和容量。";
                return Result<T>.Failure(CoreErrorCode.InvalidInput,reason);
            }
        }
        public Result<LibraryInfo[]> Libraries(TacticalOptions draft)=>LibraryCall(()=>
        {
            Require(draft!=null&&ReferenceEquals(draft.Editor,service.adviceEditor)&&draft.Libraries!=null,"请重新加载顾问设置。");
            return service.DescribeLibraries(draft!);
        });
        public Result<KnowledgeArticle> ReadArticle(string key,string article)=>LibraryCall(()=>
        {
            var v=service.LookupVolume(key);
            Require(v.Personal||v.Reason=="","资料暂不可用。");
            return TacticalProfiles.Copy(v.Data.Entries.FirstOrDefault(a=>a.Id==article)??throw new InvalidDataException("知识条目已失效。"));
        });
    }
}
