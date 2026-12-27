using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Tactics;

internal sealed class KnowledgeVolume
{
    internal readonly KnowledgeLibrary Data;
    internal readonly string Provider,Key,Edition;
    internal readonly bool Personal,Declared;
    internal string Reason="";
    internal KnowledgeVolume(string provider,KnowledgeLibrary book,bool local=false,string instance="",bool declared=false)
    {
        Provider=provider;Data=book;Personal=local;Declared=declared;
        Key=provider+"/"+book.Id;
        Edition=AtomicFileStore.Key(instance+JsonConvert.SerializeObject(book));
    }
    internal bool Allows(TacticalOptions? settings)
    {
        if(Reason!="")return false;
        if(settings==null)return !Personal&&Data.Id=="Rules";
        var choice=settings.Libraries.Find(c=>c.Key==Key);
        if(choice!=null)return choice.Enabled&&(!Personal||choice.Edition==Edition);
        if(Personal||Data.Id!="Rules")return false;
        var source=Provider=="Game"?TacticalSources.Game:Declared?TacticalSources.Declared:TacticalSources.Other;
        return (settings.Sources&source)!=0;
    }
    internal LibraryInfo Info(TacticalOptions settings)=>new()
    {
        Key=Key,Provider=Provider,Title=Data.Title,Summary=Data.Summary,Version=Data.Version,Author=Data.Author,
        Personal=Personal,Edition=Edition,Count=Data.Entries.Count,Unavailable=Reason,Enabled=Allows(settings)
    };
}

internal static class KnowledgeFormat
{
    internal const int MaxFile=4*1024*1024;
    internal static bool Id(string value)=>value!=null&&Regex.IsMatch(value,@"\A[A-Za-z0-9_][A-Za-z0-9._-]{0,63}\z");
    internal static void Require(bool accepted,string reason)
    {if(!accepted)throw new InvalidDataException(reason);}
    internal static bool Expected(Exception e)=>e is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException or FormatException;
    internal static T Decode<T>(string text) where T:class
    {
        Require(text!=null&&text.Length<=MaxFile,"资料过大。");
        using var input=new StringReader(text!);
        using var reader=new JsonTextReader(input){DateParseHandling=DateParseHandling.None,MaxDepth=16};
        var tree=JToken.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
        var objects=tree is JContainer node?node.DescendantsAndSelf().OfType<JObject>():Enumerable.Empty<JObject>();
        Require(!reader.Read()&&!objects.Any(o=>o.Properties().Any(p=>p.Name.StartsWith("$",StringComparison.Ordinal))||
            o.Properties().GroupBy(p=>p.Name,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()!=1)),"请使用纯数据清单。");
        return TacticalProfiles.Parse<T>(tree.ToString(Formatting.None));
    }
    internal static void Validate(KnowledgeLibrary b,bool personal=false)
    {
        static bool Label(string? s,int max,bool optional=true)=>s!=null&&s.Length<=max&&(optional||!string.IsNullOrWhiteSpace(s))&&!s.Any(char.IsControl);
        static bool List(List<string>? values,int max,int length)=>values!=null&&values.Count<=max&&values.All(v=>Label(v,length,false))&&values.Count==values.Distinct().Count();
        Require(b!=null&&b.Format==1&&Id(b.Id)&&Label(b.Title,80,false)&&Label(b.Summary,160)&&Label(b.Author,60)&&Label(b.GameBuild,32)&&
            (Version.TryParse(b.Version,out _)||!personal&&b.Version==b.GameBuild&&int.TryParse(b.GameBuild,out _))&&b.Version.Length<=32&&List(b.Requires,20,100),"请核对名称、版本或依赖。版本示例 1.0.0。");
        Require(b!.Entries is {Count:>0 and <=2048},"知识库需要 1 至 2048 个条目。");
        var unique=new HashSet<string>(StringComparer.Ordinal);
        int length=0;
        foreach(var a in b.Entries!)
        {
            Require(a!=null&&Id(a.Id)&&unique.Add(a.Id)&&Label(a.Title,80,false)&&Label(a.Chapter,72,false)&&Enum.IsDefined(typeof(KnowledgeKind),a.Kind)&&
                Label(a.Summary,160)&&Label(a.Evidence,280)&&a.Body is {Length:>0 and <=6000}&&!string.IsNullOrWhiteSpace(a.Body)&&
                !a.Body.Any(c=>char.IsControl(c)&&c!='\n'&&c!='\r'&&c!='\t')&&List(a.Objects,20,200)&&List(a.Aliases,12,72)&&List(a.Related,32,64),
                "请核对条目标题、章节、关系与正文。正文需为 1 至 6000 字。");
            foreach(string reference in a!.Objects)
                Require(Regex.IsMatch(reference,@"\A(Card|Buff|Relic|Career|Enemy|EnemyCard|Blessing|EnchTag):[^\s/\\]{1,180}\z"),"对象引用无效。");
            if(personal&&a.Kind is KnowledgeKind.Mechanism or KnowledgeKind.Reference)a.Kind=KnowledgeKind.Guide;
            length+=a.Body.Length;
        }
        Require(length<=1500000&&b.Entries.All(a=>a.Related.All(k=>unique.Contains(k)&&k!=a.Id)),"条目过长、关联缺失或引用自身。");
    }
}

