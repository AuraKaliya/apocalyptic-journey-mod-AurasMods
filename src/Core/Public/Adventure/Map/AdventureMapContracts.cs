using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Adventure.Map
{
    public sealed class AdventureNode
    {
        public string Id { get; } public int Position { get; } public int Depth { get; }
        public string? MapDefinition { get; } public string? ContentDefinition { get; }
        public bool Reachable { get; } public IReadOnlyList<string> Children { get; }
        internal AdventureNode(string id,int position,int depth,string? map,string? content,bool reachable,IEnumerable<string> children)
        {Id=id;Position=position;Depth=depth;MapDefinition=map;ContentDefinition=content;Reachable=reachable;Children=Array.AsReadOnly(children.ToArray());}
    }
    public sealed class AdventureMap
    {
        public ScopeRef Adventure { get; } public Revision Revision { get; } public int Level { get; }
        public string Mode { get; } public string SeedSource { get; } public bool CanContinue { get; }
        public IReadOnlyList<AdventureNode> Nodes { get; }
        internal AdventureMap(ScopeRef scope,Revision revision,int level,string mode,string seedSource,bool canContinue,IEnumerable<AdventureNode> nodes)
        {Adventure=scope;Revision=revision;Level=level;Mode=mode;SeedSource=seedSource;CanContinue=canContinue;Nodes=Array.AsReadOnly(nodes.ToArray());}
    }
    public sealed class MapNodeEdit
    {
        public string NodeId { get; } public string MapDefinition { get; } public string ContentDefinition { get; }
        public MapNodeEdit(string nodeId,string mapDefinition,string contentDefinition){NodeId=nodeId;MapDefinition=mapDefinition;ContentDefinition=contentDefinition;}
    }
    public sealed class MapEdits
    {
        public IReadOnlyList<MapNodeEdit> Changes { get; }
        public MapEdits(IEnumerable<MapNodeEdit> changes)=>Changes=Array.AsReadOnly(changes.ToArray());
    }
    public sealed class NodeAdvanceReceipt
    {
        public ScopeRef Adventure { get; } public string NodeId { get; } public OwnerRef Player { get; } public OperationId Operation { get; }
        public int RequestedAtLevel { get; } public int? ReachedLevel { get; } public bool WaitingForParty => !ReachedLevel.HasValue;
        internal NodeAdvanceReceipt(ScopeRef scope,string node,OwnerRef player,OperationId operation,int from,int? reached)
        {Adventure=scope;NodeId=node;Player=player;Operation=operation;RequestedAtLevel=from;ReachedLevel=reached;}
    }
    public static class AdventureMapPoints
    {
        public static readonly TransformPoint<AdventureMap,MapEdits> BeforeNodes=new TransformPoint<AdventureMap,MapEdits>("Adventure.BeforeMapNodes");
        public static readonly AppendPoint<NodeAdvanceReceipt> AfterAdvance=new AppendPoint<NodeAdvanceReceipt>("Adventure.AfterNodeAdvance");
    }
    public interface IMapApi
    {
        Result<AdventureMap> GetMap(ScopeRef adventure);
        Result<MapEdits> SetMapNodes(EditToken edit,Revision expected,MapEdits changes);
        Result<NodeAdvanceReceipt> AdvanceNode(AdventureMap map,string nodeId,string intentId);
        Result<NodeAdvanceReceipt> GetAdvance(ScopeRef adventure,OperationId operation);
    }
}
