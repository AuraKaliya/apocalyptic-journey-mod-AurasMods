using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Content.Catalog;
using Newtonsoft.Json.Linq;

namespace Aura.Tests;

internal sealed class ContentTableFixture : INativeContentBoundary, INativeCardPackSelection
{
    internal static Dictionary<string,string> Fields(params string[] pairs)
    {
        var fields=new Dictionary<string,string>(StringComparer.Ordinal);
        for (int i=0;i<pairs.Length;i+=2) fields.Add(pairs[i],pairs[i+1]);
        return fields;
    }

    internal static void RequireModules(IEnumerable<string> paths, IReadOnlyCollection<string> log)
    {
        foreach (var package in paths)
        {
            var provider = Path.GetFileName(package);
            var packageManifest = JObject.Parse(File.ReadAllText(Path.Combine(package, "CorePackage.json")));
            var expected = packageManifest["modules"]!.Select(module => (string)module["id"]!).OrderBy(id => id, StringComparer.Ordinal);
            string prefix = $"event=module.activated provider={provider} module=";
            var actual = log.Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
                .Select(line => {
                    int end=line.IndexOf(' ',prefix.Length);
                    return end<0 ? line.Substring(prefix.Length) : line.Substring(prefix.Length,end-prefix.Length);
                }).OrderBy(id => id, StringComparer.Ordinal);
            if (!expected.SequenceEqual(actual))
                throw new Exception($"Unexpected active modules for {provider}. Expected {string.Join(",", expected)}, got {string.Join(",", actual)}.");
        }
    }

    private readonly bool readPublishedTables;
    private readonly HashSet<(ContentKind Kind,string Id)> publishedRows=new();
    internal readonly List<NativeDefinition> AdditionalRows=new();
    internal readonly Dictionary<string,string> Careers=new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string> CareerImages=new(StringComparer.Ordinal);
    internal ContentTableFixture(bool readPublishedTables = false) => this.readPublishedTables = readPublishedTables;
    internal readonly Dictionary<string,IReadOnlyDictionary<string,string>> Live = new Dictionary<string,IReadOnlyDictionary<string,string>>();
    internal bool RejectNext { get; set; }
    internal Func<string,bool?>? PackSelection {get;set;}
    public bool? IsLocalPackEnabled(string id)=>PackSelection?.Invoke(id);
    public string Locale=>"zh-CN";
    public IEnumerable<NativeDefinition> Read(IEnumerable<ContentPackage> packages)
    {
        publishedRows.Clear();
        foreach(var row in AdditionalRows){publishedRows.Add((row.Kind,row.Id));yield return row;}
        foreach(var role in Careers)
        {
            publishedRows.Add((ContentKind.Career,role.Key));
            var data=Fields("Id",role.Key,"Name",role.Value);
            if(CareerImages.TryGetValue(role.Key,out var image))data["CareerImage"]=image;
            yield return new NativeDefinition(ContentKind.Career,role.Key,ContentSource.Game,"Game",data);
        }
        var baseFields=Fields("Id","card_3","Name","原名","Name_en","Original","Name_ja","","Description","第一行\\n第二行","Rarity","1","Type","技能牌","Icon","OldArt");
        Live["card_3"]=baseFields; yield return new NativeDefinition(ContentKind.Card,"card_3",ContentSource.Game,"Game",baseFields);
        foreach (var pkg in packages)
        {
            if (readPublishedTables)
            {
                foreach (var row in ReadPublishedTables(pkg))
                {
                    if (row.Kind == ContentKind.Card) Live[row.Id] = row.Fields;
                    else publishedRows.Add((row.Kind,row.Id));
                    yield return row;
                }
                continue;
            }
            string id=pkg.Folder+"_Atlas_Brush"; var fields=Fields("Id",id,"Name","绘图笔","Rarity","1");
            Live[id]=fields; yield return new NativeDefinition(ContentKind.Card,id,ContentSource.Package,pkg.Provider,fields);
        }
    }
    private static IEnumerable<NativeDefinition> ReadPublishedTables(ContentPackage package)
    {
        var game = Assembly.Load("Witch.Core");
        var readerType = game.GetType("ExcelTableReader", true)!;
        var reader = FormatterServices.GetUninitializedObject(readerType);
        var dataType = game.GetType("GameConfigData", true)!;
        var tables = (Array)typeof(GameContentBoundary).GetField("Tables", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        foreach (System.Runtime.CompilerServices.ITuple mapping in tables)
        {
            var kind = (ContentKind)mapping[0]!;
            var folder = (string)mapping[2]!;
            object? combined = null;
            foreach (string directory in new[] { $"Data/{folder}/", $"Text/{folder}/" })
                foreach (var file in package.Files.Where(p => p.Key.StartsWith(directory, StringComparison.Ordinal) && p.Key.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    using var table = (DataTable)readerType.GetMethod("ReadCsvWindows")!.Invoke(reader, new object[] { file.Value.FullPath })!;
                    string prefix = package.Folder + "_" + Path.GetFileNameWithoutExtension(file.Key);
                    var part = Activator.CreateInstance(dataType, new object[] { table, prefix });
                    combined = dataType.GetMethod("Concat")!.Invoke(null, new[] { combined, part });
                }
            if (combined == null) continue;
            var rows = (Dictionary<string, Dictionary<string, string>>)dataType.GetField("dataDic")!.GetValue(combined)!;
            foreach (var row in rows) yield return new NativeDefinition(kind, row.Key, ContentSource.Package, package.Provider, row.Value);
        }
    }
    public bool Cached(ContentKind kind,string id)=>kind==ContentKind.Card?Live.ContainsKey(id):publishedRows.Contains((kind,id));
    public (bool?,bool?) Admission(ContentKind kind,string id,IReadOnlyDictionary<string,string> fields)=>(true,true);
    public Result<Unit> Apply(ContentKind kind,string id,IReadOnlyDictionary<string,string>? original,
        IReadOnlyDictionary<string,string>? before,IReadOnlyDictionary<string,string>? after)
    {
        if (RejectNext) { RejectNext=false; return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Fixture native row is unavailable."); }
        if(kind!=ContentKind.Card)
        {
            if(after==null)publishedRows.Remove((kind,id));else publishedRows.Add((kind,id));
        }
        else if(after==null)Live.Remove(id);else Live[id]=after;
        return Result<Unit>.Success(Unit.Value);
    }
    public void Close() { }
}
