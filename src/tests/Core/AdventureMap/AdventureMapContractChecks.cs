using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Map;
using Aura.Core.Api.Adventure.Map;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;

namespace Aura.Adventure.Tests
{
    internal static class AdventureMapContractChecks
    {
        private sealed class MapHost:IAdventureMapHost
        {
            internal int Level,ReadySignals;
            internal string Definition="a";
            public int ActualLevel=>Level;
            public MapFrameData Read()=>new MapFrameData(Level,"Normal","native",true,new[]{new AdventureNode("1",0,Level,"m",Definition,true,Array.Empty<string>())});
            public bool Valid(MapNodeEdit e)=>e.MapDefinition=="m"&&e.ContentDefinition=="b";
            public void Apply(IReadOnlyList<MapNodeEdit> e){Definition=e.Single().ContentDefinition;}
            public bool Continue(){ReadySignals++;return true;}
        }
        private static T Ok<T>(Result<T> r)=>r.IsSuccess?r.Value:throw new Exception(r.Error.Message);
        internal static void Run(string root)
        {
            var scopes=new ScopeCatalog("nodes",1,Console.WriteLine){ProfileReady=true};
            var scope=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"actual");
            var actor=new SessionAccess(scopes,"AtlasA","Map",Console.WriteLine);
            var registry=new RegistrationRegistry(scopes.Contains,Console.WriteLine,AdventureMapPoints.BeforeNodes,AdventureMapPoints.AfterAdvance);
            var operations=new OperationCoordinator(root,Console.WriteLine);
            var net=new NetworkActionService(scopes,operations,Console.WriteLine);var source=new MapHost();
            var world=new AdventureMapService(scopes,registry,operations,actor,net,Console.WriteLine,source);
            var api=world.Bind(actor);var before=Ok(api.GetMap(scope));
            Ok(registry.Bind(actor).RegisterHook(new HookDeclaration("Map",scopes.Root,"Map","1"),AdventureMapPoints.BeforeNodes,
                c=>api.SetMapNodes(c.Edit,c.Revision,new MapEdits(new[]{new MapNodeEdit("1","m","b")}))));
            world.Offer();var changed=Ok(api.GetMap(scope));
            if(changed.Nodes.Single().ContentDefinition!="b"||changed.Revision.Equals(before.Revision)||api.AdvanceNode(before,"1","stale").IsSuccess)throw new Exception("map revision and native changes");
            var first=Ok(api.AdvanceNode(changed,"1","ready"));var replay=Ok(api.AdvanceNode(changed,"1","ready"));
            if(!first.WaitingForParty||source.ReadySignals!=1||!first.Operation.Equals(replay.Operation)||api.AdvanceNode(changed,"1","new-again").IsSuccess)throw new Exception("native ready only once per member per node");
            source.Level++;world.Poll();var complete=Ok(api.GetAdvance(scope,first.Operation));
            if(complete.ReachedLevel!=1||source.ReadySignals!=1)throw new Exception("wait for actual advancement");
            world.Close();net.Close();actor.Close();
        }
    }
}
