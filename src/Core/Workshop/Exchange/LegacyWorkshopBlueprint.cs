using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop.Graph;

internal static partial class LegacyWorkshopBlueprint
{
    // CustomCardGraphEditor.Copy always emitted Format and Graph, without an outer version.
    // The corresponding writer authored schema 5 and node version 2.
    internal const int ClipboardSchema=5;
    private static JsonSerializer Reader()=>JsonSerializer.Create(new JsonSerializerSettings{
        TypeNameHandling=TypeNameHandling.None,ObjectCreationHandling=ObjectCreationHandling.Replace,MaxDepth=80});
    internal static WorkBlueprint ReadFragment(JObject originalGraph,int schemaVersion)=>ReadGraph(originalGraph,schemaVersion,null);
    private static WorkBlueprint ReadGraph(JObject originalGraph,int schemaVersion,ICollection<string>? review)
    {
        if(schemaVersion<2||schemaVersion>5)throw new InvalidDataException("此版本没有受支持的旧节点图片段。");
        var body=(JObject)originalGraph.DeepClone();
        var nodes=Rows(body,"Nodes",schemaVersion<4?512:1024);
        Rows(body,"Edges",schemaVersion<4?2048:4096);Rows(body,"Groups",128,true);
        foreach(var node in nodes)
        {
            int version=node["Version"]==null?(schemaVersion<4?1:2):WorkFormat.Integer(node,"Version");
            if(version!=2&&!(version==1&&schemaVersion<4))throw new InvalidDataException("未支持此旧节点版本。");
            node["Version"]=version;
            if(schemaVersion<4&&node["Numbers"]==null)
            {
                var operands=new JObject();var names=new[]{"Number","Second","Third"};var ids=new[]{"a","b","c"};int[] defaults={6,1,100};
                for(int i=0;i<ids.Length;i++)
                {
                    var v=node[names[i]];
                    if(v!=null&&v.Type!=JTokenType.Integer&&v.Type!=JTokenType.Float)throw new InvalidDataException("旧数字端口受损。");
                    operands[ids[i]]=JObject.FromObject(CardNumber.Plain(v==null?defaults[i]:(double)v));
                }
                node["Numbers"]=operands;
            }
        }
        var graph=body.ToObject<CardBlueprint>(Reader())??throw new InvalidDataException("旧蓝图缺失。");
        if(graph.Nodes==null||graph.Edges==null||graph.Groups==null||graph.Nodes.Any(n=>n==null||n.Label==null||n.VariableName==null||
            n.VariableId==null||n.ResourceId==null||n.GroupId==null||n.Numbers==null||n.Numbers.Any(p=>!CardBlueprintNumbers.Valid(p.Value)))||
            graph.Edges.Any(e=>e==null||e.From==null||e.To==null||e.Input==null||e.Output==null))
            throw new InvalidDataException("旧蓝图含损坏的身份、数字、变量、标签或端口。");
        if(schemaVersion==2)
        {
            LegacyGraphUpgrade.UpgradeGraph(graph,review);
            if(graph.Nodes.All(n=>Math.Abs(n.X)<=500000&&Math.Abs(n.Y)<=500000))
                foreach(var n in graph.Nodes){n.X*=412f/292f;n.Y*=350f/222f;}
        }
        if(schemaVersion<4)LegacyGraphUpgrade.UpgradeNumbers(graph);
        return ConvertGraph(graph,originalGraph,nodes.Select(n=>(string)n["Id"]!));
    }
    private static JObject[] Rows(JObject parent,string name,int max,bool optional=false)
    {
        if(parent[name]==null&&optional)return Array.Empty<JObject>();
        if(parent[name] is not JArray list||list.Count>max)throw new InvalidDataException("旧蓝图清单缺失或超过上限 "+name);
        var rows=list.OfType<JObject>().ToArray();
        if(rows.Length!=list.Count||rows.Any(x=>x["Id"]?.Type!=JTokenType.String||!BlueprintPalette.Identifier((string?)x["Id"]))||
            rows.Select(x=>(string)x["Id"]!).Distinct(StringComparer.Ordinal).Count()!=rows.Length)
            throw new InvalidDataException("旧蓝图清单中有缺失、重复或损坏的身份 "+name);
        return rows;
    }
    internal static CardGraphNode Add(this CardBlueprint graph,CardNodeKind kind,float x,float y)
    {
        var n=new CardGraphNode{Kind=kind,X=x,Y=y};
        if(kind==CardNodeKind.Effect)n.Number=6;
        if(kind==CardNodeKind.ForEach||kind==CardNodeKind.PickFromSet||kind==CardNodeKind.PickEnemy)n.Subject=CardObjectKind.Enemies;
        if(kind==CardNodeKind.PickFriend)n.Subject=CardObjectKind.Friends;
        if(kind==CardNodeKind.Repeat)n.Number=2;
        graph.Nodes.Add(n);return n;
    }
    internal static void Link(this CardBlueprint graph,CardGraphNode from,string output,CardGraphNode to,string input)=>
        graph.Edges.Add(new CardGraphEdge{From=from.Id,Output=output,To=to.Id,Input=input});

