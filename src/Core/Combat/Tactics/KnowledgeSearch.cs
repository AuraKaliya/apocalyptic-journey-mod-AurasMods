using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Tactics;

// The Windows player already has SQLite. The FTS table lives only for the lifetime of this immutable edition.
// No native extension loading, disk paths, untrusted SQL, network or downloaded embeddings.
internal sealed class KnowledgeSearch : SafeHandle
{
    private const string Sql="winsqlite3.dll";
    [DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_open(byte[] name,out IntPtr db);
    [DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int size,out IntPtr query,IntPtr tail);
    [DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_finalize(IntPtr query);
    [DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_reset(IntPtr query);
    [DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_step(IntPtr query);
    [DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_bind_text(IntPtr query,int slot,byte[] value,int len,IntPtr free);
    [DllImport(Sql,CallingConvention=CallingConvention.Cdecl)]private static extern int sqlite3_column_int(IntPtr query,int column);
    public override bool IsInvalid=>handle==IntPtr.Zero;
    protected override bool ReleaseHandle()=>sqlite3_close_v2(handle)==0;
    private static readonly ConditionalWeakTable<KnowledgeVolume,KnowledgeSearch> cache=new();
    private readonly string[] names,titles,body;
    private bool indexed;
    internal bool Indexed=>indexed;
    internal static KnowledgeSearch For(KnowledgeVolume volume)=>cache.GetValue(volume,v=>new KnowledgeSearch(v));
    private static string Normalize(string value)=>value.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
    private static IEnumerable<string> Tokens(string text)
    {
        foreach(Match m in Regex.Matches(text,@"[\p{L}\p{N}]+"))
        {
            string word=m.Value;
            if(word.All(x=>x<128)){yield return word;continue;}
            for(int i=0;i<word.Length;i++)
            {
                if(char.IsSurrogate(word[i]))continue;
                yield return "u"+((int)word[i]).ToString("x");
                if(i+1<word.Length&&!char.IsSurrogate(word[i+1]))yield return "p"+((int)word[i]).ToString("x")+"u"+((int)word[i+1]).ToString("x");
            }
        }
    }
    private static void Ensure(bool ok){if(!ok)throw new InvalidOperationException("SQLite knowledge query unavailable.");}
    private void Statement(string text,Action<IntPtr>? execute=null)
    {
        var sql=Encoding.UTF8.GetBytes(text);
        Ensure(sqlite3_prepare_v2(handle,sql,sql.Length,out var q,IntPtr.Zero)==0);
        try{if(execute==null)Ensure(sqlite3_step(q)==101);else execute(q);}
        finally{sqlite3_finalize(q);}
    }
    private static void Bind(IntPtr query,string text)
    {
        var value=Encoding.UTF8.GetBytes(text+"\0");
        Ensure(sqlite3_bind_text(query,1,value,value.Length-1,new IntPtr(-1))==0);
    }
    private KnowledgeSearch(KnowledgeVolume volume):base(IntPtr.Zero,true)
    {
        var entries=volume.Data.Entries;
        names=entries.Select(a=>Normalize(a.Title)).ToArray();
        titles=entries.Select(a=>Normalize(a.Title+" "+string.Join(" ",a.Aliases))).ToArray();
        body=entries.Select((a,i)=>Normalize(titles[i]+" "+a.Chapter+" "+a.Summary+" "+a.Body)).ToArray();
    }
    private bool attempted;
    private void EnsureIndex()
    {
        if(attempted)return;
        attempted=true;
        try
        {
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT)return;
            Ensure(sqlite3_open(Encoding.ASCII.GetBytes(":memory:\0"),out var db)==0);
            SetHandle(db);
            Statement("PRAGMA temp_store=MEMORY");
            try{Statement("CREATE VIRTUAL TABLE pages USING fts5(terms)");}
            catch(InvalidOperationException){Statement("CREATE VIRTUAL TABLE pages USING fts4(terms)");}
            Statement("BEGIN");
            Statement("INSERT INTO pages(terms) VALUES(?)",q=>
            {
                foreach(var text in body)
                {
                    Bind(q,string.Join(" ",Tokens(text).Distinct()));
                    Ensure(sqlite3_step(q)==101);Ensure(sqlite3_reset(q)==0);
                }
            });
            Statement("COMMIT");indexed=true;
        }
        catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or BadImageFormatException)
        {indexed=false;}
    }

    // Player lookup expects all terms. Model exploration below deliberately allows partial matches.
    internal static string[] Query(string value)=>Regex.Matches(Normalize(value),@"[\p{L}\p{N}\p{M}]+")
        .Cast<Match>().Select(m=>m.Value).Distinct().DefaultIfEmpty(value.Trim()).ToArray();
    internal int Rank(int row,string[] words)
    {
        int score=0;
        foreach(var word in words)
        {
            int part=names[row]==word?500:names[row].StartsWith(word,StringComparison.Ordinal)?240:
                names[row].Contains(word)?160:titles[row].Contains(word)?100:body[row].Contains(word)?10:0;
            if(part==0)return 0;
            score+=part;
        }
        return score;
    }

    internal IEnumerable<(int row,int rank)> Match(string text)
    {
        string raw=Normalize(text.Trim());
        if(raw=="")return Enumerable.Range(0,body.Length).Select(i=>(i,0));
        string[] words=Regex.Matches(raw,@"[\p{L}\p{N}]+").Cast<Match>().Select(x=>x.Value).Take(32).ToArray();
        var terms=words.SelectMany(w=>w.Length<2||w.All(x=>x<128)?new[]{w}:Enumerable.Range(0,w.Length-1).Select(i=>w.Substring(i,2)))
            .Where(t=>!t.Any(char.IsSurrogate)).Distinct().Take(64).ToArray();
        var rows=new HashSet<int>();
        lock(this)
        {
            EnsureIndex();
            if(indexed&&terms.Length>0)
                try
                {
                    Statement("SELECT rowid FROM pages WHERE terms MATCH ?",q=>
                    {
                        Bind(q,string.Join(" OR ",terms.SelectMany(Tokens).Where(t=>t.StartsWith("p",StringComparison.Ordinal)||terms.Any(k=>k.Length==1)||t.All(c=>c<128)&&!t.StartsWith("u",StringComparison.Ordinal)).Select(t=>"\""+t+"\"*")));
                        int rc;while((rc=sqlite3_step(q))==100)rows.Add(sqlite3_column_int(q,0)-1);
                        Ensure(rc==101);
                    });
                }
                catch(InvalidOperationException){indexed=false;}
        }
        // Exact title and aliases remain discoverable with partial tokenizers and mixed scripts.
        var found=new List<(int,int)>();
        for(int i=0;i<body.Length;i++)
        {
            if(indexed&&!rows.Contains(i)&&!body[i].Contains(raw)&&!terms.Any(t=>titles[i].Contains(t)))continue;
            int score=titles[i].Contains(raw)?100:body[i].Contains(raw)?55:0;
            score+=terms.Sum(t=>titles[i].Contains(t)?12:body[i].Contains(t)?2:0);
            if(score>0)found.Add((i,score));
        }
        return found;
    }
}

internal sealed partial class KnowledgeDirectory
{
    internal readonly KnowledgeVolume[] Books;
    internal readonly HashSet<string> Focus;
    internal KnowledgeDirectory(KnowledgeVolume[] books,IEnumerable<string> objects)
    {Books=books;Focus=new HashSet<string>(objects,StringComparer.Ordinal);}
    internal IEnumerable<(int book,int page,KnowledgeArticle entry)> Find(string query)
    {
        if(string.IsNullOrWhiteSpace(query)&&Focus.Count==0)
            return Books.SelectMany((v,i)=>v.Data.Entries.Select((e,n)=>(i,n,e)));
        return Books.SelectMany((v,i)=>KnowledgeSearch.For(v).Match(query).Select(hit=>
        {
            var entry=v.Data.Entries[hit.row];
            return (book:i,page:hit.row,entry,score:hit.rank+(entry.Objects.Any(Focus.Contains)?18:0));
        })).OrderByDescending(x=>x.score).ThenBy(x=>x.book).ThenBy(x=>x.page).Select(x=>(x.book,x.page,x.entry));
    }
    internal IEnumerable<(int book,int page,KnowledgeArticle entry)> Related(int book,int page)
    {
        var from=Books[book].Data.Entries[page];
        return Books.SelectMany((v,i)=>v.Data.Entries.Select((e,n)=>(book:i,page:n,entry:e)))
            .Where(x=>(x.book!=book||x.page!=page)&&(x.book==book&&(from.Related.Contains(x.entry.Id)||x.entry.Related.Contains(from.Id))
                ||x.entry.Objects.Any(from.Objects.Contains)));
    }
    internal static string Source(KnowledgeVolume v,KnowledgeArticle a)=>
        (v.Personal?"本地资料":v.Provider=="Game"?"游戏本体":v.Provider)+" · "+v.Data.Title+" "+v.Data.Version+" · "+a.Chapter+" · "+
        (a.Kind switch{KnowledgeKind.Mechanism=>"机制声明",KnowledgeKind.Experience=>"个人经验",KnowledgeKind.Reference=>"表内说明",_=>"攻略参考"});
}
internal sealed partial class TacticalService
{
    private sealed partial class Bound
    {
        public Result<LibraryHit[]> Search(string query,string key="",int page=0)=>LibraryCall(()=>
        {
            var result=Page(query,key,"",page,false);
            return page==result.Page?result.Items:Array.Empty<LibraryHit>();
        });
        public Result<LibraryPage> Browse(string query,string key="",string chapter="",int page=0,bool objectsOnly=false)=>
            LibraryCall(()=>Page(query,key,chapter,page,objectsOnly));

        private LibraryPage Page(string query,string key,string chapter,int page,bool objectsOnly)
        {
            KnowledgeFormat.Require(query is {Length:<=240}&&page is >=0 and <=10000,"搜索内容过长或页码无效。");
            var books=service.Shelf().Where(v=>v.Reason==""&&(key==""||v.Key==key)).ToArray();
            string[]? words=string.IsNullOrWhiteSpace(query)?null:KnowledgeSearch.Query(query!);
            var chapters=new HashSet<string>(StringComparer.Ordinal);
            var matches=new List<(KnowledgeVolume book,KnowledgeArticle article,int score)>();
            foreach(var volume in books)
            {
                var index=words==null?null:KnowledgeSearch.For(volume);
                var entries=volume.Data.Entries;
                for(int n=0;n<entries.Count;n++)
                {
                    var entry=entries[n];
                    if(objectsOnly&&entry.Objects.Count==0)continue;
                    if(entry.Chapter.Length>0)chapters.Add(entry.Chapter);
                    if(chapter!=""&&entry.Chapter!=chapter)continue;
                    int score=index?.Rank(n,words!)??1;
                    if(score>0)matches.Add((volume,entry,score));
                }
            }
            page=Math.Min(page,Math.Max(0,matches.Count-1)/12);
            var sorted=words==null?matches.AsEnumerable():matches.OrderByDescending(m=>m.score);
            return new LibraryPage
            {
                Page=page,Total=matches.Count,Chapters=chapters.OrderBy(c=>c,StringComparer.Ordinal).ToArray(),
                Items=sorted.Skip(page*12).Take(12).Select(x=>
                {
                    var v=x.book;var a=x.article;
                    var badge=a.Chapter;
                    var preview=a.Summary!=""?a.Summary:a.Body;
                    if(!v.Personal&&a.Summary!=""&&a.Body.StartsWith(a.Summary+"\n",StringComparison.Ordinal))
                    {
                        preview=a.Body.Substring(a.Summary.Length+1).Split('\n')[0];
                        var cost=a.Summary.Split(new[]{" · "},StringSplitOptions.None).FirstOrDefault(s=>s.StartsWith("表内费用 ",StringComparison.Ordinal));
                        if(cost!=null)badge=cost.Substring("表内费用 ".Length)+" 费 · "+a.Chapter;
                    }
                    return new LibraryHit{Key=v.Key,Book=v.Data.Title,Chapter=a.Chapter,Article=a.Id,Title=a.Title,Badge=badge,
                        Summary=Short(preview,100),Objects=a.Objects.ToArray(),Source=KnowledgeDirectory.Source(v,a)};
                }).ToArray()
            };
        }
    }
}
