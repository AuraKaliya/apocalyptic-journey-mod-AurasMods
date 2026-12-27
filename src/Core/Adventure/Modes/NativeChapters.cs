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
            foreach(var frame in frames.ToArray())if(frame!=null)frame.Retire();
            frames.Clear();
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
            Hook(typeof(MapSelectUI),"Start",nameof(FinishChapterView),true);
            Hook(typeof(EventUI),"Chicked",nameof(CanChooseStory));
            Hook(typeof(MapSelectUI),"DataUpdate",nameof(ChapterTitle),true);
            AttachChapterFrames();
            Hook(typeof(MapSelectUI),"SendNode",nameof(WriteChapter));
            Hook(typeof(MapSelectUI),"SetNodes",nameof(SelectFreeCells));
            Hook(typeof(MapSelectUI),"ReadyToSelect",nameof(WriteChapter));
            Hook(typeof(MapSelectUI),"ShowMap",nameof(BeforePeerChapter));
            Hook(typeof(MapSelectUI),"ShowMap",nameof(ShowChapter),true);
            Hook(typeof(MapSelectUI),"TryContinue",nameof(CanLeaveChapter));
            Hook(typeof(MapSelectUI),"ApplySyncedNodeData",nameof(CopyMapRow));
            Hook(typeof(MapManager),"SelectMapOnServer",nameof(SelectChapterOnHost));
            Hook(typeof(MapManager),"ApplyMapSyncAndShow",nameof(ReceiveChapter));
            Hook(typeof(MapManager),"UserCode_CmdNextMap",nameof(LoadChapter));
            Hook(typeof(MapManager),"UserCode_CmdAnnounceEventWait",nameof(CompleteChapterEvent),true);
            Hook(typeof(MapManager),"InvokeUserCode_CmdEventWait",nameof(ObserveChapterExit));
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
            foreach(var slot in route.Nodes)
            {
                if(NativeRow(slot)==null)
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The native chapter map or its destination is unavailable: "+slot.Map+" / "+slot.Content);
                if(slot.Seal is RouteSeal seal&&NativeRow(new FixedRouteNode(slot.Chapter,slot.Position,RouteNodeKind.Story,seal.Map,seal.Content))==null)
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The sealed chapter destination is unavailable: "+seal.Map);
            }
            var tables=Singleton<GameConfigManager>.Instance;
            bool Has(DataType type,string id)=>tables?.AllowedRow(type,id)!=null;
            foreach(var b in route.Encounters)
            {
                if(current?.chapterFramesUnavailable==true&&tables.AllowedRow(DataType.Enemy,b.Enemy) is {} actor&&
                    actor.TryGetValue("Animation",out var source)&&source.StartsWith("Mods/",StringComparison.Ordinal))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"此游戏版本尚未接入自定义战斗地图图像。");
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
            var row=tables.AllowedRow(DataType.Map,slot.Map);
            string kind=slot.Kind==RouteNodeKind.Story?"Event":"Fight";
            if(row==null||!row.TryGetValue("Type",out var actual)||actual!=kind||
                tables.AllowedRow(slot.Kind==RouteNodeKind.Story?DataType.Event:DataType.Level,slot.Content)==null)return null;
            return new Dictionary<string,string>(row,StringComparer.Ordinal){["NodeId"]=slot.Content};
        }
        private sealed class ChapterPlan
        {
            internal readonly ChapterLayout Layout;
            internal readonly Dictionary<int,Dictionary<string,string>> Rows=new();
            internal ChapterPlan(ChapterLayout layout)
            {
                Layout=layout;
                foreach(var cell in layout.Cells)if(cell.Visible is FixedRouteNode slot)
                    Rows.Add(cell.Position,NativeRow(slot)??throw new InvalidOperationException("章节节点缺少原生定义　"+slot.Map+" / "+slot.Content));
            }
        }
        private ChapterPlan? ResolveChapter()
        {
            var route=installedPlan?.Spec.Route;
            if(boundMap==null||route==null)return null;
            try
            {
                int chapter=boundMap.Level/6;
                bool reveal=route.Nodes.Any(n=>n.Chapter==chapter&&n.Seal!=null)&&ChapterLayout.CanReveal(LocalFinale()?.Stage);
                var plan=new ChapterPlan(new ChapterLayout(route,chapter,GameSaveManager.GetValue<int>(GameVar.ExLockDes),
                    GameSaveManager.GetValue<int>(GameVar.ExDeleteDes),reveal));
                chapterError=null;
                return plan;
            }
            catch(Exception error){ChapterFailure(error);return null;}
        }
        private void ChapterFailure(Exception error)
        {
            string reason=error.GetBaseException().Message;
            if(reason==chapterError)return;
            chapterError=reason;
            Diag.For(World.Log,"mode.route-unavailable")?.Write(("mode",installedPlan!.ModeId),("reason",error.GetBaseException()));
        }
        private static void ChapterTitle(MapSelectUI __instance)
        {
            if(CurrentRoute(out var h) is not ModeRoute route||!h!.OwnsView(__instance))return;
            int chapter=h.boundMap!.Level/6;
            if(chapter>=0&&chapter<route.ChapterNames.Count&&__instance.transform.Find("Title/Text/text")?.GetComponent<TMPro.TMP_Text>() is TMPro.TMP_Text label)
                label.text=route.ChapterNames[chapter].Resolve(Globals.Language);
        }
        private static void OpenChapterView(MapSelectUI __instance)
        {
            var h=current;var map=MapManager.Instance;
            if(h==null||__instance==null||!ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),__instance)||
                map?.ModeMapManager?.MapTree is not MapTree tree||h.World.CaptureLifetime() is not AdventureModeService.ModeLifetime life)return;
            if(!h.chapterViews.TryGetValue(__instance,out _))h.chapterViews.Add(__instance,new ChapterView(life,map,tree));
        }
        private static void FinishChapterView(MapSelectUI __instance)
        {
            if(!NetworkServer.active)ShowChapter(__instance);
        }
        // Mirror can deliver a chapter before the independent Core mode projection.
        // Defer only an exact registered chapter on this connection. A new map,
        // different packet or replacement window cannot inherit the pending draw.
        private sealed class PeerChapter
        {
            internal readonly MapManager Map;
            internal readonly string[] Maps,Targets;
            internal readonly NetworkConnection Connection;
            internal PeerChapter(MapManager map)
            {Map=map;Maps=map.mapList;Targets=map.mapData;Connection=NetworkClient.connection;}
        }
        private readonly ConditionalWeakTable<MapSelectUI,PeerChapter> pendingChapters=new();
        private static bool BeforePeerChapter(MapSelectUI __instance)
        {
            var h=current;var map=MapManager.Instance;
            if(h==null||!h.IsRemote||map==null||NetworkClient.connection==null||
                !ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),__instance))return true;
            h.pendingChapters.Remove(__instance);
            if(CurrentRoute(out _) is ModeRoute route)
            {
                if(ChapterLayout.MatchesWire(route,map.mapList,map.mapData)&&!h.OwnsView(__instance))
                {h.chapterViews.Remove(__instance);OpenChapterView(__instance);}
                return true;
            }
            if(!h.World.SaveIdentityPlans().Any(plan=>plan.Spec.Route is {} candidate&&ChapterLayout.MatchesWire(candidate,map.mapList,map.mapData)))return true;
            h.pendingChapters.Add(__instance,new PeerChapter(map));
            return false;
        }
        private void ResumePeerChapter(MapManager map,ModePlan plan)
        {
            if(!IsRemote||plan.Spec.Route is not ModeRoute route)return;
            var view=UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI");
            if(view==null||!pendingChapters.TryGetValue(view,out var draw))return;
            pendingChapters.Remove(view);
            if(ReferenceEquals(draw.Map,map)&&ReferenceEquals(draw.Connection,NetworkClient.connection)&&
                ReferenceEquals(draw.Maps,map.mapList)&&ReferenceEquals(draw.Targets,map.mapData)&&
                ChapterLayout.MatchesWire(route,map.mapList,map.mapData))view.ShowMap();
        }
        private bool OwnsView(MapSelectUI view)=>view!=null&&view.isActiveAndEnabled&&
            ReferenceEquals(UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI"),view)&&chapterViews.TryGetValue(view,out var original)&&
            World.Owns(original.Life)&&ReferenceEquals(boundMap,original.Map)&&ReferenceEquals(original.Tree,boundMap?.ModeMapManager?.MapTree);
        private static bool CanLeaveChapter(MapSelectUI __instance)
        {
            if(current is {} receiver&&receiver.pendingChapters.TryGetValue(__instance,out _))return false;
            if(CurrentRoute(out var h) is not ModeRoute route||!Slots(route,h!.boundMap!.Level).Any())return true;
            if(!h!.OwnsView(__instance))return false;
            if(h.ResolveChapter() is ChapterPlan plan&&(!NetworkServer.active||h.ApplyChapter(__instance,plan,__instance.GetNodes())))return true;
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
            if(CurrentRoute(out var host) is not ModeRoute route||!host!.OwnsView(__instance)||!NetworkServer.active||
                !Slots(route,host.boundMap!.Level).Any()||GameSaveManager.GetNode()==null)return;
            if(host.ResolveChapter() is ChapterPlan plan)
                host.ApplyChapter(__instance,plan,__instance.GetNodes());
        }
        private static void ShowChapter(MapSelectUI __instance)
        {
            if(CurrentRoute(out var host) is not ModeRoute route||!host!.OwnsView(__instance))return;
            ChapterTitle(__instance);
            if(NetworkServer.active){WriteChapter(__instance);return;}
            var manager=host.boundMap!;
            if(manager.mapList?.Length!=6||manager.mapData?.Length!=6)return;
            // Peers render exactly the identity received from the authority, including a seal.
            foreach(var declared in Slots(route,manager.Level))
            {
                var slot=declared;
                if(declared.Seal is RouteSeal seal&&manager.mapList[declared.Position]==seal.Map)
                    slot=new FixedRouteNode(declared.Chapter,declared.Position,RouteNodeKind.Story,seal.Map,seal.Content,seal.Icon);
                if(manager.mapList[slot.Position]!=slot.Map||manager.mapData[slot.Position]!=slot.Content)continue;
                var grid=__instance.transform.Find("Map/NodeContent");
                if(grid==null||grid.childCount<=slot.Position)continue;
                var visible=grid.GetChild(slot.Position).Find("Content")?.GetComponentsInChildren<MapItem>()
                    .LastOrDefault(i=>i!=null&&i.gameObject.activeSelf&&Matches(i.node,slot));
                if(visible!=null)host.TryFixedVisual(__instance,slot,visible.node,true);
            }
        }
        private static bool Matches(MapTree.Node? node,FixedRouteNode slot)=>node?.data!=null&&
            node.data.TryGetValue("Id",out var id)&&id==slot.Map&&node.data.TryGetValue("NodeId",out var target)&&target==slot.Content;
        private void TryFixedVisual(MapSelectUI ui,FixedRouteNode slot,MapTree.Node node,bool reuseNative,bool locked=true)
        {
            try{FixedVisual(ui,slot,node,reuseNative,locked);}
            catch(Exception error){FrameError(slot.Map,error);}
        }
        private void FixedVisual(MapSelectUI ui,FixedRouteNode slot,MapTree.Node node,bool reuseNative,bool locked=true)
        {
            int position=slot.Position;
            var grid=ui.transform.Find("Map/NodeContent");
            if(grid==null||grid.childCount<=position)return;
            var cell=grid.GetChild(position);var content=cell.Find("Content");if(content==null)return;
            string kind=node.data["Type"]+"Prefab",id=node.data["Id"]+"/"+node.data["NodeId"]+"/"+slot.MapArt;
            var blank=content.Find("Null");
            if(locked)
            {
                blank?.gameObject.SetActive(false);
                var frame=cell.Find("Frame");var chain=ui.transform.Find("Chain");
                if(frame!=null&&chain!=null&&!frame.Cast<Transform>().Any(c=>c.name.StartsWith("Chain",StringComparison.Ordinal)))
                    UnityEngine.Object.Instantiate(chain.gameObject,frame).SetActive(true);
            }
            var prefab=ui.transform.Find("MapSelect/"+kind);if(prefab==null)return;
            // ShowMap schedules the previous objects for destruction before adding the current row.
            // Match the newest live MapItem, not the old marker that still exists until end of frame.
            var candidates=content.GetComponentsInChildren<MapItem>(true)
                .Where(i=>blank==null||i.transform!=blank&&!i.transform.IsChildOf(blank)).ToArray();
            var reusable=reuseNative?candidates.LastOrDefault(i=>i.gameObject.activeSelf&&i.name.StartsWith(kind,StringComparison.Ordinal)&&Matches(i.node,slot)):null;
            var same=reusable!=null?reusable.GetComponent<ChapterCard>():null;
            if(same==null||same.Source!=id)
            {
                var obj=reusable!=null?reusable.gameObject:UnityEngine.Object.Instantiate(prefab.gameObject,content);
                try
                {
                    obj.transform.localScale=Vector3.one;obj.SetActive(true);
                    if(reusable==null){var item=obj.GetComponent<MapItem>()??obj.AddComponent<MapItem>();item.Init(node);}
                }
                catch
                {
                    if(reusable==null){obj.SetActive(false);UnityEngine.Object.Destroy(obj);}
                    throw;
                }
                foreach(var prior in candidates)if(!ReferenceEquals(prior,reusable))
                {
                    prior.GetComponent<ChapterCard>()?.Retire();
                    prior.gameObject.SetActive(false);UnityEngine.Object.Destroy(prior.gameObject);
                }
                // ShowMap and SpecialShow assume an exact Start/EventPrefab always has a matching
                // End/FightPrefab. A fixed route may have two events. Use the normal MapItem cleanup.
                obj.name=kind+"(AuraChapter)";
                if(obj.GetComponent<ObjectGroup>() is ObjectGroup input)input.blocksRaycasts=!locked;
                same=obj.GetComponent<ChapterCard>()??obj.AddComponent<ChapterCard>();
                bool icon=installedPlan?.Spec.Route?.Nodes.Any(n=>n.Seal?.Map==slot.Map)==true;
                same.Bind(id,slot.MapArt,World.RouteMedia,World.Log,chapterArt,icon);
            }
            // SetNodes reads the displayed control. Keep the correct saved node and its cursor after native view reconstruction.
            var card=same.GetComponent<MapItem>();if(card!=null)card.node=node;
            blank?.gameObject.SetActive(false);
            if(!locked&&card!=null){card.hasSelected=true;blank?.SetAsLastSibling();}
        }
        private static void CopyMapRow(MapTree.Node __0)
        {
            if(__0?.data!=null&&CurrentRoute(out _) is ModeRoute route&&__0.data.TryGetValue("Id",out string id)&&route.Nodes.Any(n=>n.Map==id||n.Seal?.Map==id))
                __0.data=new Dictionary<string,string>(__0.data,StringComparer.Ordinal);
        }
        private static bool CorrectWire(NativeModes host,string[] maps,string[] data)
        {
            if(!Slots(host.installedPlan!.Spec.Route!,host.boundMap!.Level).Any())return true;
            if(maps?.Length!=6||data?.Length!=6||host.ResolveChapter() is not ChapterPlan plan)return false;
            foreach(var cell in plan.Layout.Cells)if(cell.Visible is FixedRouteNode slot)
            {maps[cell.Position]=slot.Map;data[cell.Position]=slot.Content;}
            return true;
        }
        private static bool SelectChapterOnHost(MapManager __instance,string[] __0,string[] __1,bool __2,NetworkConnectionToClient __3)
        {
            if(CurrentRoute(out var h)==null||!ReferenceEquals(__instance,h!.boundMap)||!NetworkServer.active)return true;
            if(__3!=null&&__3!=NetworkServer.localConnection)return false;
            return CorrectWire(h,__0,__1);
        }
        private static bool ReceiveChapter(MapManager __instance,string[] __0,string[] __1)
        {
            if(CurrentRoute(out var h)==null||!ReferenceEquals(__instance,h!.boundMap))return true;
            // A late packet may belong to the previous six slots. Only the sender rewrites route identities.
            return !NetworkServer.active||CorrectWire(h,__0,__1);
        }
        private static bool LoadChapter(MapManager __instance)
        {
            if(CurrentRoute(out var h) is not ModeRoute route||!NetworkServer.active||!ReferenceEquals(__instance,h!.boundMap)||!Slots(route,__instance.Level).Any())return true;
            if(h.ReadPendingEvent()!=null||!h.World.CanTravelOpening(true,out _))return false;
            MapTree.Node node;
            try{node=SavedCell(GameSaveManager.GetNode(),__instance.Level);}
            catch(Exception error){h.ChapterFailure(error);UIManager.Instance?.ShowTip(h.chapterError);return false;}
            if(h.ResolveChapter() is not ChapterPlan plan)
            {UIManager.Instance?.ShowTip(h.chapterError??"章节资源尚未就绪。");return false;}
            var cell=plan.Layout.Cells[__instance.Level%6];
            if(cell.Declared is FixedRouteNode slot)
            {
                if(cell.Sealed){UIManager.Instance?.ShowTip("此处仍有封印。");return false;}
                if(!h.AllowFinaleNode(slot))return false;
                SetNode(h,node,slot,plan.Rows[cell.Position]);
                h.RememberEvent(slot);
                Diag.For(h.World.Log, "mode.route-enter")?.Write(("mode", h.installedPlan!.ModeId), ("level", __instance.Level), ("content", slot.Content));
            }
            __instance.ModeMapManager.MapTree.currentNode=node;
            return true;
        }
        private static bool ContinueChapter(NormalMapManager __instance)
        {
            if(CurrentRoute(out var h) is not ModeRoute route||h!.installed is not ModeManagerProxy proxy||!ReferenceEquals(proxy.Base,__instance))return true;
            if(h.ResumeChapterEvent(__instance)||h.HandledFinaleMap(__instance))return false;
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
        private readonly ChapterSurface art=new();
        private HashSet<ChapterCard>? mounted;
        private Action<string>? log;

        internal void Bind(string id,string? path,MediaService? media,Action<string> write,HashSet<ChapterCard> cards,bool iconOnly)
        {
            Retire();
            Source=id;
            if(path==null||media==null||transform.Find(iconOnly?"Front/icon":"Front/background")?.GetComponent<Renderer>() is not Renderer renderer)return;
            log=write;
            try
            {
                image=media.Resources.TableSprite(path);
                art.SetSurface(renderer,image.Value.texture,iconOnly);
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
            try{art.Retire();}
            catch(Exception error)
            {if(log!=null)Diag.For(log,"mode.chapter-art-restore-failed")?.Write(("node",Source),("reason",error.GetBaseException()));}
            finally{Source="";log=null;held?.Dispose();}
        }
        private void OnDestroy()=>Retire();
    }

    internal sealed class ChapterSurface
    {
        private Renderer? surface;
        private GameObject? hidden;
        private Material? before,owned;
        private Vector3? priorScale;
        private static readonly Vector3 SealScale=new Vector3(128,128,1);
        // URP uses _BaseMap for the story card. Match MapItem's mainTexture
        // semantics, leave its shared original alone, and verify before hiding the glyph.
        internal void SetSurface(Renderer renderer,Texture texture,bool iconOnly)
        {
            if(texture==null||renderer.sharedMaterial==null)throw new InvalidOperationException("地图卡面缺少纹理或材质。");
            var block=new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block,0);
            if(block.isEmpty)renderer.GetPropertyBlock(block);
            if(block.HasTexture("_BaseMap")||block.HasTexture("_MainTex"))throw new InvalidOperationException("当前卡面已有外部图像。");
            surface=renderer;before=renderer.sharedMaterial;
            owned=new Material(before){name="Aura.ChapterCard",hideFlags=HideFlags.HideAndDontSave};
            owned.mainTexture=texture;
            if(owned.HasProperty("_BaseMap"))owned.SetTexture("_BaseMap",texture);
            if(owned.HasProperty("_MainTex"))owned.SetTexture("_MainTex",texture);
            renderer.sharedMaterial=owned;
            if(renderer.sharedMaterial.mainTexture!=texture)throw new InvalidOperationException("地图卡面写入未生效。");
            if(iconOnly){priorScale=renderer.transform.localScale;renderer.transform.localScale=SealScale;}
            else if(renderer.transform.parent?.Find("icon") is Transform icon&&icon.gameObject.activeSelf)
            {hidden=icon.gameObject;hidden.SetActive(false);}
        }
        internal void Retire()
        {
            try
            {
                if(surface!=null&&owned!=null&&surface.sharedMaterial==owned)
                {
                    surface.sharedMaterial=before;
                    if(priorScale.HasValue&&surface.transform.localScale==SealScale)surface.transform.localScale=priorScale.Value;
                    if(hidden!=null&&!hidden.activeSelf)hidden.SetActive(true);
                }
            }
            finally
            {
                if(owned!=null){if(Application.isPlaying)UnityEngine.Object.Destroy(owned);else UnityEngine.Object.DestroyImmediate(owned);}
                surface=null;before=null;owned=null;priorScale=null;hidden=null;
            }
        }
    }
}