    private static WorkBlueprint ConvertGraph(CardBlueprint graph,JObject raw,IEnumerable<string> originalIds)
    {
        var known=new HashSet<string>(originalIds,StringComparer.Ordinal);
        var remapped=new Dictionary<string,string>(StringComparer.Ordinal);
        string hash=AtomicFileStore.Key(raw.ToString(Formatting.None));
        int cursor=0;
        foreach(var n in graph.Nodes)
        {
            if(known.Contains(n.Id))continue;
            string id;do{id=AtomicFileStore.Key(hash+"/"+cursor++).Substring(0,32);}while(!known.Add(id));
            remapped.Add(n.Id,id);
        }
        string Id(string id)=>remapped.TryGetValue(id,out var stable)?stable:id;
        var result=new WorkBlueprint();
        foreach(var n in graph.Nodes)
        {
            static bool Coordinate(float number)=>float.IsFinite(number)&&Math.Abs(number)<=1000000;
            if(n.Numbers==null||n.Numbers.Count>3||n.Numbers.Any(p=>p.Key is not ("a" or "b" or "c")||!CardBlueprintNumbers.Valid(p.Value))||
                n.Label==null||n.Label.Length>500||n.VariableName==null||n.VariableName.Length>32||n.ResourceId==null||n.ResourceId.Length>200||
                !Coordinate(n.X)||!Coordinate(n.Y)||!Coordinate(n.NoteWidth)||!Coordinate(n.NoteHeight)||n.NoteWidth is <180 or >1400||n.NoteHeight is <96 or >1400||
                !Enum.IsDefined(typeof(CardNodeKind),n.Kind)||!Enum.IsDefined(typeof(CardObjectKind),n.Subject))
                throw new InvalidDataException("旧蓝图节点字段损坏 "+n.Id);
            if(n.Kind==CardNodeKind.Unsupported)throw new InvalidDataException("旧监听没有可还原的原生入口 "+n.Label);
            string type=CardNodeCatalog.Identity(n);
            if(!BlueprintPalette.Catalog.Any(d=>d.TypeId==type))throw new InvalidDataException("未支持此旧蓝图节点 "+type);
            result.Nodes.Add(new WorkBlueprintNode{Id=Id(n.Id),TypeId=type,Version=n.Version,Actor=n.Subject.ToString(),StatusId=n.ResourceId,
                Label=n.Label,VariableName=n.VariableName,X=n.X,Y=n.Y,Group=n.GroupId??"",NoteWidth=n.NoteWidth,NoteHeight=n.NoteHeight,
                Numbers=n.Numbers.ToDictionary(p=>p.Key,p=>new WorkOperand{Value=p.Value.Value,Filled=p.Value.IsSet,
                    Ratio=p.Value.Kind==CardNumberKind.Ratio,Percent=p.Value.Format==CardNumberFormat.Percent},StringComparer.Ordinal)});
        }
        foreach(var edge in graph.Edges)
        {
            if(!BlueprintPalette.Identifier(edge.From)||!BlueprintPalette.Identifier(edge.To)||string.IsNullOrEmpty(edge.Input)||string.IsNullOrEmpty(edge.Output))
                throw new InvalidDataException("旧连线缺少节点或端口。");
            result.Edges.Add(new WorkEdge{From=Id(edge.From),To=Id(edge.To),Input=edge.Input,Output=edge.Output});
        }
        foreach(var g in graph.Groups)
        {
            if(g.Name==null||g.Name.Length>500)throw new InvalidDataException("旧节点组名称损坏。");
            result.Groups.Add(new WorkBlueprintGroup{Id=g.Id,Name=g.Name,Collapsed=g.Collapsed});
        }
        return result;
    }
}
