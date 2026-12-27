using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Combat.Tactics;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Combat.Tests;

internal static partial class TacticalChecks
{
    private static void LibraryChecks(string root)
    {
        var scopes=new ScopeCatalog("libraries",4,Console.WriteLine);
        var tools=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var author=new SessionAccess(scopes,"Moon","Runtime",Console.WriteLine);
        using var service=new TacticalService(root,scopes,new SimulationService(scopes,new Source()),()=>null);
        var api=service.Bind(tools);var workshop=(IKnowledgeWorkshop)api;
        var draft=Ok(api.Load());
        LibraryInfo[] All()=>Ok(workshop.Libraries(draft));
        var game=All().Single();
        Require(game.Enabled&&game.Count>=900,"Missing game index.");
        var match=Ok(workshop.Search("聚雷术",game.Key)).First(x=>x.Title=="聚雷术");
        var card=Ok(workshop.ReadArticle(game.Key,match.Article));
        Require(card.Body.Contains("2层")&&card.Body.Contains("14点"),"Dynamic slots shifted.");
        var book=new KnowledgeLibrary{Id="Study",Title="验证资料",Entries=new()
        {
            new(){Id="Twin1",Title="同名",Body="不能混淆",Chapter="第一章",Aliases=new(){"Starlight"},Objects=new(){"Card:Moon_Z1"}},
            new(){Id="Twin2",Title="同名",Body="来自另一张牌",Chapter="第二章",Objects=new(){"Card:Moon_Z2"}},
            new(){Id="Note",Title="日记",Body="经验",Chapter="第二章",Related=new(){"Twin2"}}
        }};
        var publisher=(IKnowledgePublisher)service.Knowledge.Bind(author);
        Ok(publisher.RegisterLibrary(book));int revision=service.Knowledge.Revision;
        Ok(publisher.RegisterLibraryJson(JsonConvert.SerializeObject(book)));
        Require(service.Knowledge.Revision==revision&&!publisher.RegisterLibrary(null!).IsSuccess&&
            !publisher.RegisterLibraryJson("[null]").IsSuccess&&!publisher.RegisterLibraryJson("{\"$type\":\"X\"}").IsSuccess,"Non-idempotent or invalid registration.");
        book.Entries[0].Title="不可变";
        Require(!publisher.RegisterLibrary(book).IsSuccess&&Ok(workshop.ReadArticle("Moon/Study","Twin1")).Title=="同名","Publisher mutated frozen content.");
        var volume=service.Knowledge.Volumes.Single();
        var dir=new KnowledgeDirectory(new[]{volume},new[]{"Card:Moon_Z2"});
        Require(dir.Find("同名").First().entry.Id=="Twin2"&&dir.Find("starlight").First().entry.Id=="Twin1"&&
            !dir.Related(0,0).Any()&&dir.Related(0,1).Single().entry.Id=="Note","Homonyms or aliases were merged.");
        var found=Ok(workshop.Browse("同名　ＳＴＡＲ","Moon/Study",page:8));
        Require(found.Page==0&&found.Total==1&&found.Items.Single().Article=="Twin1"&&found.Chapters.Length==2&&
            Ok(workshop.Browse("同名 经验","Moon/Study")).Total==0,"Catalog ignored a term or normalization.");
        Require(Ok(workshop.Browse("","Moon/Study","第二章",objectsOnly:true)).Items.Single().Article=="Twin2"&&
            Ok(workshop.Browse("日记","Moon/Study",objectsOnly:true)).Total==0&&Ok(workshop.Search("同名","Moon/Study",1)).Length==0,
            "Chapter or association was filtered after pagination.");
        var tail=Ok(workshop.Browse("",game.Key,page:9000));
        Require(tail.Total==game.Count&&tail.Page==tail.PageCount-1&&tail.Items.Length==game.Count-tail.Page*12,"Incorrect last page.");
        Require(KnowledgeSearch.For(volume).Indexed,"Windows SQLite FTS index unavailable.");
        var picked=All().Single(x=>x.Key=="Moon/Study");draft.Libraries.Add(picked.Select(true));
        Require(Ok(api.PreviewPrompt(draft)).Contains("验证资料"),"Selected module omitted.");
        var copy=Ok(workshop.Create("Moon/Study","Twin2"));
        Require(copy.Library.Entries.Count==1&&copy.Library.Requires.Contains("Moon"),"Excerpt lost dependencies.");
        var path=Path.Combine(root,"Tactics","Exchange","Knowledge");
        var inbox=Path.Combine(path,"Inbox");Directory.CreateDirectory(inbox);
        string source=Path.Combine(inbox,"手册.md");
        File.WriteAllText(source,"# 第一章\n"+new string('词',5999)+"🔮取舍\n## 第二章\n记住队友");
        var message=new string('甲',5999)+"🔮"+new string('乙',11759);
        var fragments=Ok(workshop.Excerpt(message)).Library.Entries;
        Require(fragments.Count==3&&fragments.All(a=>a.Body.Length<=6000&&!char.IsSurrogate(a.Body.Last()))&&
            string.Concat(fragments.Select(a=>a.Body))==message&&fragments[0].Related.Single()==fragments[1].Id,
            "Full length consultation did not survive as linked, editable notes.");
        var notes=Ok(workshop.PreviewImport("手册.md"));
        Require(notes.Library.Entries.Count==3&&notes.Library.Entries[1].Body=="🔮取舍","Long lines truncated at a surrogate.");
        var info=Ok(workshop.SaveLibrary(notes,LibrarySave.Create));
        Require(!info.Enabled&&!workshop.SaveLibrary(copy,LibrarySave.Create).IsSuccess,"Stale draft survived.");
        var stored=Ok(workshop.OpenLibrary(info.Key));
        var excerpt=Ok(workshop.ExportLibrary(stored,stored.Library.Entries.Last().Id));
        var all=Ok(workshop.ExportLibrary(stored));
        foreach(var file in new[]{excerpt,all})File.Copy(Path.Combine(path,"Outbox",file),Path.Combine(inbox,file));
        Require(Ok(workshop.PreviewImport(excerpt)).Library.Entries.Single().Body=="记住队友","Excerpt disclosed extra pages.");
        var same=Ok(workshop.PreviewImport(all));
        Require(!same.CanUpgrade&&same.Comparison!=""&&!workshop.SaveLibrary(same,LibrarySave.Replace).IsSuccess,"Replaced original without upgrade.");
        draft.Libraries.Add(info.Select(true));Ok(api.Apply(draft));draft=Ok(api.Load());
        Require(All().Single(x=>x.Personal).Enabled,"Selection lost after apply.");
        stored.Library.Entries[0].Body="取消旧版导出";
        Require(!workshop.ExportLibrary(stored).IsSuccess,"Disclosed pre-edit version.");
        Ok(workshop.DeleteLibrary(Ok(workshop.OpenLibrary(info.Key))));
        var again=Ok(workshop.SaveLibrary(Ok(workshop.PreviewImport(all)),LibrarySave.Create));
        Require(!again.Enabled&&again.Edition!=info.Edition&&!Ok(api.PreviewPrompt(draft)).Contains(info.Title),"Re-import reused permission.");
        var newer=Ok(workshop.OpenLibrary(info.Key)).Library;newer.Version="2.0.0";newer.Entries.RemoveAt(0);
        File.WriteAllBytes(Path.Combine(inbox,"new.auraknowledge"),KnowledgeExchange.Pack(newer,""));
        var update=Ok(workshop.PreviewImport("new.auraknowledge"));
        Require(update.CanUpgrade&&update.Comparison.Contains("移除 1"),"Upgrade diff missing.");
        Ok(workshop.SaveLibrary(update,LibrarySave.Replace));
        Require(Ok(workshop.SaveLibrary(Ok(workshop.PreviewImport(all)),LibrarySave.Copy)).Key!=again.Key,"Fork replaced original.");
        var archive=Path.Combine(inbox,"bad.auraknowledge");
        using(var zip=ZipFile.Open(archive,ZipArchiveMode.Create))
        {
            zip.CreateEntry("Knowledge.json");zip.CreateEntry("../outside.md");
        }
        Require(!workshop.PreviewImport("bad.auraknowledge").IsSuccess&&!File.Exists(Path.Combine(path,"outside.md"))&&
            !workshop.PreviewImport("../bad.md").IsSuccess,"Untrusted archive accepted.");
        var declared=new SessionAccess(scopes,"Pages","Runtime",Console.WriteLine);
        PublishedFile Data(string name,string text)
        {
            string filePath=Path.Combine(root,name);
            File.WriteAllText(filePath,text);
            return new PublishedFile(filePath,"resource",new FileInfo(filePath).Length,AtomicFileStore.Fingerprint(filePath));
        }
        var manifest=new KnowledgeLibrary{Id="Foreign",Title="文件资料",Entries=new(){new(){Id="A",Title="章节",Chapter="一"}}};
        var files=new Dictionary<string,PublishedFile>
        {
            ["Resources/Knowledge/Foreign/Knowledge.json"]=Data("Knowledge.json",JsonConvert.SerializeObject(manifest)),
            ["Resources/Knowledge/Foreign/Chapters/A.md"]=Data("A.md","只从验证文件读取")
        };
        service.Knowledge.Files=_=>files;
        service.Knowledge.Bind(declared);
        Require(Ok(workshop.ReadArticle("Pages/Foreign","A")).Body.Contains("验证文件"),"Verified resource discovery failed.");
        declared.Close();author.Close();
        Require(!workshop.ReadArticle("Pages/Foreign","A").IsSuccess&&!workshop.ReadArticle("Moon/Study","Twin1").IsSuccess&&
            All().Single(x=>x.Key=="Moon/Study").Unavailable!=""&&!Ok(api.PreviewPrompt(draft)).Contains("验证资料"),"Closed provider still visible.");
        var dynamic=new List<(string,string,string,string,string,string)>{("Live","1.0.0","Card","Live_1","测试条目","说明")};
        service.NativeLibrary=()=>dynamic;service.InvalidateBooks();
        Require(All().Any(x=>x.Key=="Live/Rules"),"Missing live object.");
        dynamic.Clear();service.InvalidateBooks();
        Require(!All().Any(x=>x.Key=="Live/Rules"),"Withdrawn object still visible.");
        tools.Close();
        Console.WriteLine("PASS knowledge generation, SQLite, module registration, export, consent, update and withdrawal.");
    }
}
