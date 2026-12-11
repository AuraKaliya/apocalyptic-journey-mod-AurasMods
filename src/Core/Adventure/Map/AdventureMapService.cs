using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Map;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Map
{
    internal sealed class MapFrameData
    {
        internal readonly int Level;internal readonly string Mode,SeedSource;internal readonly bool CanContinue;
        internal readonly AdventureNode[] Nodes;
        internal MapFrameData(int level,string mode,string seed,bool ready,IEnumerable<AdventureNode> nodes)
        {Level=level;Mode=mode;SeedSource=seed;CanContinue=ready;Nodes=nodes.ToArray();}
    }
    internal interface IAdventureMapHost
    {
        MapFrameData? Read();bool Valid(MapNodeEdit edit);void Apply(IReadOnlyList<MapNodeEdit> changes);bool Continue();
        int ActualLevel {get;}
    }
    internal sealed class AdventureMapService
    {
        private readonly ScopeCatalog scopes;private readonly RegistrationRegistry registry;private readonly OperationCoordinator operations;
        private readonly SessionAccess host;private readonly NetworkActionService network;private readonly Action<string> log;
        private readonly Dictionary<OperationId,NodeAdvanceReceipt> requests=new Dictionary<OperationId,NodeAdvanceReceipt>();
        private readonly Dictionary<OperationId,RegistrationFrame> advances=new Dictionary<OperationId,RegistrationFrame>();
        private readonly Dictionary<OperationId,Receipt> committed=new Dictionary<OperationId,Receipt>();
        private readonly HashSet<string> accepted=new HashSet<string>(StringComparer.Ordinal);
        private ScopeRef? current;private IAdventureMapHost? source;private NativeAdventureMap? native;private string stamp="",offered="";private long version;
        private RegistrationFrame? editing;
        private bool pendingOffer;
        internal AdventureMapService(ScopeCatalog scopes,RegistrationRegistry registry,OperationCoordinator operations,SessionAccess host,NetworkActionService network,Action<string> log,IAdventureMapHost? source=null)
        {this.scopes=scopes;this.registry=registry;this.operations=operations;this.host=host;this.network=network;this.log=log;this.source=source;scopes.Released+=Closed;network.Ticked+=Poll;}
        internal void AttachNative(){native??=new NativeAdventureMap(this);source=native;}
        internal void RequestOffer(){pendingOffer=true;Offer();}
        internal IMapApi Bind(SessionAccess access)=>new Api(this,access);
        private Result<AdventureMap> Read(SessionAccess access,ScopeRef scope)
        {
            var ready=access.CheckRead(scope);if(!ready.IsSuccess)return Result<AdventureMap>.Failure(ready.Error);
            if(scope.Kind!=ScopeKind.Adventure)return Result<AdventureMap>.Failure(CoreErrorCode.InvalidInput,"Expected an adventure scope.");
            var map=source?.Read();if(map==null)return Result<AdventureMap>.Failure(CoreErrorCode.SourceUnavailable,"The native map is not open.");
            if(!current.Equals(scope)){current=scope;stamp="";version=0;}
            var digest=AtomicFileStore.Key(JsonConvert.SerializeObject(new{map.Level,map.Mode,map.SeedSource,map.CanContinue,map.Nodes}));
            if(stamp!=digest){stamp=digest;version++;}
            return Result<AdventureMap>.Success(new AdventureMap(scope,new Revision(version),map.Level,map.Mode,map.SeedSource,map.CanContinue,map.Nodes));
        }
        internal void Offer()
        {
            if(!host.IsAuthority||!scopes.ProfileReady||source==null)return;
            var all=scopes.OfKind(ScopeKind.Adventure);if(all.Count!=1)return;var result=Read(host,all[0]);if(!result.IsSuccess)return;
            pendingOffer=false;var map=result.Value;string signature=map.Adventure.InstanceId+"/"+map.Level+"/"+stamp;if(offered==signature)return;offered=signature;
            var ops=operations.Bind(host);var begin=ops.BeginOperation(new OperationRequest(map.Adventure,"offer/"+signature,host.LocalPlayer,"Adventure.MapNodes"));
            if(!begin.IsSuccess||!begin.Value.IsNew)return;var tx=begin.Value.Transaction!;
            var frame=registry.Capture(map.Adventure,begin.Value.Operation,map.Revision,map.Mode);editing=frame;
            var proposals=new List<(string Provider,MapEdits Changes)>();var rejected=new HashSet<string>();
            try{frame.Transform(AdventureMapPoints.BeforeNodes,()=>map,(p,e)=>{rejected.Add(p.Value);Diag.For(log, "map.edit-rejected")?.Write(("provider", p), ("reason", e.Message));},(p,v)=>proposals.Add((p.Value,v)));}
            finally{editing=null;}
            var acceptedRows=new List<MapNodeEdit>();
            foreach(var group in proposals.Where(p=>!rejected.Contains(p.Provider)).GroupBy(p=>p.Provider,StringComparer.Ordinal))
            {
                var items=group.SelectMany(p=>p.Changes.Changes).ToArray();
                if(items.Any(e=>e==null || !map.Nodes.Any(n=>n.Id==e.NodeId&&n.Depth>=map.Level)||!source.Valid(e)) || items.Select(e=>e.NodeId).Distinct().Count()!=items.Length)
                {Diag.For(log, "map.edit-rejected")?.Write(("provider", group.Key), ("reason", "InvalidNode"));continue;}
                acceptedRows.AddRange(items);
            }
            if(acceptedRows.Count>0){var edits=acceptedRows.GroupBy(c=>c.NodeId,StringComparer.Ordinal).Select(g=>g.Last()).ToArray();
                var staged=operations.StageNativeStep(host,tx,"map/"+map.Level,()=>Read(host,map.Adventure).Value.Revision.Equals(map.Revision)?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.StaleRevision,"Map changed."),()=>source.Apply(edits));
                if(!staged.IsSuccess){ops.Cancel(tx,CancelReason.PrerequisiteLost);return;}}
            ops.Commit(tx);var after=Read(host,map.Adventure);if(after.IsSuccess)offered=map.Adventure.InstanceId+"/"+map.Level+"/"+stamp;
        }
        private Result<NodeAdvanceReceipt> Advance(SessionAccess access,AdventureMap map,string node,string intent)
        {
            if(map==null||string.IsNullOrWhiteSpace(node)||string.IsNullOrWhiteSpace(intent))return Result<NodeAdvanceReceipt>.Failure(CoreErrorCode.InvalidInput,"Missing node or intent.");
            var health=access.CheckWrite(map.Adventure);if(!health.IsSuccess)return Result<NodeAdvanceReceipt>.Failure(health.Error);
            var ops=operations.Bind(access);var start=ops.BeginOperation(new OperationRequest(map.Adventure,intent,access.LocalPlayer,"Adventure.AdvanceNode",JsonConvert.SerializeObject(new {node,map.Level,map.Revision})));
            if(!start.IsSuccess)return Result<NodeAdvanceReceipt>.Failure(start.Error);var op=start.Value.Operation;
            if(!start.Value.IsNew)return requests.TryGetValue(op,out var r)?Result<NodeAdvanceReceipt>.Success(r):Result<NodeAdvanceReceipt>.Failure(CoreErrorCode.StaleRevision,"Previous request already ended.");
            var tx=start.Value.Transaction!;string key=map.Adventure.InstanceId+"/"+map.Level+"/"+access.LocalPlayer.Id;
            Result<Unit> Validate(){var live=Read(access,map.Adventure);if(!live.IsSuccess)return Result<Unit>.Failure(live.Error);
                if(!live.Value.Revision.Equals(map.Revision))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The map changed before confirmation.");
                return !accepted.Contains(key)&&live.Value.CanContinue&&live.Value.Nodes.Any(n=>n.Id==node&&n.Reachable)?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"Node is unavailable or already waiting for the party.");}
            var frame=registry.Capture(map.Adventure,op,map.Revision,map.Mode);
            var step=operations.StageNativeStep(access,tx,"map/"+node,Validate,()=>
            {
                if(!source!.Continue())throw new InvalidOperationException("The native map could not accept this player's readiness.");
                accepted.Add(key);requests[op]=new NodeAdvanceReceipt(map.Adventure,node,access.LocalPlayer,op,map.Level,null);
            });
            if(!step.IsSuccess){ops.Cancel(tx,CancelReason.PrerequisiteLost);return Result<NodeAdvanceReceipt>.Failure(step.Error);}
            var receipt=ops.Commit(tx);if(!receipt.IsSuccess)return Result<NodeAdvanceReceipt>.Failure(receipt.Error);
            if(receipt.Value.Status!=OperationStatus.Committed||!requests.TryGetValue(op,out var value))return Result<NodeAdvanceReceipt>.Failure(CoreErrorCode.Conflict,receipt.Value.Reason);
            advances[op]=frame;committed[op]=receipt.Value;return Result<NodeAdvanceReceipt>.Success(value);
        }
        internal void Poll()
        {
            if(source==null)return;
            if(pendingOffer&&host.IsAuthority)Offer();
            foreach(var entry in advances.ToArray())
            {var prior=requests[entry.Key];int reached=source.ActualLevel;if(reached<=prior.RequestedAtLevel)continue;
                var done=new NodeAdvanceReceipt(prior.Adventure,prior.NodeId,prior.Player,prior.Operation,prior.RequestedAtLevel,reached);requests[entry.Key]=done;
                advances.Remove(entry.Key);var receipt=committed[entry.Key];committed.Remove(entry.Key);entry.Value.Append(AdventureMapPoints.AfterAdvance,()=>done,receipt,operations.RunChild);
                Diag.For(log, "map.advanced")?.Write(
                    ("player", prior.Player.Id), ("node", prior.NodeId), ("old", prior.RequestedAtLevel),
                    ("actual", reached));}
        }
        private void Closed(ScopeRef scope){if(current.Equals(scope)){current=null;stamp="";offered="";requests.Clear();advances.Clear();committed.Clear();accepted.Clear();}}
        internal void Close(){network.Ticked-=Poll;scopes.Released-=Closed;native?.Dispose();source=null;}
        private sealed class Api:IMapApi
        {
            private readonly AdventureMapService world;private readonly SessionAccess access;
            internal Api(AdventureMapService world,SessionAccess access){this.world=world;this.access=access;}
            public Result<AdventureMap> GetMap(ScopeRef adventure)=>world.Read(access,adventure);
            public Result<MapEdits> SetMapNodes(EditToken edit,Revision expected,MapEdits changes){var f=world.editing;if(f==null||changes==null)return Result<MapEdits>.Failure(CoreErrorCode.NotAuthorized,"The native map edit window is closed.");
                var r=RegistrationFrame.CheckEdit(edit,access,f.Scope,f.Operation,AdventureMapPoints.BeforeNodes.Id);return !r.IsSuccess?Result<MapEdits>.Failure(r.Error):f.Revision.Equals(expected)?Result<MapEdits>.Success(changes):Result<MapEdits>.Failure(CoreErrorCode.StaleRevision,"Map revision changed.");}
            public Result<NodeAdvanceReceipt> AdvanceNode(AdventureMap map,string nodeId,string intentId)=>world.Advance(access,map,nodeId,intentId);
            public Result<NodeAdvanceReceipt> GetAdvance(ScopeRef adventure,OperationId op){var check=access.CheckRead(adventure);if(!check.IsSuccess)return Result<NodeAdvanceReceipt>.Failure(check.Error);
                return world.requests.TryGetValue(op,out var r)&&r.Adventure.Equals(adventure)&&r.Player.Equals(access.LocalPlayer)?Result<NodeAdvanceReceipt>.Success(r):Result<NodeAdvanceReceipt>.Failure(CoreErrorCode.SourceUnavailable,"Unknown node advance.");}
        }
    }
}
