using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        private static Result<Unit> ValidateExpedition(ModeSpec mode)
        {
            var rules=mode.Expedition;if(rules==null)return Ok();
            var cardRules=ValidateCardRules(rules);if(!cardRules.IsSuccess)return cardRules;
            if(mode.BaseMode!="Normal"||mode.Route!=null||mode.Sections.Any(s=>
                (s.Section==ModeSection.Map||s.Section==ModeSection.Node)&&s.Behavior!=ModeBehavior.Inherit)||
                rules.MinimumOriginCap<0||rules.MinimumOriginCap>10000||rules.FirstEliteFloor<1||rules.LateBossFloor<1||rules.EndlessFloor<rules.LateBossFloor||
                rules.EarlyBossEnemies.Concat(rules.LateBossEnemies).Any(id=>!Id(id))||
                rules.Themes.Count!=rules.Themes.Select(t=>t?.Option).Distinct(StringComparer.Ordinal).Count()||
                rules.Themes.Any(t=>t==null||!Id(t.Option)||string.IsNullOrWhiteSpace(t.Title)||t.Title.Length>160||
                    t.RequiredPack!=null&&!Id(t.RequiredPack)||(mode.Preparation?.DeckSize>0?
                        t.Cards.Count!=mode.Preparation.DeckSize||t.Cards.Any(id=>!Id(id)):
                        t.Cards.Count!=0||!mode.StartFields.Any(f=>f.Slot==StartSlot.Deck&&f.Options.Any(o=>o.Id==t.Option)))))
                return No(CoreErrorCode.InvalidInput,"循环地图需要独立的普通模式地图、正楼层和可定位的首领表身份。");
            var combat=ValidateExpeditionCombat(rules);if(!combat.IsSuccess)return combat;
            var enemies=ValidateExpeditionEnemies(rules);return enemies.IsSuccess?ValidateExpeditionChoices(rules):enemies;
        }
        internal static ExpeditionTheme? Theme(ModePlan plan,StartSlot slot,string option)=>
            slot==StartSlot.Deck?plan.Expedition?.Themes.FirstOrDefault(x=>x.Option==option):null;
        internal static bool LocalPack(string? pack)
        {
            if(pack==null)return true;
            var lobby=Witch.UI.UIManager.Instance?.GetUI<Witch.UI.Window.GameEntryUI>("GameEntryUI");
            var page=lobby!=null&&lobby.isActiveAndEnabled?lobby.cardPackUI:null;
            return page!=null&&page.TotalCardPack.Count>0?page.UseCardPack.Contains(pack):Singleton<GameRuntimeData>.Instance?.UseCardPack?.Contains(pack)==true;
        }
        internal bool AllowsTheme(ModePlan plan,StartSlot slot,string option,OwnerRef member,string? selectedPack)
        {
            var pack=Theme(plan,slot,option)?.RequiredPack;
            if(pack==null)return true;
            if(member.Equals(host.LocalPlayer))return LocalPack(pack);
            return pack==selectedPack&&Singleton<GameConfigManager>.Instance?.AllowedRow(DataType.CardPack,pack)!=null;
        }
    }
    internal sealed partial class NativeModes
    {
        private const string ExpeditionKey="Aura.Core.Mode.Expedition";
        private ExpeditionFloor? remoteFloor,cachedFloor;
        private string cachedFloorText="",expeditionError="";
        private ScopeRef? remoteFloorScope;

        private static NativeModes? ActiveExpedition()
        {
            var h=current;
            return h?.installedPlan?.Expedition!=null&&h.installed!=null&&h.Owns(h.installed)&&h.lifetime?.Adventure!=null?h:null;
        }
        private static bool IsDispatcher(NativeModes h,NormalMapManager manager)=>
            h.installed is ModeManagerProxy proxy&&ReferenceEquals(proxy.Base,manager);
        private void ClearExpedition()
        {deferredNotice="";deferredConsent.Clear();LocalChoiceCount=0;pendingRoleGrant=false;replicaChoicesScope=null;observedEligibility=pendingPackOrder="";pendingPackOffer=null;lastBook=null;lastBookText=null;readyCosts.Clear();readyOrder="";remoteProgress=new ExpeditionProgress();remoteFloor=null;cachedFloor=null;cachedFloorText="";remoteFloorScope=null;expeditionError="";replicaChoices=Array.Empty<ExpeditionDecision>();seenChoices="";CloseGrantOpening();World.ClearProgressReceipts();ClearExpeditionDelivery();}
        private ExpeditionFloor? ReadFloor()
        {
            if(World.IsRemote)return remoteFloorScope.HasValue&&remoteFloorScope.Equals(lifetime?.Adventure)?remoteFloor:null;
            var save=GameSaveManager.GetNowSave();
            if(save?.GameVars==null)return null;
            NativeWriteReceipt.Check(save);
            if(!save.GameVars.TryGetValue(ExpeditionKey,out string raw))return null;
            if(cachedFloor!=null&&cachedFloorText==raw&&cachedFloor.Valid(installedPlan!.ModeId,World.CurrentSave))return cachedFloor;
            var document=JsonConvert.DeserializeObject<ExpeditionFloor>(raw);
            if(document?.Valid(installedPlan!.ModeId,World.CurrentSave)!=true)throw new InvalidOperationException("当前循环地图的存档身份、版本或节点原件不完整。");
            cachedFloorText=raw;return cachedFloor=document;
        }
        private void ExpeditionProblem(Exception error)
        {
            string why=error.GetBaseException().Message;if(expeditionError==why)return;expeditionError=why;
            Diag.For(World.Log, "mode.expedition-paused")?.Write(("reason", why));
            UIManager.Instance?.ShowTip(why.Contains("blessing_")?"正在核对本源触发的超凡祝福，请等待角色同步。":why);
        }
        private MapTree.Node SlotNode(ExpeditionSlot slot,Dice origin)
        {
            return new MapTree.Node(slot.Data["Note"]){type=slot.Data["Note"],data=new Dictionary<string,string>(slot.Data,StringComparer.Ordinal),
                NodeDice=NodeDiceAt(origin,slot.Cursor)};
        }
        private ExpeditionFloor EnsureFloor(NormalMapManager manager,bool mayAdvance)
        {
            if(!expeditionSelectorsReady)throw new InvalidOperationException("循环地图的原生锁槽或候选读取点尚未就绪。");
            if(!NetworkServer.active||!IsDispatcher(this,manager)||installedPlan==null||World.CurrentSave.Length==0)throw new InvalidOperationException("原房间和存档尚未绑定。");
            var save=GameSaveManager.GetNowSave();
            if(save!=null)NativeWriteReceipt.Check(save);
            if(save?.mapTree?.treedice==null||save.GameVars==null||Attr(save)!=installedPlan.ModeId||save.Level!=manager.Level)
                throw new InvalidOperationException("原生地图和当前权威进度尚未一致。");
            var prior=ReadFloor();
            if(prior!=null&&manager.Level<6)return prior;
            if(manager.Level<0||manager.Level>6||manager.Level==6&&!mayAdvance||prior==null&&manager.Level!=0)
                throw new InvalidOperationException("原楼层或已完成的第六节点缺少凭据。");
            if(prior!=null&&installedPlan.Expedition?.Choices!=null)CreateFloorDecisions(prior);
            var next=ExpeditionFloor.Create(installedPlan,World.CurrentSave,prior?.Run??Guid.NewGuid().ToString("N"),
                prior==null?1:checked(prior.Floor+1),save.Seed);
            next.Pressure=prior?.Pressure??1;next.Evolution=prior?.Evolution??0;next.PressureSeeded=prior?.PressureSeeded==true;
            if(next.PressureSeeded&&next.Floor>=installedPlan.Expedition!.EndlessFloor&&installedPlan.Expedition.Choices!=null)
                next.Pressure=Math.Max(next.Pressure,installedPlan.Expedition.Choices.EndlessPressureMinimum);
            string raw=JsonConvert.SerializeObject(next,Formatting.None);
            var oldTree=save.mapTree;var oldNode=save.LastNode;int oldLevel=save.Level;
            var tree=new MapTree{treedice=oldTree.treedice};
            tree.root.NodeDice=tree.treedice;
            tree.DefaultNode.Add(SlotNode(next.Rest,tree.treedice));
            tree.DefaultNode.Add(SlotNode(next.Boss,tree.treedice));
            tree.SelectNode.AddRange(next.Offers.Select(o=>SlotNode(o,tree.treedice)));
            tree.hasUsed.Add(0);
            var originalMap=boundMap;
            void BindConfirmedFloor()
            {
                if(originalMap==null||!ReferenceEquals(originalMap,boundMap)||!ReferenceEquals(GameSaveManager.GetNowSave(),save)||
                    !ReferenceEquals(save.mapTree,tree)||!IsDispatcher(this,manager))return;
                originalMap.SetLevel(0);originalMap.mapList=Array.Empty<string>();originalMap.mapData=Array.Empty<string>();
                cachedFloor=next;cachedFloorText=raw;expeditionError="";World.PublishFinale();
            }
            NativeWriteReceipt.Commit(save,()=>{save.mapTree=tree;save.LastNode=tree.root;save.Level=0;},()=>
            {
                if(!ReferenceEquals(save.mapTree,tree))return;
                save.mapTree=oldTree;save.LastNode=oldNode;save.Level=oldLevel;
            },NativeAdventureSave.Write,SaveInfo.Load,BindConfirmedFloor,(ExpeditionKey,raw));
            BindConfirmedFloor();
            Diag.For(World.Log, "mode.expedition-floor")?.Write(
                ("mode", next.Mode), ("run", next.Run), ("floor", next.Floor),
                ("first", next.Start.Destination), ("boss", next.Boss.Destination));
            return next;
        }
        private void AttachExpedition()
        {
            AttachCardRules();
            AttachExpeditionSelectors();
            AttachExpeditionEnemies();
            void Hook(Type type,string method,string hook,bool after=false)
            {
                var target=AccessTools.Method(type,method)??throw new MissingMethodException(type.Name,method);
                var effect=new HarmonyMethod(typeof(NativeModes),hook);
                patches.Patch(target,prefix:after?null:effect,postfix:after?effect:null);
            }
            Hook(typeof(NormalMapManager),"ReadyToChangeMap",nameof(ExpeditionContinue));
            Hook(typeof(NormalMapManager),"GeneratrMap",nameof(ExpeditionGenerate));
            Hook(typeof(MapSelectUI),"SetNodes",nameof(ExpeditionSelect));
            Hook(typeof(MapSelectUI),"ReadyToSelect",nameof(ExpeditionSelect));
            Hook(typeof(MapSelectUI),"SendNode",nameof(ExpeditionSelect));
            Hook(typeof(MapSelectUI),"ShowMap",nameof(ExpeditionVisible),true);
            Hook(typeof(MapSelectUI),"TryContinue",nameof(ExpeditionGate));
            Hook(typeof(MapManager),"SelectMapOnServer",nameof(ExpeditionSend));
            Hook(typeof(MapManager),"UserCode_CmdNextMap",nameof(ExpeditionEnter));
        }
        private static bool ExpeditionContinue(NormalMapManager __instance)
        {
            var h=ActiveExpedition();if(h==null||!IsDispatcher(h,__instance))return true;
            if(!NetworkServer.active)return false;
            try
            {
                if(h.AuthorityFinale() is FinalePhase closed){if(closed.Stage=="Settlement")h.OpenSettlement(closed);return false;}
                h.EnsureFloor(__instance,true);
                if(FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.None)FightManager.Instance.ChangeUnit(FightType.None);
                __instance.ShowMapSelect();
            }
            catch(Exception error){h.ExpeditionProblem(error);}
            return false;
        }
        private static bool ExpeditionGenerate(NormalMapManager __instance)
        {
            var h=ActiveExpedition();if(h==null||!IsDispatcher(h,__instance))return true;
            if(NetworkServer.active)try{h.EnsureFloor(__instance,false);}catch(Exception error){h.ExpeditionProblem(error);}
            return false;
        }
        private static void ExpeditionSelect(MapSelectUI __instance)=>DrawExpedition(__instance,false);
        private static void ExpeditionVisible(MapSelectUI __instance){DrawExpedition(__instance,true);}
        private static void DrawExpedition(MapSelectUI view,bool visible)
        {
            var h=ActiveExpedition();
            if(h==null||!h.OwnsView(view))return;
            try
            {
                var floor=h.ReadFloor();if(floor==null)return;
                var nodes=view.GetNodes();
                if(nodes?.Length!=6)return;
                for(int i=0;i<6;i+=5)
                {
                    var fixedNode=i==0?floor.Start:floor.Boss;
                    var spec=new FixedRouteNode(0,i,RouteNodeKind.Encounter,fixedNode.Map,fixedNode.Destination);
                    if(nodes[i]==null)continue;
                    if(h.World.IsRemote)
                    {
                        var map=h.boundMap!;
                        if(!visible||map.mapList?.Length!=6||map.mapData?.Length!=6||map.mapList[i]!=spec.Map||map.mapData[i]!=spec.Content)continue;
                    }
                    else if(!Matches(nodes[i],spec)||nodes[i].NodeDice==null)
                    {
                        var raw=h.SlotNode(fixedNode,h.boundMap!.ModeMapManager.MapTree.treedice);nodes[i].data=raw.data;nodes[i].NodeDice=raw.NodeDice;
                    }
                    if(nodes[i].data!=null)h.FixedVisual(view,spec,nodes[i],true);
                }
            }
            catch(Exception error){h.ExpeditionProblem(error);}
        }
        private static bool ExpeditionGate(MapSelectUI __instance)
        {
            var h=ActiveExpedition();if(h==null)return true;
            if(!h.OwnsView(__instance))return false;
            try
            {
                if(h.ReadFloor()==null||h.LocalFinale()!=null)return false;
                if(!h.NeedsDecisions())return true;
                h.RefreshExpeditionPanel();h.World.expeditionChoices?.Resume();return false;
            }
            catch(Exception error){h.ExpeditionProblem(error);return false;}
        }
        private static void ExpeditionSend(MapManager __instance,string[] __0,string[] __1,bool __2,NetworkConnectionToClient __3)
        {
            var h=ActiveExpedition();
            if(h==null||!NetworkServer.active||!ReferenceEquals(h.boundMap,__instance)||__3!=null&&__3!=NetworkServer.localConnection||
                __0?.Length!=6||__1?.Length!=6)return;
            try
            {
                var f=h.ReadFloor();if(f==null)return;
                __0[0]=f.Start.Map;__1[0]=f.Start.Destination;__0[5]=f.Boss.Map;__1[5]=f.Boss.Destination;
            }catch(Exception error){h.ExpeditionProblem(error);}
        }
        private static bool ExpeditionEnter(MapManager __instance)
        {
            var h=ActiveExpedition();if(h==null||!NetworkServer.active||!ReferenceEquals(h.boundMap,__instance))return true;
            try
            {
                if(h.AuthorityFinale()!=null||h.NeedsDecisions())return false;
                var f=h.ReadFloor();var node=__instance.ModeMapManager.MapTree?.currentNode;
                if(f==null||node==null||__instance.Level<0||__instance.Level>=6)return false;
                var slot=__instance.Level==0?f.Start:__instance.Level==5?f.Boss:null;
                if(slot==null)
                {
                    if(node.data==null||!f.Offers.Any(offer=>node.data.TryGetValue("Id",out var id)&&id==offer.Map&&node.data.TryGetValue("NodeId",out var dest)&&dest==offer.Destination))return false;
                    h.AcceptExpeditionNode(f,node,__instance.Level);return h.GateExpeditionNode(f,__instance,node);
                }
                if(node.data==null||!node.data.TryGetValue("Id",out var prior)||prior!=slot.Map||!node.data.TryGetValue("NodeId",out var content)||content!=slot.Destination||node.NodeDice==null)
                {var ready=h.SlotNode(slot,__instance.ModeMapManager.MapTree!.treedice);node.data=ready.data;node.NodeDice=ready.NodeDice;}
                h.AcceptExpeditionNode(f,node,__instance.Level);return h.GateExpeditionNode(f,__instance,node);
            }catch(Exception error){h.ExpeditionProblem(error);return false;}
        }
        internal void SnapshotExpedition(ModePlan mode,IDictionary<string,string> values)
        {
            if(mode.Expedition==null||ActiveExpedition()!=this)return;
            try
            {
                var floor=ReadFloor();if(floor==null)return;
                // A new room generation must re-send the corresponding frozen policy and the token in the same projection value.
                var snapshot=JObject.FromObject(floor);if(DeliveryToken() is string token)snapshot["admission"]=token;
                if(stoppedRoster.Length==64&&stoppedRoster==OriginalRosterToken())snapshot["rosterInterrupted"]=stoppedRoster;
                values["expedition"]=snapshot.ToString(Formatting.None);
            }
            catch(Exception error){ExpeditionProblem(error);}
        }
        internal void ReceiveExpedition(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            if(!World.IsRemote||scope.Kind!=ScopeKind.Adventure||!delta.TryGetValue("expedition",out var raw))return;
            if(raw==null){remoteFloor=null;replicaToken=reportedToken="";return;}
            var plan=World.Plan(World.HostAccess,scope);if(!plan.IsSuccess||plan.Value.Expedition==null)return;
            try
            {
                var body=JObject.Parse(raw);var next=body.ToObject<ExpeditionFloor>();
                if(next?.Valid(plan.Value.ModeId,World.CurrentSave)!=true)return;
                if(remoteFloorScope.Equals(scope)&&remoteFloor!=null&&(remoteFloor.Run!=next.Run||remoteFloor.Floor>next.Floor||remoteFloor.Floor==next.Floor&&(remoteFloor.Visited?.Position??-1)>(next.Visited?.Position??-1)))return;
                remoteFloor=next;remoteFloorScope=scope;replicaToken=(string?)body["admission"]??"";
                if((string?)body["rosterInterrupted"] is string failed)StopOriginalRoster(failed);
                var view=UIManager.Instance?.GetUI<MapSelectUI>("MapSelectUI");if(view!=null)ExpeditionVisible(view);
            }
            catch(Exception error){ExpeditionProblem(error);}
        }
    }
}