internal sealed partial class TacticalBook
{
    private readonly Dictionary<string,(SessionAccess owner,KnowledgeVolume volume)> books=new(StringComparer.Ordinal);
    internal Func<string,IReadOnlyDictionary<string,PublishedFile>?>? Files;
    internal string? CacheRoot;
    internal Func<PublishedFile,byte[]>? ReadPackage;
    // Only called while accepting an installed source. No discovery or authorization from disk.
    internal KnowledgeLibrary RegisteredCopy(string provider,KnowledgeLibrary source)
    {
        var bytes=AtomicFileStore.Utf8(JsonConvert.SerializeObject(source,Formatting.None));
        if(CacheRoot==null)return source;
        string digest=AtomicFileStore.Digest(bytes);
        string path=AtomicFileStore.Resolve(CacheRoot,AtomicFileStore.Key(provider+"/"+source.Id)+"/"+digest+".json");
        var saved=new PublishedFile(path,"resource",bytes.Length,digest);
        if(File.Exists(path))
        {
            try {return KnowledgeFormat.Decode<KnowledgeLibrary>(AtomicFileStore.ReadUtf8(saved.ReadVerified()));}
            catch(InvalidDataException) { /* Restore from the validated declaration. */ }
        }
        AtomicFileStore.Write(path,bytes);
        return KnowledgeFormat.Decode<KnowledgeLibrary>(AtomicFileStore.ReadUtf8(saved.ReadVerified()));
    }

