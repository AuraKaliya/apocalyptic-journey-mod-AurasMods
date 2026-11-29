using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace AuraToolsExp.Dll.Features.CustomCards;

[JsonConverter(typeof(StringEnumConverter))]
public enum CardBlueprintReferenceKind { State, Artwork }

/// <summary>Advisory authoring information, never an alternative source of executable references.</summary>
public sealed class CardBlueprintReference
{
    public CardBlueprintReferenceKind Kind { get; set; }
    public string Id { get; set; }="";
    public string Name { get; set; }="";
    public string OwnerId { get; set; }="";
    public string OwnerName { get; set; }="";
    public string ObservedVersion { get; set; }="";
}

internal sealed class CardBlueprintReferenceResolution
{
    internal bool Available;
    internal string Name="",OwnerId="",OwnerName="",ObservedVersion="";
}

internal sealed class CardBlueprintDependency
{
    internal CardBlueprintReference Reference=new();
    internal bool Required,Available,SourceChanged,SourceVerified;
    internal string[] NodeIds=Array.Empty<string>();
}

internal sealed class CardBlueprintDependencyReport
{
    internal bool EmbeddedArtwork;
    internal IReadOnlyList<CardBlueprintDependency> Items=Array.Empty<CardBlueprintDependency>();
    internal bool BlocksCraft=>Items.Any(i=>i.Required&&!i.Available);
    internal string Summary=> (EmbeddedArtwork?TextCatalog.Text("像素卡面已随蓝图携带；"):"")+
        (Items.Count==0?TextCatalog.Text("没有外部资源引用。"):TextCatalog.Text("引用 {0} 项资源；制作所需缺失 {1} 项，未使用引用缺失 {2} 项。", Items.Count, Items.Count(i=>i.Required&&!i.Available), Items.Count(i=>!i.Required&&!i.Available)));
}

internal static class CardBlueprintDependencies
{
    internal static CardBlueprintDependencyReport Analyze(CustomCardDocument document,
        Func<CardBlueprintReferenceKind,string,CardBlueprintReferenceResolution> resolve)
    {
        var active=ActiveNodes(document.Graph);
        var references=new List<CardBlueprintDependency>();
        foreach(var group in document.Graph.Nodes.Where(n=>CardNodeCatalog.RequiresState(n)&&!string.IsNullOrWhiteSpace(n.ResourceId)).GroupBy(n=>n.ResourceId,StringComparer.Ordinal))
            references.Add(new(){Reference=new(){Kind=CardBlueprintReferenceKind.State,Id=group.Key},Required=group.Any(n=>active.Contains(n.Id)),NodeIds=group.Select(n=>n.Id).ToArray()});
        if(!document.Artwork.UsePixels&&!string.IsNullOrWhiteSpace(document.Artwork.TemplateIcon))
            references.Add(new(){Reference=new(){Kind=CardBlueprintReferenceKind.Artwork,Id=document.Artwork.TemplateIcon},Required=true});
        foreach(var item in references)
        {
            var actual=resolve(item.Reference.Kind,item.Reference.Id);
            var recorded=document.References?.FirstOrDefault(r=>r.Kind==item.Reference.Kind&&r.Id==item.Reference.Id);
            item.Available=actual.Available;
            item.SourceVerified=actual.OwnerId.Length>0;
            item.SourceChanged=recorded!=null&&recorded.OwnerId.Length>0&&actual.OwnerId.Length>0&&recorded.OwnerId!=actual.OwnerId;
            item.Reference.Name=actual.Available&&actual.Name.Length>0?actual.Name:!string.IsNullOrWhiteSpace(recorded?.Name)?recorded!.Name:actual.Name.Length>0?actual.Name:item.Reference.Id;
            item.Reference.OwnerId=actual.OwnerId.Length>0?actual.OwnerId:recorded?.OwnerId??"";
            item.Reference.OwnerName=actual.OwnerId.Length>0?actual.OwnerName:recorded?.OwnerName??"";
            item.Reference.ObservedVersion=actual.OwnerId.Length>0?actual.ObservedVersion:recorded?.ObservedVersion??"";
        }
        return new(){EmbeddedArtwork=document.Artwork.UsePixels,Items=references.OrderByDescending(i=>i.Required&&!i.Available).ThenBy(i=>i.Reference.Kind).ThenBy(i=>i.Reference.Id,StringComparer.Ordinal).ToArray()};
    }

    internal static HashSet<string> ActiveNodes(CardBlueprint graph)
    {
        var nodes=graph.Nodes.GroupBy(n=>n.Id).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.Ordinal);
        var ports=nodes.ToDictionary(p=>p.Key,p=>CardNodeCatalog.Ports(p.Value));
        var valid=graph.Edges.Where(e=>nodes.ContainsKey(e.From)&&nodes.ContainsKey(e.To)&&
            ports[e.From].Any(p=>p.Output&&p.Id==e.Output&&ports[e.To].Any(q=>!q.Output&&q.Id==e.Input&&q.Type==p.Type))).ToArray();
        var outgoing=valid.Where(e=>ports[e.From].Any(p=>p.Output&&p.Id==e.Output&&p.Type==CardPortType.Execution)).ToLookup(e=>e.From);
        var incoming=valid.Where(e=>ports[e.From].Any(p=>p.Output&&p.Id==e.Output&&p.Type!=CardPortType.Execution)).ToLookup(e=>e.To);
        var active=new HashSet<string>(StringComparer.Ordinal);
        var pending=new Stack<string>(nodes.Values.Where(n=>n.Kind==CardNodeKind.Entry&&n.Trigger>=CardRuleTrigger.Draw&&n.Trigger<=CardRuleTrigger.Discard).Select(n=>n.Id));
        while(pending.Count>0){var id=pending.Pop();if(!active.Add(id))continue;foreach(var edge in outgoing[id])pending.Push(edge.To);}
        pending=new Stack<string>(active);
        var scanned=new HashSet<string>(StringComparer.Ordinal);
        while(pending.Count>0){var id=pending.Pop();if(!scanned.Add(id))continue;foreach(var edge in incoming[id]){active.Add(edge.From);pending.Push(edge.From);}}
        return active;
    }

    internal static void CheckMetadata(CustomCardDocument document)
    {
        if(document.References==null)return;
        if(document.References.Count>1025||document.References.Any(r=>r==null||!Enum.IsDefined(typeof(CardBlueprintReferenceKind),r.Kind)||
            string.IsNullOrWhiteSpace(r.Id)||r.Id.Length>500||r.Name==null||r.Name.Length>500||r.OwnerId==null||r.OwnerId.Length>200||
            r.OwnerName==null||r.OwnerName.Length>500||r.ObservedVersion==null||r.ObservedVersion.Length>100)||
            document.References.GroupBy(r=>(r.Kind,r.Id)).Any(g=>g.Count()>1))
            throw new InvalidOperationException(TextCatalog.Text("蓝图的资源说明无效或超过容量。"));
    }
}
