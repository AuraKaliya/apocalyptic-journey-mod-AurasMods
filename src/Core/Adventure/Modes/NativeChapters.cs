using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Mirror;
using UnityEngine;
using Witch;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private static readonly MethodInfo DiceAt=AccessTools.Method(typeof(Dice),"WithCursor",new[]{typeof(int)});
        private static Dice NodeDiceAt(Dice original,int cursor)
        {
            int length=TempDataManager.seeds?.Length??0;
            if(length==0||cursor<0)throw new InvalidOperationException("原生地图的随机数池尚未就绪。");
            return (Dice)DiceAt.Invoke(original,new object[]{cursor%length});
        }
        private string? chapterError;
        private sealed class ChapterView
        {
            internal readonly AdventureModeService.ModeLifetime Life;
            internal readonly MapManager Map;
            internal readonly MapTree Tree;
            internal ChapterView(AdventureModeService.ModeLifetime life,MapManager map,MapTree tree){Life=life;Map=map;Tree=tree;}
        }
        private readonly ConditionalWeakTable<MapSelectUI,ChapterView> chapterViews=new ConditionalWeakTable<MapSelectUI,ChapterView>();
        private readonly HashSet<ChapterCard> chapterArt=new();
        private void ReleaseChapterArt()
        {
            foreach(var card in chapterArt.ToArray())if(card!=null)card.Retire();
            chapterArt.Clear();
        }
        private void AttachChapters()
        {
            void Hook(Type type,string method,string handler,bool after=false)
            {
                var target=AccessTools.Method(type,method)??throw new MissingMethodException(type.Name,method);
                var hook=new HarmonyMethod(typeof(NativeModes),handler);
                patches.Patch(target,prefix:after?null:hook,postfix:after?hook:null);
            }
            Hook(typeof(MapSelectUI),"Start",nameof(OpenChapterView));
            Hook(typeof(MapSelectUI),"SendNode",nameof(WriteChapter));
            Hook(typeof(MapSelectUI),"SetNodes",nameof(WriteChapter));
            Hook(typeof(MapSelectUI),"ReadyToSelect",nameof(WriteChapter));
            Hook(typeof(MapSelectUI),"ShowMap",nameof(ShowChapter),true);
            Hook(typeof(MapSelectUI),"TryContinue",nameof(CanLeaveChapter));
            Hook(typeof(MapSelectUI),"ApplySyncedNodeData",nameof(CopyMapRow));
            Hook(typeof(MapManager),"SelectMapOnServer",nameof(SelectChapterOnHost));
            Hook(typeof(MapManager),"ApplyMapSyncAndShow",nameof(ReceiveChapter));
            Hook(typeof(MapManager),"UserCode_CmdNextMap",nameof(LoadChapter));
            Hook(typeof(NormalMapManager),"ReadyToChangeMap",nameof(ContinueChapter));
            AttachFinale();
        }
        internal static ModeRoute? CurrentRoute(out NativeModes? host)
        {
            host=current;
            return host?.installed!=null&&host.Owns(host.installed)?host.installedPlan?.Spec.Route:null;
        }
        private static FixedRouteNode[] Slots(ModeRoute route,int level)=>route.Nodes.Where(n=>n.Chapter==level/6).ToArray();
        internal static Result<Unit> ValidateRouteFiles(ModeRoute route)
        {
            foreach(var slot in route.Nodes)if(NativeRow(slot)==null)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The native chapter map or its destination is unavailable: "+slot.Map+" / "+slot.Content);
            var tables=Singleton<GameConfigManager>.Instance;
            bool Has(DataType type,string id)=>tables?.GetTable(type)?.GetOneById(id)!=null;
            foreach(var b in route.Encounters)
            {
                if(!Has(DataType.Enemy,b.Enemy)||!Has(DataType.Buff,b.Trait))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Missing native encounter actor or trait: "+b.Enemy+" / "+b.Trait);
                foreach(var a in b.Actions)if(!Has(DataType.EnemyCard,a.Card))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Missing native encounter action: "+a.Card);
                var buffs=b.StartRound.Concat(b.Actions.SelectMany(a=>a.Effects)).SelectMany(e=>new[]{e.Buff,e.RequiredStartingBuff}).Where(id=>id!=null).Distinct();
                foreach(var id in buffs)if(!Has(DataType.Buff,id!))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Missing native encounter buff: "+id);
            }
            if(route.Finale is ModeFinale f)
            {
                if(!Has(DataType.Card,f.RequiredCard))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Missing finale card: "+f.RequiredCard);
                foreach(var line in new[]{f.StandardEnding,f.HiddenPrelude,f.HiddenEnding})
                    if(!Has(DataType.Dialogue,line.First)||!Has(DataType.Dialogue,line.Last))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Missing finale dialogue: "+line.First+" / "+line.Last);
            }
            return Result<Unit>.Success(Unit.Value);
        }
        private static Dictionary<string,string>? NativeRow(FixedRouteNode slot)
        {
            var tables=Singleton<GameConfigManager>.Instance;
            var row=tables?.GetTable(DataType.Map)?.GetOneById(slot.Map);
            string kind=slot.Kind==RouteNodeKind.Story?"Event":"Fight";
            if(row==null||!row.TryGetValue("Type",out var actual)||actual!=kind||
                tables!.GetTable(slot.Kind==RouteNodeKind.Story?DataType.Event:DataType.Level)?.GetOneById(slot.Content)==null)return null;
            return new Dictionary<string,string>(row,StringComparer.Ordinal){["NodeId"]=slot.Content};
        }
        private static Dictionary<int,(FixedRouteNode Slot,Dictionary<string,string> Row)>? ReadRows(NativeModes host)
        {
            var world=host.boundMap;var plan=host.installedPlan;
            if(world==null||plan?.Spec.Route==null)return null;
            var result=new Dictionary<int,(FixedRouteNode,Dictionary<string,string>)>();
            foreach(var slot in Slots(plan.Spec.Route,world.Level))
            {
                var row=NativeRow(slot);
                if(row==null)
                {
                    string reason="章节节点缺少原生定义　"+slot.Map+" / "+slot.Content;
                    if(reason!=host.chapterError){host.chapterError=reason;Diag.For(host.World.Log, "mode.route-unavailable")?.Write(("mode", plan.ModeId), ("reason", reason));}
                    return null;
                }
                result.Add(slot.Position,(slot,row));
            }
            host.chapterError=null;
            return result;
        }
        private static void OpenChapterView(MapSelectUI __instance)
        {
            var h=current;var map=MapManager.Instance;
            if(h==null||__instance==null||!ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),__instance)||
                map?.ModeMapManager?.MapTree is not MapTree tree||h.World.CaptureLifetime() is not AdventureModeService.ModeLifetime life)return;
            if(!h.chapterViews.TryGetValue(__instance,out _))h.chapterViews.Add(__instance,new ChapterView(life,map,tree));
        }
        private bool OwnsView(MapSelectUI view)=>view!=null&&view.isActiveAndEnabled&&
            ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),view)&&chapterViews.TryGetValue(view,out var original)&&
            World.Owns(original.Life)&&ReferenceEquals(boundMap,original.Map)&&ReferenceEquals(original.Tree,boundMap?.ModeMapManager?.MapTree);
        private static bool CanLeaveChapter(MapSelectUI __instance)
        {
            if(CurrentRoute(out var h)==null)return true;
            if(!h!.OwnsView(__instance))return false;
            if(ReadRows(h)!=null)return true;
            UIManager.Instance?.ShowTip(h!.chapterError??"章节资源尚未就绪。");return false;
        }
        private static void SetNode(NativeModes host,MapTree.Node node,FixedRouteNode spec,Dictionary<string,string> row)
        {
            if(node.data==null||!node.data.TryGetValue("Id",out string id)||id!=spec.Map||
                !node.data.TryGetValue("NodeId",out string content)||content!=spec.Content)
                node.data=new Dictionary<string,string>(row,StringComparer.Ordinal);
            if(node.NodeDice!=null)return;
            // Derive this missing slot's cursor once. Opening/redrawing the map never advances the native tree's random stream.
            string key=AtomicFileStore.Key(SaveKey()+"\n"+host.installedPlan!.ModeId+"\n"+spec.Chapter+"/"+spec.Position);
            int cursor=int.Parse(key.Substring(0,7),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
            var dice=host.boundMap!.ModeMapManager.MapTree?.treedice??Dice.Default;
            node.NodeDice=NodeDiceAt(dice,cursor);
        }
        private static void WriteChapter(MapSelectUI __instance)
        {
            if(CurrentRoute(out var host)==null||!host!.OwnsView(__instance)||!NetworkServer.active||GameSaveManager.GetNode()==null)return;
            var nodes=__instance.GetNodes();
            if(nodes==null||nodes.Length!=6)return;
            var rows=ReadRows(host!);
            if(rows==null)return;
            foreach(var p in rows)
            {
                var node=nodes[p.Key];if(node==null)continue;
                bool matched=Matches(node,p.Value.Slot);
                SetNode(host!,node,p.Value.Slot,p.Value.Row);host!.FixedVisual(__instance,p.Value.Slot,node,matched);
            }
        }
        private static void ShowChapter(MapSelectUI __instance)
        {
            if(CurrentRoute(out var host)==null||!host!.OwnsView(__instance))return;
            if(NetworkServer.active){WriteChapter(__instance);return;}
            var manager=host!.boundMap!;
            if(manager.mapList?.Length!=6||manager.mapData?.Length!=6)return;
            foreach(var slot in Slots(host.installedPlan!.Spec.Route!,manager.Level))
            {
                if(manager.mapList[slot.Position]!=slot.Map||manager.mapData[slot.Position]!=slot.Content)continue;
                var grid=__instance.transform.Find("Map/NodeContent");
                if(grid==null||grid.childCount<=slot.Position)continue;
                var visible=grid.GetChild(slot.Position).Find("Content")?.GetComponentsInChildren<MapItem>()
                    .LastOrDefault(i=>i!=null&&i.gameObject.activeSelf&&Matches(i.node,slot));
                if(visible!=null)host.FixedVisual(__instance,slot,visible.node,true);
            }
        }
        private static bool Matches(MapTree.Node? node,FixedRouteNode slot)=>node?.data!=null&&
            node.data.TryGetValue("Id",out var id)&&id==slot.Map&&node.data.TryGetValue("NodeId",out var target)&&target==slot.Content;
        private void FixedVisual(MapSelectUI ui,FixedRouteNode slot,MapTree.Node node,bool reuseNative)
        {
            int position=slot.Position;
            var grid=ui.transform.Find("Map/NodeContent");
            if(grid==null||grid.childCount<=position)return;
            var cell=grid.GetChild(position);var content=cell.Find("Content");if(content==null)return;
            string kind=node.data["Type"]+"Prefab",id=node.data["Id"]+"/"+node.data["NodeId"]+"/"+slot.MapArt;
            var blank=content.Find("Null");
            var prefab=ui.transform.Find("MapSelect/"+kind);if(prefab==null)return;
            // ShowMap schedules the previous objects for destruction before adding the current row.
            // Match the newest live MapItem, not the old marker that still exists until end of frame.
            var candidates=content.GetComponentsInChildren<MapItem>(true)
                .Where(i=>blank==null||i.transform!=blank&&!i.transform.IsChildOf(blank)).ToArray();
            var reusable=reuseNative?candidates.LastOrDefault(i=>i.gameObject.activeSelf&&i.name.StartsWith(kind,StringComparison.Ordinal)&&Matches(i.node,slot)):null;
            var same=reusable!=null?reusable.GetComponent<ChapterCard>():null;
            if(same==null||same.Source!=id)
            {
                foreach(var prior in candidates)if(!ReferenceEquals(prior,reusable))
                {
                    prior.GetComponent<ChapterCard>()?.Retire();
                    prior.gameObject.SetActive(false);UnityEngine.Object.Destroy(prior.gameObject);
                }
                var obj=reusable!=null?reusable.gameObject:UnityEngine.Object.Instantiate(prefab.gameObject,content);
                obj.transform.localScale=Vector3.one;obj.SetActive(true);
                if(reusable==null){var item=obj.GetComponent<MapItem>()??obj.AddComponent<MapItem>();item.Init(node);}
                // ShowMap and SpecialShow assume an exact Start/EventPrefab always has a matching
                // End/FightPrefab. A fixed route may have two events. Use the normal MapItem cleanup.
                obj.name=kind+"(AuraChapter)";
                if(obj.GetComponent<ObjectGroup>() is ObjectGroup input)input.blocksRaycasts=false;
                same=obj.GetComponent<ChapterCard>()??obj.AddComponent<ChapterCard>();
                same.Bind(id,slot.MapArt,World.RouteMedia,World.Log,chapterArt);
            }
            // SetNodes reads the displayed control. Keep the correct saved node and its cursor after native view reconstruction.
            var card=same.GetComponent<MapItem>();if(card!=null)card.node=node;
            blank?.gameObject.SetActive(false);
            var frame=cell.Find("Frame");var chain=ui.transform.Find("Chain");
            if(frame!=null&&chain!=null&&!frame.Cast<Transform>().Any(c=>c.name.StartsWith("Chain",StringComparison.Ordinal)))
                UnityEngine.Object.Instantiate(chain.gameObject,frame).SetActive(true);
        }
        private static void CopyMapRow(MapTree.Node __0)
        {
            if(__0?.data!=null&&CurrentRoute(out _) is ModeRoute route&&__0.data.TryGetValue("Id",out string id)&&route.Nodes.Any(n=>n.Map==id))
                __0.data=new Dictionary<string,string>(__0.data,StringComparer.Ordinal);
        }
        private static void CorrectWire(NativeModes host,string[] maps,string[] data)
        {
            if(maps?.Length!=6||data?.Length!=6)return;
            var rows=ReadRows(host);if(rows==null)return;
            foreach(var p in rows){maps[p.Key]=p.Value.Slot.Map;data[p.Key]=p.Value.Slot.Content;}
        }
        private static void SelectChapterOnHost(MapManager __instance,string[] __0,string[] __1,bool __2,NetworkConnectionToClient __3)
        {
            if(CurrentRoute(out var h)==null||!ReferenceEquals(__instance,h!.boundMap)||!NetworkServer.active)return;
            if(__3!=null&&NetworkServer.localConnection!=null&&__3!=NetworkServer.localConnection)return;
            CorrectWire(h,__0,__1);
        }
        private static void ReceiveChapter(MapManager __instance,string[] __0,string[] __1)
        {
            if(CurrentRoute(out var h)==null||!ReferenceEquals(__instance,h!.boundMap))return;
            // A late packet may belong to the previous six slots. Only the sender rewrites route identities.
            if(NetworkServer.active)CorrectWire(h,__0,__1);
        }
        private static bool LoadChapter(MapManager __instance)
        {
            if(CurrentRoute(out var h)==null||!NetworkServer.active||!ReferenceEquals(__instance,h!.boundMap))return true;
            var node=__instance.ModeMapManager.MapTree?.currentNode;if(node==null)return true;
            var rows=ReadRows(h);
            if(rows==null){UIManager.Instance?.ShowTip(h.chapterError??"章节资源尚未就绪。");return false;}
            if(rows.TryGetValue(__instance.Level%6,out var fixedNode))
            {if(!h.AllowFinaleNode(fixedNode.Slot))return false;
             SetNode(h,node,fixedNode.Slot,fixedNode.Row);Diag.For(h.World.Log, "mode.route-enter")?.Write(("mode", h.installedPlan!.ModeId), ("level", __instance.Level), ("content", fixedNode.Slot.Content));}
            return true;
        }
        private static bool ContinueChapter(NormalMapManager __instance)
        {
            if(CurrentRoute(out var h) is not ModeRoute route||h!.installed is not ModeManagerProxy proxy||!ReferenceEquals(proxy.Base,__instance))return true;
            if(h.HandledFinaleMap(__instance))return false;
            int level=__instance.Level;
            if(RoleTable.Instance==null||RoleTable.Instance.InHighTide||level%12!=11&&level!=29||
                !route.Nodes.Any(n=>n.Chapter==level/6&&n.Position==level%6))return true;
            if(FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.None)FightManager.Instance.ChangeUnit(FightType.None);
            __instance.ShowMapSelect();return false;
        }
    }
    internal sealed class ChapterCard:MonoBehaviour
    {
        internal string Source {get;private set;}="";
        private ResourceLease<Sprite>? image;
        private Renderer? surface;
        private GameObject? hidden;
        private MaterialPropertyBlock? before;
        private Texture? applied;
        private HashSet<ChapterCard>? mounted;
        private Action<string>? log;

        internal void Bind(string id,string? path,MediaService? media,Action<string> write,HashSet<ChapterCard> cards)
        {
            Retire();
            Source=id;
            if(path==null||media==null||transform.Find("Front/background")?.GetComponent<Renderer>() is not Renderer renderer)return;
            log=write;
            try
            {
                image=media.Resources.TableSprite(path);
                applied=image.Value.texture;
                surface=renderer;
                before=new MaterialPropertyBlock();surface.GetPropertyBlock(before);
                var block=new MaterialPropertyBlock();surface.GetPropertyBlock(block);
                block.SetTexture("_MainTex",applied);surface.SetPropertyBlock(block);
                if(transform.Find("Front/icon") is Transform icon&&icon.gameObject.activeSelf)
                {hidden=icon.gameObject;hidden.SetActive(false);}
                mounted=cards;cards.Add(this);
            }
            catch(Exception error)
            {
                Retire();
                Diag.For(write,"mode.chapter-art-unavailable")?.Write(("node",id),("reason",error.GetBaseException()));
            }
        }

        internal void Retire()
        {
            mounted?.Remove(this);mounted=null;
            var held=image;image=null;
            try
            {
                if(surface!=null&&before!=null)
                {
                    var current=new MaterialPropertyBlock();surface.GetPropertyBlock(current);
                    if(current.GetTexture("_MainTex")==applied)surface.SetPropertyBlock(before.isEmpty?null:before);
                }
                if(hidden!=null&&!hidden.activeSelf)hidden.SetActive(true);
            }
            catch(Exception error)
            {if(log!=null)Diag.For(log,"mode.chapter-art-restore-failed")?.Write(("node",Source),("reason",error.GetBaseException()));}
            finally
            {
                Source="";surface=null;before=null;applied=null;hidden=null;log=null;
                held?.Dispose();
            }
        }
        private void OnDestroy()=>Retire();
    }
}
