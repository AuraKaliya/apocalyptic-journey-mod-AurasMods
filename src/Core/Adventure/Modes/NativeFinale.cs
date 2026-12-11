using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using Witch;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private sealed class VictoryLease
        {
            internal ScopeRef Battle;
            internal AdventureModeService.ModeLifetime Lifetime=null!;
            internal FightManager Fight=null!;
            internal FightUI Screen=null!;
            internal RoleTable Role=null!;
            internal string[] Members=Array.Empty<string>();
            internal string Source="";
            internal string Run="",Level="",Mode="";
        }
        private sealed class PageLease
        {
            internal AdventureModeService.ModeLifetime Lifetime=null!;
            internal GameServer? Server;
            internal string Run="",Operation="",Stage="",Last="";
        }
        private readonly ConditionalWeakTable<object,VictoryLease> outcomes=new ConditionalWeakTable<object,VictoryLease>();
        private readonly ConditionalWeakTable<FightUI,VictoryLease> finalChests=new ConditionalWeakTable<FightUI,VictoryLease>();
        private object? resetting;
        private readonly ConditionalWeakTable<DialogueUI,PageLease> finalPages=new ConditionalWeakTable<DialogueUI,PageLease>();
        private readonly ConditionalWeakTable<GameExitUI,PageLease> exitPages=new ConditionalWeakTable<GameExitUI,PageLease>();
        private FinalePhase? remoteEnding;
        private ScopeRef? remoteEndingScope;
        private string presented="",dispatched="",admitted="",lastEndingError="";
        private float nextPageRetry;
        private float nextFinaleTick;
        private void AttachFinale()
        {
            void Hook(Type type,string point,string handler,bool after=false)
            {
                var site=AccessTools.Method(type,point)??throw new MissingMethodException(type.Name,point);
                var hook=new HarmonyMethod(typeof(NativeModes),handler);
                patches.Patch(site,prefix:after?null:hook,postfix:after?hook:null);
            }
            Hook(typeof(Fight_Win),"Init",nameof(RecordOutcome));
            var reset=AccessTools.Method(typeof(Fight_Win),"ResetStates");
            patches.Patch(reset,prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeginVictoryReset)),
                finalizer:new HarmonyMethod(typeof(NativeModes),nameof(EndVictoryReset)));
            Hook(typeof(FightUI),"ShowChest",nameof(FinaleChest));
            Hook(typeof(FightUI),"ShowBattleReward",nameof(FinaleChestClick));
            Hook(typeof(Fight_Escape),"Init",nameof(RecordOutcome));
            Hook(typeof(Fight_Escape),"ResetStates",nameof(RecordEscape));
            Hook(typeof(GameExitUI),"ReturnAsync",nameof(BeforeReturn));
            Hook(typeof(GameExitUI),"MarkSettlementRewardClaimed",nameof(FlushNativeAward));
            Hook(typeof(HouseDialogueManager),"RegisterSettlementEventListeners",nameof(FlushPendingAward));
            Hook(typeof(GameExitUI),"OnDestroy",nameof(BeforeNativeExit));
            Hook(typeof(GameExitUI),"OnDestroy",nameof(AfterNativeExit),true);
            Hook(typeof(GameServer),"EndGame",nameof(ProtectUnfinishedEnding));
            patches.Patch(AccessTools.Method(typeof(GameExitUI),"ReturnAsync"),finalizer:new HarmonyMethod(typeof(NativeModes),nameof(RecoverFailedExit)));
            var nativeEvent=AccessTools.Method(typeof(EventCenter),"EventTrigger",new[]{typeof(string),typeof(bool)});
            patches.Patch(nativeEvent,prefix:new HarmonyMethod(typeof(NativeModes),nameof(CaptureActorRound)));
        }
        private static void RecordOutcome(object __instance)
        {
            var screen=UIManager.Instance?.GetUI<FightUI>("FightUI");
            if(screen!=null&&__instance is Fight_Win)current?.finalChests.Remove(screen);
            if(CurrentRoute(out var h)?.Finale is not ModeFinale f||h!.World.EncounterBattle is not ScopeRef b||
                FightManager.Instance is not FightManager fight||fight.IsFake||fight.level!=f.MainLevel&&fight.level!=f.HiddenLevel||
                h.lifetime==null||h.World.CurrentSave.Length==0||screen==null||RoleTable.Instance==null)return;
            if(h.outcomes.TryGetValue(__instance,out _))return;
            string source="";try{source=h.Stamp(h.installedPlan!);}catch(Exception ex){h.FinaleError(ex);}
            h.outcomes.Add(__instance,new VictoryLease{Battle=b,Lifetime=h.lifetime,
                Fight=fight,Run=h.World.CurrentSave,Level=fight.level,Mode=h.installedPlan!.ModeId,Screen=screen,
                Role=RoleTable.Instance,Members=h.World.IsRemote?Array.Empty<string>():h.World.NativeFinaleMembers(),
                Source=source});
        }
        private static void BeginVictoryReset(object __instance,out object? __state)
        {var h=current;__state=h?.resetting;if(h!=null)h.resetting=__instance;}
        private static Exception? EndVictoryReset(object? __state,Exception? __exception)
        {if(current!=null)current.resetting=__state;return __exception;}
        private static bool FinaleChest(FightUI __instance)
        {
            var h=current;
            if(h==null||h.resetting==null||!h.outcomes.TryGetValue(h.resetting,out var ticket)||!ReferenceEquals(ticket.Screen,__instance)||
                !ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),__instance)||!h.World.Owns(ticket.Lifetime)||
                !ticket.Battle.Equals(h.World.EncounterBattle)||!ReferenceEquals(ticket.Fight,FightManager.Instance)||ticket.Level!=ticket.Fight.level)return true;
            h.finalChests.Remove(__instance);h.finalChests.Add(__instance,ticket);
            // Native Win listeners and score calculation have completed. Suppress this ordinary chest before it can generate a reward.
            h.Outcome(h.resetting,true);return false;
        }
        private static bool FinaleChestClick(FightUI __instance)=>current==null||!current.finalChests.TryGetValue(__instance,out _);
        private static void RecordEscape(object __instance)=>current?.Outcome(__instance,false);
        private void Outcome(object original,bool victory)
        {
            if(!outcomes.TryGetValue(original,out var ticket))return;
            outcomes.Remove(original);
            if(!World.Owns(ticket.Lifetime)||!ticket.Battle.Equals(World.EncounterBattle)||World.IsRemote||!ReferenceEquals(ticket.Fight,FightManager.Instance)||
                ticket.Fight.level!=ticket.Level||World.CurrentSave!=ticket.Run||installedPlan?.ModeId!=ticket.Mode||
                installedPlan.Spec.Route?.Finale is not ModeFinale spec||!ReferenceEquals(RoleTable.Instance,ticket.Role))return;
            try
            {
                var state=AuthorityFinale();
                if(state==null&&ticket.Level==spec.MainLevel)
                {
                    state=new FinalePhase{Operation=AtomicFileStore.Key(ticket.Run+"\n"+ticket.Mode+"\n"+spec.MainLevel),Run=ticket.Run,Mode=ticket.Mode,
                        Members=ticket.Members.ToList(),Stage="MainRetry",Source=ticket.Source};
                }
                if(state==null||state.Source!=ticket.Source||ticket.Source.Length==0)return;
                if(ticket.Level==spec.MainLevel&&state.Stage=="MainRetry")
                {
                    if(victory)
                    {
                        bool key=RoleTable.Instance.cardList.Any(c=>c?.data!=null&&c.data.TryGetValue("Id",out var id)&&(id==spec.RequiredCard||id==spec.LegacyCard));
                        state.Ending=key?"Hidden":"Standard";
                        state.Members=(ticket.Members.Length>0?ticket.Members:World.NativeFinaleMembers()).ToList();
                        state.Stage=key?"HiddenPrelude":"StandardDialogue";
                    }
                }
                else if(ticket.Level==spec.HiddenLevel&&state.Stage=="HiddenLive")state.Stage=victory?"HiddenDialogue":"HiddenRetry";
                else return;
                state.Ready.Clear();PersistFinale(state);
            }
            catch(Exception ex){FinaleError(ex);}
        }
        private static readonly HashSet<string> Stages=new HashSet<string>(new[]{"MainRetry","StandardDialogue","HiddenPrelude","HiddenReady","HiddenRetry","HiddenLive","HiddenDialogue","Settlement","Settled"},StringComparer.Ordinal);
        private static string MarkerFor(string mode)=>"Aura.Core.ModeFinale."+mode;
        private string Stamp(ModePlan plan)=>plan.Expedition==null?EndingDefinition.Signature(plan,World.EndingProvider(plan.Provider)):
            AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{World.EndingProvider(plan.Provider),plan.ModeId,plan.Revision.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}));
        private static bool Coherent(FinalePhase phase)
        {
            if(phase.Members==null||phase.Ready==null||phase.Members.Count==0||phase.Members.Any(string.IsNullOrWhiteSpace)||
                phase.Members.Distinct(StringComparer.Ordinal).Count()!=phase.Members.Count||phase.Ready.Distinct(StringComparer.Ordinal).Count()!=phase.Ready.Count||
                phase.Ready.Except(phase.Members).Any())return false;
            if(phase.Stage=="MainRetry")return phase.Ending=="";
            if(phase.Stage=="StandardDialogue")return phase.Ending=="Standard";
            if(phase.Stage=="Settlement"||phase.Stage=="Settled")return phase.Ending=="Hidden"||phase.Ending=="Standard"||phase.Ending=="Evacuation"&&phase.Floor>=1&&phase.Node>=0&&phase.Node<=6&&(long)(phase.Floor-1)*6+phase.Node==phase.Depth;
            return phase.Stage.StartsWith("Hidden",StringComparison.Ordinal)&&phase.Ending=="Hidden";
        }
        internal FinalePhase? AuthorityFinale()
        {
            if(World.IsRemote||World.ActiveScope.Kind!=ScopeKind.Adventure||(!ReferenceEquals(ActiveExpedition(),this)&&
                (CurrentRoute(out var owner)?.Finale==null||!ReferenceEquals(owner,this))))return null;
            var save=GameSaveManager.GetNowSave();if(save==null||installedPlan==null)return null;
            if(!save.GameVars.TryGetValue(MarkerFor(installedPlan.ModeId),out var json))
            {
                if(!RestoreLegacyEvacuation(save,installedPlan)||!save.GameVars.TryGetValue(MarkerFor(installedPlan.ModeId),out json))return null;
            }
            var state=JsonConvert.DeserializeObject<FinalePhase>(json);
            string? endKey=installedPlan.Expedition!=null?"Evacuation":installedPlan.Spec.Route?.Finale?.MainLevel;
            if(state==null||endKey==null||(installedPlan.Expedition!=null)!=(state.Ending=="Evacuation")||state.Mode!=installedPlan.ModeId||state.Run!=World.CurrentSave||state.Operation!=AtomicFileStore.Key(state.Run+"\n"+state.Mode+"\n"+endKey)||
                state.Source!=Stamp(installedPlan)||!Stages.Contains(state.Stage)||!Coherent(state))
                throw new InvalidOperationException("The original mode ending record cannot be verified.");
            return state;
        }
        private void PersistFinale(FinalePhase state)
        {
            var save=GameSaveManager.GetNowSave()??throw new InvalidOperationException("The original run is unavailable.");
            if(World.IsRemote||World.CurrentSave!=state.Run||installedPlan?.ModeId!=state.Mode)throw new InvalidOperationException("The original ending has expired.");
            WriteModeColumn(save,MarkerFor(state.Mode),JsonConvert.SerializeObject(state,Formatting.None));
            Diag.For(World.Log, "mode.ending-progress")?.Write(
                ("mode", state.Mode), ("run", state.Run), ("operation", state.Operation),
                ("phase", state.Stage), ("ready", state.Ready.Count));
            World.PublishFinale();
        }
        internal void SnapshotFinale(ModePlan plan,string recipient,Dictionary<string,string> rows)
        {
            if(plan.Spec.Route?.Finale==null&&plan.Expedition==null)return;
            try{var state=AuthorityFinale();if(state!=null)
                rows["ending"]=JsonConvert.SerializeObject(new FinalePhase{Mode=state.Mode,Run=state.Run,Operation=state.Operation,Ending=state.Ending,
                    Stage=state.Stage,Depth=state.Depth,Floor=state.Floor,Node=state.Node,Source=state.Source,Member=recipient,Participating=state.Expected(recipient),Acknowledged=state.Ready.Contains(recipient)},Formatting.None);}
            catch(Exception ex){FinaleError(ex);}
        }
        internal void ReceiveFinale(ScopeRef original,IReadOnlyDictionary<string,string?> delta)
        {
            if(!delta.TryGetValue("ending",out string? json))return;
            remoteEnding=null;remoteEndingScope=null;
            if(json==null||!original.Equals(World.ActiveScope))return;
            var state=JsonConvert.DeserializeObject<FinalePhase>(json);
            if(state!=null&&state.Member==World.LocalMember&&state.Mode==installedPlan?.ModeId&&state.Run==World.CurrentSave&&Stages.Contains(state.Stage)&&state.Source==Stamp(installedPlan!))
            {remoteEnding=state;remoteEndingScope=original;}
        }
        private FinalePhase? LocalFinale()=>World.IsRemote?(remoteEndingScope.Equals(World.ActiveScope)?remoteEnding:null):AuthorityFinale();
        internal void AcceptFinale(string player,string stage)
        {
            var state=AuthorityFinale();
            if(state==null||stage!=state.Stage||!state.Expected(player)||(!state.Dialogue&&stage!="Settlement"))return;
            if(!state.Ready.Contains(player)){state.Ready.Add(player);PersistFinale(state);}
            AdvanceFinale(state);
        }
        private void AdvanceFinale(FinalePhase state)
        {
            var actual=World.VerifiedFinaleMembers();
            if(!state.Dialogue||actual.Length==0||state.Members.Count==0||state.Members.Intersect(actual).Except(state.Ready).Any())return;
            state.Stage=state.Stage=="HiddenPrelude"?"HiddenReady":"Settlement";state.Ready.Clear();PersistFinale(state);
        }
        private void FinaleError(Exception ex)
        {
            string message=ex.GetBaseException().Message;
            if(lastEndingError!=message){lastEndingError=message;Diag.For(World.Log, "mode.ending-unverified")?.Write(("reason", message));UIManager.Instance?.ShowTip(message);}
        }
        private bool AllowFinaleNode(FixedRouteNode slot)
        {
            var f=installedPlan?.Spec.Route?.Finale;
            if(f==null||slot.Content!=f.HiddenLevel)return true;
            try
            {
                var phase=AuthorityFinale();
                if(phase!=null&&(phase.Stage=="HiddenReady"||phase.Stage=="HiddenRetry"||phase.Stage=="HiddenLive"))
                {
                    string admission=ScopeKey()+"/"+phase.Operation;
                    if(phase.Stage=="HiddenLive"&&admitted==admission)return false;
                    if(phase.Stage!="HiddenLive"){phase.Stage="HiddenLive";PersistFinale(phase);}
                    admitted=admission;
                    return true;
                }
            }
            catch(Exception ex){FinaleError(ex);}
            UIManager.Instance?.ShowTip("本局尚未完成隐藏首领的入场条件。");return false;
        }
        private bool HandledFinaleMap(NormalMapManager manager)
        {
            if(installedPlan?.Spec.Route?.Finale==null)return false;
            try
            {
                var state=LocalFinale();if(state==null)return false;
                if(state.Stage=="MainRetry"||state.Stage=="HiddenRetry")
                {
                    if(World.IsRemote)return true;
                    var spec=installedPlan.Spec.Route.Nodes.First(n=>n.Content==(state.Stage=="MainRetry"?installedPlan.Spec.Route.Finale.MainLevel:installedPlan.Spec.Route.Finale.HiddenLevel));
                    boundMap!.SetLevel(spec.Chapter*6+spec.Position);
                    if(FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.None)FightManager.Instance.ChangeUnit(FightType.None);
                    manager.ShowMapSelect();return true;
                }
                if(state.Stage=="HiddenLive")
                {
                    if(!World.IsRemote&&admitted!=ScopeKey()+"/"+state.Operation&&!World.EncounterBattle.HasValue&&
                        FightManager.Instance?.fightType!=FightType.Loss)LaunchHidden(state,installedPlan.Spec.Route.Finale);
                    return true;
                }
                TickFinale();return true;
            }
            catch(Exception ex){FinaleError(ex);return true;}
        }
        internal void TickFinale()
        {
            if(Time.unscaledTime<nextFinaleTick)return;nextFinaleTick=Time.unscaledTime+.2f;
            if(ReferenceEquals(ActiveExpedition(),this))
            {
                try
                {
                    var phase=LocalFinale();
                    if(phase?.Ending=="Evacuation"&&phase.Stage=="Settlement")OpenSettlement(phase);
                }
                catch(Exception ex){FinaleError(ex);}
                return;
            }
            if(CurrentRoute(out var owner)?.Finale is not ModeFinale spec||!ReferenceEquals(owner,this)||World.ActiveScope.Kind!=ScopeKind.Adventure||
                RoleTable.Instance==null||lifetime==null)return;
            try
            {
                var state=LocalFinale();if(state==null)return;
                if(!World.IsRemote&&state.Members.Count==0)
                    throw new InvalidOperationException("缺少原场原生玩家名单，终局保持待核。");
                if(!World.IsRemote&&state.Dialogue){AdvanceFinale(state);}
                bool member=World.IsRemote?state.Participating&&state.Member==World.LocalMember:state.Expected(World.LocalMember);
                if(!member)return;
                if(state.Stage=="HiddenReady"&&!World.IsRemote){LaunchHidden(state,spec);return;}
                if(state.Stage=="Settlement"){OpenSettlement(state);return;}
                if(!state.Dialogue||state.Acknowledged||state.Ready.Contains(World.LocalMember))return;
                var line=state.Stage=="StandardDialogue"?spec.StandardEnding:state.Stage=="HiddenPrelude"?spec.HiddenPrelude:spec.HiddenEnding;
                var ui=UIManager.Instance;
                if(ui==null||ui.GetUI<DialogueUI>("DialogueUI")!=null)return;
                string key=ScopeKey()+"/"+state.Operation+"/"+state.Stage;
                if(presented==key&&Time.unscaledTime<nextPageRetry)return;
                CloseFinalBattleViews();
                Singleton<DialogueManager>.Instance.ShowDialogue(line.First);
                var page=ui.GetUI<DialogueUI>("DialogueUI");if(page==null)return;
                presented=key;nextPageRetry=Time.unscaledTime+2;finalPages.Remove(page);finalPages.Add(page,Lease(state,line.Last));
            }
            catch(Exception ex){FinaleError(ex);}
        }
        private PageLease Lease(FinalePhase state,string last="")=>new PageLease{Lifetime=lifetime!,Server=GameServer.Instance,Run=state.Run,Operation=state.Operation,Stage=state.Stage,Last=last};
        private string ScopeKey()=>World.ActiveScope.InstanceId+"/"+World.ActiveScope.Generation;
        private static void CloseFinalBattleViews()
        {
            var ui=UIManager.Instance;if(ui==null)return;
            ui.CloseUI("MapSelectUI");ui.CloseUI("BattleRewardsUI");ui.CloseUI("FightUI");ui.CloseUI("EventUI");
        }
        internal static void FinishDialogue(ScriptExecutor? executor)
        {
            if(executor==null||CurrentRoute(out var h)?.Finale==null||UIManager.Instance?.GetUI<DialogueUI>("DialogueUI") is not DialogueUI ui||
                !h!.finalPages.TryGetValue(ui,out var page)||!h.World.Owns(page.Lifetime)||page.Last!=executor.Id||
                !ReferenceEquals(AccessTools.Field(typeof(DialogueUI),"dataConfig").GetValue(ui),executor.dataConfig))return;
            try
            {
                var state=h.LocalFinale();if(state==null||state.Operation!=page.Operation||state.Stage!=page.Stage||state.Run!=page.Run)return;
                if(!h.World.ConfirmFinale(state))return;
                h.nextPageRetry=Time.unscaledTime+2;h.finalPages.Remove(ui);Singleton<DialogueManager>.Instance.EndDialogue();
            }
            catch(Exception ex){h.FinaleError(ex);}
        }
        private void LaunchHidden(FinalePhase state,ModeFinale spec)
        {
            if(boundMap?.ModeMapManager?.MapTree is not MapTree tree||UIManager.Instance?.GetUI<DialogueUI>("DialogueUI")!=null)return;
            string dispatch=ScopeKey()+"/"+state.Operation+"/hidden";
            if(dispatched==dispatch)return;
            var slot=installedPlan!.Spec.Route!.Nodes.First(n=>n.Content==spec.HiddenLevel);
            var row=NativeRow(slot)??throw new InvalidOperationException("The installed hidden encounter is missing.");
            var node=tree.currentNode??new MapTree.Node("Fight");
            SetNode(this,node,slot,row);
            if(node.GetChild(0)==null)node.SetChild(0,new MapTree.Node("null"){NodeDice=node.NodeDice});
            tree.currentNode=node;GameSaveManager.UpdateNode(node);
            boundMap.SetLevel(slot.Chapter*6+slot.Position);
            var ids=(boundMap.mapList??Array.Empty<string>()).ToArray();var data=(boundMap.mapData??Array.Empty<string>()).ToArray();
            Array.Resize(ref ids,6);Array.Resize(ref data,6);ids[slot.Position]=slot.Map;data[slot.Position]=slot.Content;
            boundMap.mapList=ids;boundMap.mapData=data;
            CloseFinalBattleViews();dispatched=dispatch;
            try{boundMap.CmdNextMap();}catch{dispatched="";throw;}
        }
        private void OpenSettlement(FinalePhase phase)
        {
            if(UIManager.Instance is not UIManager ui||ui.GetUI<DialogueUI>("DialogueUI")!=null)return;
            if(boundMap==null||!ReferenceEquals(boundMap,MapManager.Instance))return;
            ArchiveExpeditionExit(phase);
            int target=phase.Ending=="Evacuation"?phase.Depth:32;
            if(!World.IsRemote&&boundMap.Level!=target)boundMap.SetLevel(target);
            if(boundMap.Level!=target)return;
            var screen=ui.GetUI<GameExitUI>("GameExitUI");
            if(screen==null)
            {
                CloseFinalBattleViews();
                GameExitUI.loss=false;screen=ui.ShowUI<GameExitUI>("GameExitUI");
            }
            bool owner=World.IsRemote?phase.Participating&&phase.Member==World.LocalMember:phase.Expected(World.LocalMember);
            if(owner&&screen!=null&&!exitPages.TryGetValue(screen,out _))exitPages.Add(screen,Lease(phase));
        }
    }
}