    internal Action? BooksChanged;
    private void Updated(){Revision++;BooksChanged?.Invoke();}
    internal IEnumerable<KnowledgeVolume> Volumes=>books.Values.Select(b=>b.volume);
    internal IEnumerable<string> Owners=>entries.Values.Select(row=>row.Owner.Provider.Value).Distinct();
    internal IEnumerable<TacticalKnowledge> Entries(string provider)=>entries.Values.Where(v=>v.Owner.Provider.Value==provider).Select(v=>v.Entry);
    internal static KnowledgeLibrary[] Decode(string manifest)
    {
        var all=manifest.TrimStart().StartsWith("[",StringComparison.Ordinal)?KnowledgeFormat.Decode<KnowledgeLibrary[]>(manifest):
            new[]{KnowledgeFormat.Decode<KnowledgeLibrary>(manifest)};
        KnowledgeFormat.Require(all.Length is >0 and <=32,"知识库数量无效。");
        foreach(var volume in all)KnowledgeFormat.Validate(volume);
        return all;
    }
    private sealed partial class Publisher
    {
        public Result<Unit> RegisterLibrary(KnowledgeLibrary library)
        {
            var ready=owner.CheckControl();if(!ready.IsSuccess)return ready;
            if(library==null)return Invalid();
            try{return Publish(new[]{TacticalProfiles.Copy(library)});}
            catch(Exception e) when(KnowledgeFormat.Expected(e)){return Invalid();}
        }
        public Result<Unit> RegisterLibraryJson(string manifest)
        {
            var ready=owner.CheckControl();if(!ready.IsSuccess)return ready;
            try{return string.IsNullOrWhiteSpace(manifest)?Invalid():Publish(Decode(manifest));}
            catch(Exception e) when(KnowledgeFormat.Expected(e)){return Invalid();}
        }
        private static Result<Unit> Invalid()=>Result<Unit>.Failure(CoreErrorCode.InvalidInput,"知识库格式或来源不正确。");
        private Result<Unit> Publish(KnowledgeLibrary[] list)
        {
            var ready=owner.CheckControl();if(!ready.IsSuccess)return ready;
            string provider=owner.Provider.Value;
            if(owner.IsTool()||provider is "Game" or "Personal" or "Unknown"||list.Any(x=>x==null)||list.Select(x=>x.Id).Distinct().Count()!=list.Length)return Invalid();
            var add=new List<KnowledgeVolume>();
            foreach(var library in list)
            {
                KnowledgeFormat.Validate(library);
                var next=new KnowledgeVolume(provider,book.RegisteredCopy(provider,library),declared:true);
                if(book.books.TryGetValue(next.Key,out var prior))
                {
                    if(prior.owner!=owner||prior.volume.Edition!=next.Edition)
                        return Result<Unit>.Failure(CoreErrorCode.Conflict,"本次加载中知识库已登记。更换版本请先卸载原模块。");
                    continue;
                }
                add.Add(next);
            }
            if(add.Count==0)return ready;
            if(book.books.Count+add.Count>128)return Invalid();
            foreach(var v in add)book.books.Add(v.Key,(owner,v));
            owner.OnClose(()=>{foreach(var v in add)book.books.Remove(v.Key);book.Updated();});
            book.Updated();return ready;
        }

        // Discover only files in this provider's verified release declaration. Never walk the Mods directory.
        internal void Discover(IReadOnlyDictionary<string,PublishedFile>? files)
        {
            if(files==null)return;
            foreach(var file in files.Where(p=>Regex.IsMatch(p.Key,@"\A(?:Resources/)?Knowledge/[a-zA-Z0-9._-]+/Knowledge\.json\z")).Take(32))
            {
                try
                {
                    string Read(PublishedFile value)
                    {
                        KnowledgeFormat.Require(value.Role=="resource"&&value.Size is >0 and <=KnowledgeFormat.MaxFile,"知识文件大小无效。");
                        return AtomicFileStore.ReadUtf8(book.ReadPackage?.Invoke(value)??value.ReadVerified());
                    }
                    var library=KnowledgeFormat.Decode<KnowledgeLibrary>(Read(file.Value));
                    string dir=file.Key.Substring(0,file.Key.LastIndexOf('/')+1);
                    if(library.Entries==null||library.Entries.Count>2048)throw new InvalidDataException();
                    foreach(var entry in library.Entries)
                    {
                        if(entry==null||!KnowledgeFormat.Id(entry.Id))throw new InvalidDataException();
                        if(entry.Body=="")
                        {
                            if(!files.TryGetValue(dir+"Chapters/"+entry.Id+".md",out var page)||page.Size>24000)throw new InvalidDataException();
                            entry.Body=Read(page);
                        }
                    }
                    if(!Publish(new[]{library}).IsSuccess)throw new InvalidDataException("知识库登记被拒绝。");
                }
                catch(Exception e) when(KnowledgeFormat.Expected(e)){owner.ReportCallback("knowledge.registration-rejected",e);}
            }
        }
    }
}
