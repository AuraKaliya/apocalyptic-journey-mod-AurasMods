using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using static Aura.Core.Combat.Tactics.KnowledgeFormat;

namespace Aura.Core.Combat.Tactics;

internal static class KnowledgeExchange
{
    internal static string NewId()=>"n"+Guid.NewGuid().ToString("N");
    internal static KnowledgeLibrary Blank()=>new(){Id=NewId(),Title="我的战斗笔记"};
    internal static KnowledgeArticle Page()=>new(){Id=NewId(),Chapter="战斗经验",Title="新条目",Kind=KnowledgeKind.Experience};

    // This is a bounded data envelope, never a directory extraction.
    internal static byte[] Pack(KnowledgeLibrary original,string article)
    {
        var book=TacticalProfiles.Copy(original);
        if(article!="")
        {
            var part=book.Entries.SingleOrDefault(x=>x.Id==article)??throw new InvalidDataException("请重新选择条目。");
            book.Id="s"+AtomicFileStore.Key(book.Id+"/"+article).Substring(0,32);
            book.Entries=new(){part};part.Related.Clear();book.Title=part.Title;book.Summary=part.Summary;
        }
        Validate(book,true);
        using var output=new MemoryStream();
        using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true))
        {
            void Put(string key,string text)
            {
                var e=zip.CreateEntry(key,CompressionLevel.Optimal);
                using var dest=e.Open();
                var bytes=AtomicFileStore.Utf8(text);dest.Write(bytes,0,bytes.Length);
            }
            foreach(var entry in book.Entries)
            {
                Put("Chapters/"+entry.Id+".md",entry.Body);
                entry.Body="";
            }
            Put("Knowledge.json",JsonConvert.SerializeObject(book,Formatting.Indented));
        }
        Require(output.Length<=MaxFile,"分享包过大，请拆分后再导出。");
        var bytes=output.ToArray();
        Unpack(bytes);
        return bytes;
    }
    internal static KnowledgeLibrary Unpack(byte[] bytes)
    {
        Require(bytes.Length<=MaxFile,"分享包超过 4 MiB。");
        using var input=new MemoryStream(bytes,false);
        using var zip=new ZipArchive(input,ZipArchiveMode.Read);
        Require(zip.Entries.Count is >=2 and <=2049,"条目数量无效。");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long size=0;
        foreach(var item in zip.Entries)
        {
            Require(item.Length>=0&&item.Length<=MaxFile&&(size+=item.Length)<=MaxFile&&names.Add(item.FullName),"发现重复文件或解压内容超过限制。");
        }
        string Read(string key,int limit)
        {
            var item=zip.GetEntry(key)??throw new InvalidDataException("知识包缺少清单或正文。");
            Require(item.Length<=limit,"文件超出限制。");
            using var source=item.Open();
            var data=new byte[(int)item.Length];int offset=0;
            while(offset<data.Length)
            {
                int n=source.Read(data,offset,data.Length-offset);if(n<=0)throw new InvalidDataException("文件已截断。");
                offset+=n;
            }
            Require(source.ReadByte()==-1,"内容超出声明大小。");
            return AtomicFileStore.ReadUtf8(data);
        }
        var book=Decode<KnowledgeLibrary>(Read("Knowledge.json",MaxFile));
        Require(book.Entries!=null&&zip.Entries.Count==book.Entries.Count+1,"发现清单外的文件。");
        foreach(var entry in book.Entries!)
        {
            Require(entry!=null&&Id(entry.Id)&&entry.Body=="","正文引用无效。");
            entry!.Body=Read("Chapters/"+entry.Id+".md",24000);
        }
        Validate(book,true);return book;
    }
    private static IEnumerable<string> Fragments(string text)
    {
        for(int start=0;start<text.Length;)
        {
            int count=Math.Min(6000,text.Length-start);
            if(start+count<text.Length&&char.IsHighSurrogate(text[start+count-1]))count--;
            yield return text.Substring(start,count);start+=count;
        }
    }
    internal static KnowledgeLibrary Excerpt(string message)
    {
        Require(!string.IsNullOrWhiteSpace(message)&&message.Length<=32000,"这条消息无法整理，请检查长度和内容。");
        var result=Blank();result.Title="战斗摘录";
        foreach(var fragment in Fragments(message))
        {
            if(string.IsNullOrWhiteSpace(fragment))continue;
            var page=Page();page.Title=message.Length<=6000?result.Title:result.Title+" · "+(result.Entries.Count+1);
            page.Body=fragment;page.Evidence="本人选择的战斗对话";
            if(result.Entries.Count>0)result.Entries.Last().Related.Add(page.Id);
            result.Entries.Add(page);
        }
        Validate(result,true);return result;
    }
    internal static KnowledgeLibrary Document(string name,string text)
    {
        var result=Blank();result.Title=TacticalService.Short(Path.GetFileNameWithoutExtension(name),80);
        string chapter="导入文档";var body=new StringBuilder();
        void Store()
        {
            string words=body.ToString().Trim();body.Clear();
            if(words=="")return;
            foreach(string fragment in Fragments(words))
            {
                if(string.IsNullOrWhiteSpace(fragment))continue;
                var page=Page();page.Chapter=page.Title=chapter;page.Body=fragment;
                page.Kind=KnowledgeKind.Guide;result.Entries.Add(page);
                Require(result.Entries.Count<=2048,"文档章节过多。");
            }
        }
        foreach(string line in text.Replace("\r","").Split('\n'))
        {
            if(Regex.IsMatch(line,@"^#{1,6}\s+\S"))
            {
                Store();chapter=TacticalService.Short(line.TrimStart('#',' ').Trim(),72);continue;
            }
            if(body.Length+line.Length>=6000)Store();
            body.AppendLine(line);
        }
        Store();Validate(result,true);return result;
    }
}

