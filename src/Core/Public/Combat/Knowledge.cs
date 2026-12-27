using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat;

/// <summary>Data only. References use a typed definition (Card:id, Buff:id...) and local article IDs.</summary>
public enum KnowledgeKind { Guide, Experience, Mechanism, Reference }

public sealed class KnowledgeArticle
{
    public string Id {get;set;}="";
    public string Title {get;set;}="";
    public string Chapter {get;set;}="";
    public KnowledgeKind Kind {get;set;}
    public string Summary {get;set;}="";
    public string Body {get;set;}="";
    public string Evidence {get;set;}="";
    public List<string> Objects {get;set;}=new();
    public List<string> Related {get;set;}=new();
    public List<string> Aliases {get;set;}=new();
}

public sealed class KnowledgeLibrary
{
    public int Format {get;set;}=1;
    public string Id {get;set;}="";
    public string Title {get;set;}="";
    public string Summary {get;set;}="";
    public string Author {get;set;}="";
    public string Version {get;set;}="1.0.0";
    public string GameBuild {get;set;}="";
    public List<string> Requires {get;set;}=new();
    public List<KnowledgeArticle> Entries {get;set;}=new();
}

public sealed class LibraryChoice
{
    public string Key {get;set;}="";
    public string Title {get;set;}="";
    public bool Enabled {get;set;}
    public string Edition {get;set;}="";
}

public sealed class LibraryInfo
{
    public string Key {get;internal set;}="";
    public string Provider {get;internal set;}="";
    public string Edition {get;internal set;}="";
    public string Title {get;internal set;}="";
    public string Summary {get;internal set;}="";
    public string Version {get;internal set;}="";
    public string Author {get;internal set;}="";
    public string Unavailable {get;internal set;}="";
    public int Count {get;internal set;}
    public bool Personal {get;internal set;}
    public bool Enabled {get;internal set;}
    public LibraryChoice Select(bool enabled)=>new(){Key=Key,Title=Title,Enabled=enabled,Edition=Edition};
}

/// <summary>Optional capability on ITacticalKnowledgeApi. Registration lasts for the owning module session.</summary>
public interface IKnowledgePublisher
{
    Result<Unit> RegisterLibrary(KnowledgeLibrary library);
    Result<Unit> RegisterLibraryJson(string manifest);
}

/// <summary>Snapshot for the editor. Publishing and replacement require the same owner and revision.</summary>
public sealed class LibraryDraft
{
    internal object? Owner {get;set;}
    internal string Revision {get;set;}="";
    internal string Original {get;set;}="";
    public KnowledgeLibrary Library {get;internal set;}=new();
    public bool Imported {get;internal set;}
    public string Comparison {get;internal set;}="";
    public bool CanUpgrade {get;internal set;}
    public string Unavailable {get;internal set;}="";
}

public sealed class LibraryPage
{
    public LibraryHit[] Items {get;internal set;}=System.Array.Empty<LibraryHit>();
    public string[] Chapters {get;internal set;}=System.Array.Empty<string>();
    public int Total {get;internal set;}
    public int Page {get;internal set;}
    public int PageCount=>(Total+11)/12;
}
public sealed class LibraryHit
{
    public string Badge {get;internal set;}="";
    public string Chapter {get;internal set;}="";
    public string Book {get;internal set;}="";
    public string Key {get;internal set;}="";
    public string Article {get;internal set;}="";
    public string Title {get;internal set;}="";
    public string Source {get;internal set;}="";
    public string Summary {get;internal set;}="";
    public string[] Objects {get;internal set;}=System.Array.Empty<string>();
}

public enum LibrarySave { Create, Replace, Copy }

/// <summary>Local player's knowledge workshop, available through the AuraTools tactical session only.</summary>
public interface IKnowledgeWorkshop
{
    Result<System.IDisposable> PrepareText(string body,System.Action<Result<string>> completed);
    Result<LibraryInfo[]> Libraries(TacticalOptions draft);
    Result<LibraryPage> Browse(string query,string key="",string chapter="",int page=0,bool objectsOnly=false);
    Result<LibraryHit[]> Search(string query,string key="",int page=0);
    Result<KnowledgeArticle> ReadArticle(string key,string article);
    Result<LibraryDraft> Create(string fromLibrary="",string article="");
    Result<LibraryDraft> Excerpt(string message);
    Result<LibraryDraft> OpenLibrary(string key);
    Result<string[]> ExchangeFiles(bool exports=false);
    Result<LibraryDraft> PreviewImport(string file);
    Result<LibraryInfo> SaveLibrary(LibraryDraft draft,LibrarySave mode,bool cancelAnalysis=false);
    Result<Unit> DeleteLibrary(LibraryDraft draft,bool cancelAnalysis=false);
    Result<string> ExportLibrary(LibraryDraft draft,string article="");
}
