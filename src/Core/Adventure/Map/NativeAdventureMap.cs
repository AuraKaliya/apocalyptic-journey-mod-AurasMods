using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Map;
using Data.Save;
using HarmonyLib;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Map
{
    internal sealed class NativeAdventureMap:IAdventureMapHost,IDisposable
    {
        private readonly Harmony harmony=new Harmony("Aura.Core.Adventure.Map");
        private static AdventureMapService? service;
        private static readonly System.Reflection.FieldInfo Closing=AccessTools.Field(typeof(MapSelectUI),"isCloseing");
        internal NativeAdventureMap(AdventureMapService world)
        {service=world;var callback=new HarmonyMethod(typeof(NativeAdventureMap),nameof(Ready));
            harmony.Patch(AccessTools.Method(typeof(MapManager),"MapUIStart"),postfix:callback);
            harmony.Patch(AccessTools.Method(typeof(MapSelectUI),"ReadyToSelect"),postfix:callback);}
        private static void Ready()=>service?.RequestOffer();
        private static MapSelectUI? View=>UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI");
        public int ActualLevel=>MapManager.Instance==null?-1:MapManager.Instance.Level;
        private static string NodeId(int level,int position)=>"map/"+(level/6)+"/"+position;
        public MapFrameData? Read()
        {
            var manager=MapManager.Instance;var ui=View;
            if(manager==null||ui==null||!ui.isActiveAndEnabled||manager.ModeMapManager==null||PlayerManager.Instance==null)return null;
            int level=manager.Level;bool authority=PlayerManager.Instance.isServer;
            var rows=new List<AdventureNode>();
            if(authority)
            {
                if(GameSaveManager.GetNode()==null)return null;
                var nodes=ui.GetNodes();if(nodes==null||nodes.Length==0)return null;
                var index=new Dictionary<MapTree.Node,int>();for(int n=0;n<nodes.Length;n++)index[nodes[n]]=n;
                for(int n=0;n<nodes.Length;n++)
                {var slot=nodes[n];var id=NodeId(level,n);var map=slot.data?.GetValueOrDefault("Id");var content=slot.data?.GetValueOrDefault("NodeId");
                    rows.Add(new AdventureNode(id,n,level-level%6+n,map,content,n==level%6&&map!=null,(slot.childrens??Array.Empty<MapTree.Node>()).Where(c=>c!=null&&index.ContainsKey(c)).Select(c=>NodeId(level,index[c]))));}
            }
            else
            {
                // Only the host owns SaveInfo.LastNode. The client receives these two arrays from the native map RPC.
                var maps=manager.mapList;var contents=manager.mapData;if(maps==null||contents==null||maps.Length==0||maps.Length!=contents.Length)return null;
                for(int n=0;n<maps.Length;n++)rows.Add(new AdventureNode(NodeId(level,n),n,level-level%6+n,maps[n],contents[n],n==level%6&&maps[n]!=null,
                    n+1<maps.Length?new[]{NodeId(level,n+1)}:Array.Empty<string>()));
            }
            bool ready=authority?rows.All(r=>r.MapDefinition!=null):
                level>=25||rows.Count==6&&rows.All(r=>r.MapDefinition!=null&&r.ContentDefinition!=null);
            string mode=manager.ModeMapManager is Modes.ModeManagerProxy proxy?proxy.Plan.ModeId:manager.ModeMapManager.GetType().Name;
            return new MapFrameData(level,mode,"MapManager.NowDice",ready,rows);
        }
        public bool Valid(MapNodeEdit edit)
        {
            var map=Singleton<GameConfigManager>.Instance.GetTable(DataType.Map)?.GetOneById(edit.MapDefinition);
            if(map==null||string.IsNullOrWhiteSpace(edit.ContentDefinition)||!map.TryGetValue("Type",out string kind))return false;
            if(kind=="Event")return Singleton<GameConfigManager>.Instance.GetTable(DataType.Event).GetOneById(edit.ContentDefinition)!=null;
            if(kind=="Fight")return Singleton<GameConfigManager>.Instance.GetTable(DataType.Level).GetOneById(edit.ContentDefinition)!=null;
            return map.TryGetValue("NodeId",out string nativeId)&&nativeId==edit.ContentDefinition;
        }
        public void Apply(IReadOnlyList<MapNodeEdit> changes)
        {
            var ui=View??throw new InvalidOperationException("Map closed.");var manager=MapManager.Instance;
            if(PlayerManager.Instance==null||!PlayerManager.Instance.isServer)throw new InvalidOperationException("Native map editing requires host authority.");
            var nodes=ui.GetNodes();var targets=new List<(MapTree.Node,Dictionary<string,string>)>();
            var indices=Enumerable.Range(0,nodes.Length).ToDictionary(i=>NodeId(manager.Level,i),i=>i,StringComparer.Ordinal);
            foreach(var change in changes)
            {if(!indices.TryGetValue(change.NodeId,out int i)||!Valid(change))throw new InvalidOperationException("Unknown native node destination.");
                var row=Singleton<GameConfigManager>.Instance.GetTable(DataType.Map).GetOneById(change.MapDefinition);
                var data=new Dictionary<string,string>(row){["NodeId"]=change.ContentDefinition};targets.Add((nodes[i],data));}
            foreach(var target in targets)target.Item1.data=target.Item2;
            manager.CmdSelectMapIncludeSender(nodes.Select(n=>n.data?.GetValueOrDefault("Id")).ToArray(),nodes.Select(n=>n.data?.GetValueOrDefault("NodeId")).ToArray());
        }
        public bool Continue()
        {
            var ui=View;
            if(ui==null||(bool)Closing.GetValue(ui)||UIManager.Instance.GetUI<CurtainTurnUI>("CurtainTurnUI")!=null)return false;
            ui.TryContinue();return (bool)Closing.GetValue(ui);
        }
        public void Dispose(){service=null;harmony.UnpatchAll("Aura.Core.Adventure.Map");}
    }
}