internal sealed partial class TacticalService
{
    private string Exchange(bool sent)=>AtomicFileStore.Resolve(root,"Exchange/Knowledge/"+(sent?"Outbox":"Inbox"));
    private static bool AcceptedFile(string name)=>!string.IsNullOrWhiteSpace(name)&&name.Length<=140&&Path.GetFileName(name)==name&&
        !name.Contains("/")&&!name.Contains("\\")&&Path.GetExtension(name).ToLowerInvariant() is ".auraknowledge" or ".md" or ".txt";
    private LibraryDraft DraftBook(KnowledgeLibrary book,string original="",bool imported=false)
    {
        LoadPersonal();
        var draft=new LibraryDraft{Owner=adviceEditor,Library=book,Original=original,Revision=personalRevision,Imported=imported};
        var old=personal!.FirstOrDefault(x=>x.Id==book.Id);
        if(imported&&old!=null)
        {
            var prior=old.Entries.ToDictionary(x=>x.Id);
            int added=book.Entries.Count(e=>!prior.ContainsKey(e.Id));
            int updated=book.Entries.Count(e=>prior.TryGetValue(e.Id,out var p)&&JsonConvert.SerializeObject(e)!=JsonConvert.SerializeObject(p));
            draft.CanUpgrade=Version.Parse(book.Version)>Version.Parse(old.Version);
            draft.Comparison=$"本地 {old.Version} · 新增 {added}、变更 {updated}、移除 {old.Entries.Count-book.Entries.Count+added}。";
        }
        if(book.GameBuild!=""&&book.GameBuild!=CurrentBuild)draft.Unavailable="游戏版本不匹配，保存后暂不可选。";
        return draft;
    }
    private void CheckBook(LibraryDraft draft)
    {
        LoadPersonal();
        Require(!unreadable&&draft!=null&&ReferenceEquals(draft.Owner,adviceEditor)&&draft.Revision==personalRevision,"本人档案或知识库已变化，请重新打开。");
        if((File.Exists(BookFile)?AtomicFileStore.Fingerprint(BookFile):"")!=personalRevision)
        {
            ResetLibrary();InvalidateBooks();LoadPersonal();
            throw new InvalidDataException("文件已更改，已重新载入。草稿仍保留，请复制需要的内容再重新打开。");
        }
    }
    private bool AffectsAdvice(string id)=>Shelf().Any(v=>v.Personal&&v.Data.Id==id&&v.Allows(options));
    private void WriteBooks(KnowledgeLibrary[] books,string id)
    {
        bool affects=AffectsAdvice(id);
        var saved=books.Select(b=>new PersonalBook{Instance=b.Id==id?KnowledgeExchange.NewId():instances[b.Id],Data=b}).ToArray();
        byte[] bytes=AtomicFileStore.Utf8(JsonConvert.SerializeObject(saved));
        Require(books.Length<=48&&bytes.Length<=MaxFile,"本机最多保存 48 个知识库，总容量 4 MiB。");
        AtomicFileStore.Write(BookFile,bytes);personal=books;personalRevision=AtomicFileStore.Digest(bytes);shelf=null;
        instances=saved.ToDictionary(s=>s.Data.Id,s=>s.Instance);
        if(!affects)return;
        libraryGeneration++;
        if(current!=null)
        {
            if(current.Advice.Pending!=null)current.Stale("本地知识库已变化，请重新咨询。");
            current.InvalidateAdvice();
        }
    }
    private sealed partial class Bound
    {
        public Result<LibraryDraft> Create(string fromLibrary="",string article="")=>LibraryCall(()=>
        {
            var b=KnowledgeExchange.Blank();
            if(fromLibrary=="")b.Entries.Add(KnowledgeExchange.Page());
            else
            {
                var source=service.LookupVolume(fromLibrary);
                Require(source.Reason=="","该来源不可用。");
                b=TacticalProfiles.Copy(source.Data);
                if(article!="")b.Entries=b.Entries.Where(a=>a.Id==article).ToList();
                Require(b.Entries.Count>0,"找不到条目。");
                b.Id=KnowledgeExchange.NewId();b.Author="";b.Version="1.0.0";
                b.Title=Short(b.Title+" · 副本",80);
                if(!source.Personal&&source.Provider!="Game"&&!b.Requires.Contains(source.Provider))b.Requires.Add(source.Provider);
                foreach(var e in b.Entries){if(article!="")e.Related.Clear();if(!source.Personal)e.Kind=KnowledgeKind.Guide;}
            }
            return service.DraftBook(b);
        });
        public Result<LibraryDraft> Excerpt(string message)=>LibraryCall(()=>service.DraftBook(KnowledgeExchange.Excerpt(message)));
        public Result<LibraryDraft> OpenLibrary(string key)=>LibraryCall(()=>
        {
            var v=service.LookupVolume(key);Require(v.Personal,"内置与模组资料只能另存副本。");
            return service.DraftBook(TacticalProfiles.Copy(v.Data),v.Data.Id);
        });
        public Result<string[]> ExchangeFiles(bool exports=false)=>LibraryCall(()=>
        {
            var path=service.Exchange(exports);Directory.CreateDirectory(path);
            return Directory.EnumerateFiles(path).Select(Path.GetFileName).Where(x=>x!=null&&AcceptedFile(x))
                .OrderByDescending(n=>n,StringComparer.Ordinal).Take(256).Select(x=>x!).ToArray();
        });
        public Result<LibraryDraft> PreviewImport(string file)=>LibraryCall(()=>
        {
            Require(AcceptedFile(file),"请选择收件箱中的知识包、Markdown 或纯文本。");
            string path=AtomicFileStore.Resolve(service.Exchange(false),file);
            Require(File.Exists(path)&&new FileInfo(path).Length<=MaxFile,"文件不可用或过大。");
            var data=File.ReadAllBytes(path);
            var next=file.EndsWith(".auraknowledge",StringComparison.OrdinalIgnoreCase)?KnowledgeExchange.Unpack(data):
                KnowledgeExchange.Document(file,AtomicFileStore.ReadUtf8(data));
            return service.DraftBook(next,next.Id,true);
        });
        public Result<LibraryInfo> SaveLibrary(LibraryDraft draft,LibrarySave mode,bool cancelAnalysis=false)=>LibraryCall(()=>
        {
            service.CheckBook(draft);
            var b=TacticalProfiles.Copy(draft.Library);
            Validate(b,true);
            var old=service.personal!.FirstOrDefault(x=>x.Id==b.Id);
            switch(mode)
            {
                case LibrarySave.Create:Require(old==null,"已有同名来源，请升级或另存副本。");break;
                case LibrarySave.Copy:b.Id=KnowledgeExchange.NewId();b.Title=Short(b.Title+" · 副本",80);break;
                case LibrarySave.Replace:
                    Require(b.Id==draft.Original&&old!=null&&(!draft.Imported||draft.CanUpgrade&&Version.Parse(b.Version)>Version.Parse(old.Version)),
                        "只能更新本人的原件或升级到更高版本。");break;
                default:throw new InvalidDataException("保存方式无效。");
            }
            if(!cancelAnalysis&&service.current?.Advice.Pending!=null&&service.AffectsAdvice(b.Id))throw new BookConflict();
            service.WriteBooks(service.personal!.Where(x=>x.Id!=b.Id).Append(b).ToArray(),b.Id);
            return service.LookupVolume("Personal/"+b.Id).Info(service.options!);
        },true);
        public Result<Unit> DeleteLibrary(LibraryDraft draft,bool cancelAnalysis=false)=>LibraryCall(()=>
        {
            service.CheckBook(draft);
            Require(!draft.Imported&&draft.Original!=""&&draft.Original==draft.Library.Id&&service.personal!.Any(x=>x.Id==draft.Original),"请打开本人知识库后再移除。");
            if(!cancelAnalysis&&service.current?.Advice.Pending!=null&&service.AffectsAdvice(draft.Original))throw new BookConflict();
            service.WriteBooks(service.personal!.Where(x=>x.Id!=draft.Original).ToArray(),draft.Original);
            return Unit.Value;
        },true);
        public Result<string> ExportLibrary(LibraryDraft draft,string article="")=>LibraryCall(()=>
        {
            service.CheckBook(draft);
            Require(!draft.Imported&&draft.Original!=""&&draft.Original==draft.Library.Id,"请先保存资料并确认分享范围。");
            var book=service.personal!.Single(x=>x.Id==draft.Original);
            Require(JsonConvert.SerializeObject(book)==JsonConvert.SerializeObject(draft.Library),"内容有未保存的改动，请先保存再导出。");
            string name=DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".auraknowledge";
            var bytes=KnowledgeExchange.Pack(book,article);
            AtomicFileStore.Write(AtomicFileStore.Resolve(service.Exchange(true),name),bytes);
            return name;
        },true);
    }
}
