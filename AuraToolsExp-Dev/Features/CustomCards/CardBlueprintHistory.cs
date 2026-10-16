using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.IO;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json;

namespace AuraToolsExp.Dll.Features.CustomCards;

[Flags]
internal enum CardBlueprintEditPart { Attributes=1, Graph=2, Artwork=4, All=7 }

/// <summary>One editing history and saved baseline. Begin records intent; Commit verifies the resulting data.</summary>
internal sealed class CardBlueprintHistory
{
    private sealed class Archive
    {
        public int Version=1;
        public List<string> Values=new();
        public int[] Current=Array.Empty<int>(),Baseline=Array.Empty<int>();
        public List<int[]> Undo=new(),Redo=new();
    }
    internal const int MaximumArchiveBytes=16*1024*1024;
    private const int MaximumExpandedBytes=128*1024*1024;
    private sealed class Attributes
    {
        public string Name="",Note="";
        public int Cost,Rarity;
        public bool Targeted,Burnout,Retain;
        public List<string> MigrationReview=new();
    }
    private sealed class Snapshot
    {
        internal string Attributes="",Nodes="",Edges="",Groups="",Collapsed="",Artwork="";
        internal IEnumerable<string> Parts=>new[]{Attributes,Nodes,Edges,Groups,Collapsed,Artwork};
        internal bool SameContent(Snapshot other)=>Attributes==other.Attributes&&Nodes==other.Nodes&&Edges==other.Edges&&Groups==other.Groups&&Artwork==other.Artwork;
    }
    private sealed class StringIdentity : IEqualityComparer<string>
    {
        internal static readonly StringIdentity Instance=new();
        public bool Equals(string? left,string? right)=>ReferenceEquals(left,right);
        public int GetHashCode(string value)=>RuntimeHelpers.GetHashCode(value);
    }
    private readonly List<Snapshot> undo=new(),redo=new();
    private Snapshot? current,baseline,before;
    private CustomCardDocument? owner;
    private CardBlueprintEditPart pending;
    internal int UndoCount=>undo.Count;
    internal int RedoCount=>redo.Count;
    internal bool HasChanges=>current!=null&&baseline!=null&&!current.SameContent(baseline);
    internal bool MatchesContent(CustomCardDocument document)=>current!=null&&current.SameContent(Capture(document,CardBlueprintEditPart.All));
    internal long StoredCharacters
    {
        get
        {
            if(owner!=null)Commit(owner);
            return undo.Concat(redo).Concat(new[]{current,baseline,before}.Where(s=>s!=null).Cast<Snapshot>())
                .SelectMany(s=>s.Parts).Distinct(StringIdentity.Instance).Sum(s=>(long)s.Length);
        }
    }
    internal void Clear(){undo.Clear();redo.Clear();current=baseline=before=null;owner=null;pending=0;}
    internal bool EnsureDocument(CustomCardDocument document)
    {
        if(owner==document)return false;
        Clear();owner=document;current=baseline=Capture(document,CardBlueprintEditPart.All);return true;
    }
    internal void Record(CustomCardDocument document,CardBlueprintEditPart affected)
    {
        EnsureDocument(document);Commit(document);
        before=Capture(document,affected);current=before;pending=affected;
    }
    internal bool Commit(CustomCardDocument document)
    {
        EnsureDocument(document);
        if(before==null)return false;
        var previous=before;var next=Capture(document,pending);before=null;pending=0;current=next;
        if(next.SameContent(previous)&&next.Collapsed==previous.Collapsed)return false;
        undo.Add(previous);if(undo.Count>40)undo.RemoveAt(0);redo.Clear();return true;
    }
    internal void MarkSaved(CustomCardDocument document)
    {
        EnsureDocument(document);Commit(document);current=baseline=Capture(document,CardBlueprintEditPart.All);
    }
    internal bool Undo(CustomCardDocument document)=>Restore(document,undo,redo);
    internal bool Redo(CustomCardDocument document)=>Restore(document,redo,undo);
    internal string Export(CustomCardDocument document)
    {
        EnsureDocument(document);Commit(document);
        current=Capture(document,CardBlueprintEditPart.All);
        var archive=new Archive();var indices=new Dictionary<string,int>(StringComparer.Ordinal);
        int[] Encode(Snapshot snapshot)=>snapshot.Parts.Select(value=>
        {
            if(!indices.TryGetValue(value,out int index)){index=archive.Values.Count;indices.Add(value,index);archive.Values.Add(value);}return index;
        }).ToArray();
        archive.Current=Encode(current!);archive.Baseline=Encode(baseline!);
        archive.Undo=undo.Select(Encode).ToList();archive.Redo=redo.Select(Encode).ToList();
        byte[] bytes=Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(archive));
        if(bytes.Length>MaximumExpandedBytes)throw new InvalidOperationException(TextCatalog.Text("编辑历史超过恢复容量，请主动保存后整理历史。"));
        using var output=new MemoryStream();using(var zip=new GZipStream(output,CompressionLevel.Optimal,true))zip.Write(bytes,0,bytes.Length);
        if(output.Length>MaximumArchiveBytes)throw new InvalidOperationException(TextCatalog.Text("编辑历史超过恢复容量。"));
        return Convert.ToBase64String(output.ToArray());
    }
    internal void Import(CustomCardDocument document,string encoded)
    {
        if(string.IsNullOrEmpty(encoded)){Clear();EnsureDocument(document);return;}
        if(encoded.Length>(MaximumArchiveBytes+2)/3*4)throw new InvalidOperationException(TextCatalog.Text("编辑历史超过恢复容量。"));
        using var input=new MemoryStream(Convert.FromBase64String(encoded));using var zip=new GZipStream(input,CompressionMode.Decompress);
        using var output=new MemoryStream();var buffer=new byte[8192];int count;
        while((count=zip.Read(buffer,0,buffer.Length))>0){if(output.Length+count>MaximumExpandedBytes)throw new InvalidOperationException(TextCatalog.Text("编辑历史展开后超过恢复容量。"));output.Write(buffer,0,count);}
        var archive=JsonConvert.DeserializeObject<Archive>(Encoding.UTF8.GetString(output.ToArray()),new JsonSerializerSettings{MaxDepth=16,TypeNameHandling=TypeNameHandling.None});
        if(archive==null||archive.Version!=1||archive.Values==null||archive.Values.Count>492||archive.Values.Any(v=>v==null)||archive.Undo==null||archive.Redo==null||archive.Undo.Count+archive.Redo.Count>40)
            throw new InvalidOperationException(TextCatalog.Text("编辑历史结构或版本无效。"));
        Snapshot Decode(int[] parts)
        {
            if(parts==null||parts.Length!=6||parts.Any(i=>i<0||i>=archive.Values.Count))throw new InvalidOperationException(TextCatalog.Text("编辑历史索引无效。"));
            return new(){Attributes=archive.Values[parts[0]],Nodes=archive.Values[parts[1]],Edges=archive.Values[parts[2]],Groups=archive.Values[parts[3]],Collapsed=archive.Values[parts[4]],Artwork=archive.Values[parts[5]]};
        }
        var active=Decode(archive.Current);var saved=Decode(archive.Baseline);
        var undoStates=archive.Undo.Select(Decode).ToArray();var redoStates=archive.Redo.Select(Decode).ToArray();
        Clear();owner=document;
        var actual=Capture(document,CardBlueprintEditPart.All);
        if(!actual.SameContent(active)||actual.Collapsed!=active.Collapsed){Clear();throw new InvalidOperationException(TextCatalog.Text("编辑历史与恢复蓝图不一致。"));}
        current=active;baseline=saved;undo.AddRange(undoStates);redo.AddRange(redoStates);
    }
    private Snapshot Capture(CustomCardDocument document,CardBlueprintEditPart affected)
    {
        var result=new Snapshot{Attributes=current?.Attributes??"",Nodes=current?.Nodes??"",Edges=current?.Edges??"",Groups=current?.Groups??"",Collapsed=current?.Collapsed??"",Artwork=current?.Artwork??""};
        string Share(string value,string? old)=>value==old?old!:value;
        if(current==null||(affected&CardBlueprintEditPart.Attributes)!=0)
            result.Attributes=Share(JsonConvert.SerializeObject(new Attributes{Name=document.Name,Note=document.Note,Cost=document.Cost,Rarity=document.Rarity,
                Targeted=document.Targeted,Burnout=document.Burnout,Retain=document.Retain,MigrationReview=document.MigrationReview}),current?.Attributes);
        if(current==null||(affected&CardBlueprintEditPart.Graph)!=0)
        {
            result.Nodes=Share(JsonConvert.SerializeObject(document.Graph.Nodes),current?.Nodes);
            result.Edges=Share(JsonConvert.SerializeObject(document.Graph.Edges),current?.Edges);
            result.Groups=Share(JsonConvert.SerializeObject(document.Graph.Groups.Select(g=>new{g.Id,g.Name})),current?.Groups);
            result.Collapsed=Share(JsonConvert.SerializeObject(document.Graph.Groups.Where(g=>g.Collapsed).Select(g=>g.Id).OrderBy(id=>id,StringComparer.Ordinal)),current?.Collapsed);
        }
        if(current==null||(affected&CardBlueprintEditPart.Artwork)!=0)result.Artwork=Share(JsonConvert.SerializeObject(document.Artwork),current?.Artwork);
        return result;
    }
    private bool Restore(CustomCardDocument document,List<Snapshot> from,List<Snapshot> to)
    {
        EnsureDocument(document);Commit(document);if(from.Count==0)return false;
        var next=from[from.Count-1];
        var attributes=JsonConvert.DeserializeObject<Attributes>(next.Attributes)!;
        var graph=new CardBlueprint{Nodes=JsonConvert.DeserializeObject<List<CardGraphNode>>(next.Nodes)!,Edges=JsonConvert.DeserializeObject<List<CardGraphEdge>>(next.Edges)!,Groups=JsonConvert.DeserializeObject<List<CardGraphGroup>>(next.Groups)!};
        var collapsed=new HashSet<string>(JsonConvert.DeserializeObject<string[]>(next.Collapsed)!,StringComparer.Ordinal);
        foreach(var group in graph.Groups)group.Collapsed=collapsed.Contains(group.Id);
        var artwork=JsonConvert.DeserializeObject<CustomCardArtwork>(next.Artwork)!;
        to.Add(current!);from.RemoveAt(from.Count-1);
        graph.PanX=document.Graph.PanX;graph.PanY=document.Graph.PanY;graph.Zoom=document.Graph.Zoom;graph.HasView=document.Graph.HasView;
        document.Name=attributes.Name;document.Note=attributes.Note;document.Cost=attributes.Cost;document.Rarity=attributes.Rarity;
        document.Targeted=attributes.Targeted;document.Burnout=attributes.Burnout;document.Retain=attributes.Retain;
        document.MigrationReview=attributes.MigrationReview;document.Graph=graph;document.Artwork=artwork;
        current=next;return true;
    }
}
