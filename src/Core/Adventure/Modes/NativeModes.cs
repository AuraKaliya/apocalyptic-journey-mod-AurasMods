#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Mirror;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch;
using Witch.Core;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        internal readonly AdventureModeService World;
        private static NativeModes? current;
        private const string PatchId="Aura.Core.Adventure.Modes";
        private readonly Harmony patches=new Harmony(PatchId);
        private ModePlan? opening;
        private bool needsSelection;
        private MapManager? boundMap;
        private IModeManager? installed;
        private AdventureModeService.ModeLifetime? lifetime;
        private ModePlan? installedPlan;
        internal bool IsRemote=>NetworkClient.active&&!NetworkServer.active;
        private readonly HashSet<string> restored=new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> freshlyCreated=new HashSet<string>(StringComparer.Ordinal);
        private bool collectingForLaunch;
        private sealed class NativeOpening
        {
            internal RoleTable Role=null!;
            internal bool Personal;
            internal DataConfig[]? Deck,Relics;
        }
        private NativeOpening? nativeOpening;
        private readonly Dictionary<SaveInfo,string> serializing=new Dictionary<SaveInfo,string>();
        private TimeSpan nextSaveWarning;
        private const string Signature="Aura.Core.Start",Companion="Aura.Core.Familiar",Grant="Aura.Core.StartSlot";
        private readonly GUI.ModeCards cards;
        internal NativeModes(AdventureModeService w,GUI.ModeCards cards){World=w;this.cards=cards;}
        internal void Attach()
        {
            if(ReferenceEquals(current,this))return;current=this;
            World.CurrentMode=Current;World.SaveIdentity=SaveKey;World.IsDefinition=Exists;
            AttachRoomSaveProjection();
            AttachChapters();
            AttachExpedition();
            AttachBattleRules();
            ModHookRegistry.AddBefore("ModeChoiceUI.NormalMode",c=>Call(h=>h.ordinaryMenu=c.Target as ModeChoiceUI));
            ModHookRegistry.AddAfter("GameSaveManager.Select",SaveSelected);
            ModHookRegistry.AddBefore("ModeChoiceUI.CreateNewSave",Creating);
            ModHookRegistry.AddBefore("ModeChoiceUI.StartLobby",InstallMode);
            ModHookRegistry.AddBefore("GameEntryUI.Init",InstallMode);
            ModHookRegistry.AddBefore("GameApp.ReturnToMenu",ReturningToMenu);
            ModHookRegistry.AddBefore("LobbyManager.QuitLobby",LeavingLobby);
            ModHookRegistry.AddAfter("ModeChoiceUI.CreateNewSave",Created);
            ModHookRegistry.AddBefore("ModeChoiceUI.ReturnGame",Resuming);
            AttachSaveFilter();
            AttachIndexed();
            ModHookRegistry.AddAfter("ModeChoiceUI.RefreshBeforeSaveCache",CacheSavedModes);
            patches.Patch(AccessTools.Method(typeof(SaveInfo),nameof(SaveInfo.Save)),prefix:new HarmonyMethod(typeof(NativeModes),nameof(RouteSave)));
            ModHookRegistry.AddBefore("SaveInfo.Save",BeforeSave);
            ModHookRegistry.AddAfter("SaveInfo.Save",AfterSave);
            ModHookRegistry.AddBefore("GameServer.StartRole",BeforeStartRole);
            ModHookRegistry.AddAfter("GameServer.StartRole",ReadyForFirstSave);
            ModHookRegistry.AddAfter("GameEntryUI.SetReady",OrdinaryReadyChanged);
            ModHookRegistry.AddBefore("GameEntryUI.OpenWindow",c=>Call(h=>{
                if(ReferenceEquals(c.Target,h.OrdinaryWindow()))h.RecheckOwnReady("已重新打开备战，请确认选择后重新准备。");
            }));
            ModHookRegistry.AddAfter("GameEntryUI.CheckCareer",AfterOrdinaryCareer);
            ModHookRegistry.AddBefore("MapManager.SetMap",MapBefore);
            ModHookRegistry.AddAfter("MapManager.SetMap",MapAfter);
            ModHookRegistry.AddBefore("GameEntryUI.CheckCareer",BeforeCareer);
            patches.Patch(AccessTools.Method(typeof(GameEntryUI),"ChangeReady"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(CanReady)));
            patches.Patch(AccessTools.Method(typeof(GameServer),"StartGame"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(CanStart)));
            patches.Patch(AccessTools.Method(typeof(GameEntryUI),"StartGame"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeforeHostDeparture)));
            ModHookRegistry.AddBefore("PlayerManager.CmdSyncRoleTable",ClientCollect);
            ModHookRegistry.AddBefore("GameServer.ReceiveRoleTable",ServerCollect);
            ModHookRegistry.AddBefore("GameEntryUI.NormalGame",BeforeLocalOpening);
            ModHookRegistry.AddAfter("GameEntryUI.NormalGame",AfterLocalOpening);
            ModHookRegistry.AddAfter("GameEntryUI.OpenWindow",c=>Call(h=>{h.buildingChoices=false;h.World.ResumeRandomSelection();}));
            ModHookRegistry.AddBefore("GameEntryUI.ShowCareer",c=>Call(h=>h.buildingChoices=true));
            ModHookRegistry.AddAfter("GameEntryUI.ShowCareer",c=>Call(h=>{h.buildingChoices=false;h.World.ResumeRandomSelection();}));
            ModHookRegistry.AddAfter("GameEntryUI.ShowDetail",c=>Call(h=>h.ObserveSelection(c)));
            AttachOpeningGates();
            ModHookRegistry.AddAfter("MapManager.MapUIStart",AdventureSeen);
            ModHookRegistry.AddAfter("ModeChoiceUI.DataUpdate",Buttons);
            ModHookRegistry.AddAfter("ModeChoiceUI.Init",Buttons);
            ModHookRegistry.AddAfter("ModeChoiceUI.OnDisable",c=>Call(h=>{h.ordinaryMenu=null;h.CloseModePrompt(c.Target as ModeChoiceUI);}));
            ModHookRegistry.AddAfter("GameEntryUI.Init",LobbyChoices);
            ModHookRegistry.AddAfter("GameEntryUI.UpdateLobby",LobbyChoices);
        }
        internal void Detach(){CloseModePrompt(promptOwner);cards.Dispose();if(ReferenceEquals(current,this))current=null;ReleaseSelection();patches.UnpatchAll(PatchId);
            foreach(var pair in serializing)pair.Key.modeType=pair.Value;serializing.Clear();}
        private static void Call(Action<NativeModes> f){var n=current;if(n==null)return;try{f(n);}catch(Exception e){Diag.For(n.World.Log, "mode.native-rejected")?.Write(("reason", e.GetBaseException()));}}
        internal static string? Attr(SaveInfo? save)=>save==null?null:Identify(save).CustomMode;
        private SaveIdentityResult Current()=>SelectedMode()??SaveIdentityResult.FromMode("Normal");
        internal SaveIdentityResult? SelectedMode()
        {
            if(needsSelection||IsRemote)return null;
            var save=GameSaveManager.GetNowSave();
            if(save!=null)return Identify(save);
            if(opening!=null)return SaveIdentityResult.FromMode(opening.ModeId);
            var selected=GameEntryUI.selectedSave;
            return selected!=null?Identify(selected):null;
        }
        private static string SaveKey()
        {var save=GameSaveManager.GetNowSave();return current?.needsSelection==true||save==null||string.IsNullOrEmpty(save.Name)||string.IsNullOrEmpty(save.CreatedTime)?"":AtomicFileStore.Key(save.Name+"\n"+save.CreatedTime);}
        private static DataType TypeOf(StartSlot slot)=>slot==StartSlot.Career?DataType.Career:slot==StartSlot.Familiar?DataType.Partner:slot==StartSlot.Deck?DataType.Card:DataType.Relic;
        private static bool Exists(StartSlot slot,string id)
        {
            var tables=Singleton<GameConfigManager>.Instance;var row=tables.AllowedRow(TypeOf(slot),id);
            return row!=null && tables.DataConfigCache.ContainsKey(id) && (slot!=StartSlot.Familiar || row.TryGetValue("Bless",out var bless)&&tables.DataConfigCache.ContainsKey(bless));
        }
        private static void SaveSelected(ModHookContext c)=>Call(h=>
        {
            if(!h.needsSelection||h.IsRemote||c.Arguments.FirstOrDefault() is not SaveInfo save||!ReferenceEquals(save,GameSaveManager.GetNowSave()))return;
            // External launchers also use the host's actual selection, sometimes before they finish populating the save.
            h.World.NewSelection();h.needsSelection=false;
        });
        private static void Creating(ModHookContext c)=>Call(h=>{h.Select(c);h.creatingSlot=c.Arguments.FirstOrDefault() as string;});
        private static void Resuming(ModHookContext c)=>Call(h=>{h.creatingSlot=null;h.Select(c);if(h.opening!=null&&h.seat==null)RestoreCache(h.opening.ModeId);});
        private void Select(ModHookContext context)
        {
            if(IsRemote)return;
            selectingOrdinary=ordinaryMenu!=null&&ReferenceEquals(ordinaryMenu,context.Target)&&context.Arguments.FirstOrDefault() as string=="Normal";
            ordinaryMenu=null;
            World.NewSelection();ReleaseDispatcher();needsSelection=false;collectingForLaunch=false;
            opening=context.Arguments.FirstOrDefault() is string id?World.Lookup(id):null;restored.Clear();freshlyCreated.Clear();
            seat=entering!=null&&entering.Store.Mode==opening?.ModeId?entering:null;
        }
        // The no-argument entry forwards to the bool overload. Reconnect goes directly to it.
        private static void ReturningToMenu(ModHookContext c)=>Call(h=>{if(c.Arguments.FirstOrDefault() is bool&&c.Target is GameApp app&&app.HouseItem!=null&&!app.HouseItem.activeSelf)h.World.LeavingRoom();});
        private static void LeavingLobby(ModHookContext c)=>Call(h=>h.World.LeavingRoom());
        internal void ReleaseSelection(){CancelReady();preparingOrdinaryRole=null;priorBlessings=null;readyOrders.Clear();needsSelection=true;creatingSlot=null;opening=null;nativeOpening=null;collectingForLaunch=false;restored.Clear();freshlyCreated.Clear();ReleaseDispatcher();}
        internal void ReleaseDispatcher()
        {
            ReleaseChapterArt();
            World.CancelCue();
            ResetEventExit();
            UnbindCardCollections();EndCardCracks();confirmedCards.Clear();cacheEvidence.Clear();receivedCardReceipt=null;
            ClearExpedition();
            ReleaseEncounterListeners();
            storyWindows=new System.Runtime.CompilerServices.ConditionalWeakTable<EventUI,StoryBinding>();chapterError=null;
            var map=boundMap;var previous=installed;boundMap=null;installed=null;lifetime=null;installedPlan=null;
            if(map!=null&&previous is ModeManagerProxy proxy&&ReferenceEquals(map.ModeMapManager,proxy))
            {map.ModeMapManager=proxy.Base;Diag.For(World.Log, "mode.native-restored")?.Write(("previous", proxy.Plan.ModeId));}
        }
        internal bool Owns(object candidate)=>ReferenceEquals(current,this)&&lifetime!=null&&World.Owns(lifetime)&&boundMap!=null&&
            ReferenceEquals(boundMap,MapManager.Instance)&&ReferenceEquals(installed,candidate)&&ReferenceEquals(boundMap.ModeMapManager,candidate);
        internal void ScopeOpened()=>EnsureDispatcher(MapManager.Instance);
        private static void InstallMode(ModHookContext c)=>Call(h=>h.Adopt());
        private static void Created(ModHookContext c)=>Call(h=>{h.Adopt();h.opening=null;});
        private void Adopt()
        {
            if(IsRemote||needsSelection)return;
            var save=GameSaveManager.GetNowSave();if(save==null)return;
            var identity=Identify(save);
            if(selectingOrdinary&&identity.Mode=="Normal"&&identity.Certain&&!identity.Custom)
                save.GameVars[WorldIdentity]=WorldSimulation;
            selectingOrdinary=false;
            if(!identity.Certain||!identity.Custom||opening!=null&&opening.ModeId!=identity.Mode)return;
            var p=opening??World.Lookup(identity.Mode);if(p==null)return;
            save.GameVars[AdventureModeService.Marker]=p.ModeId;save.modeType=p.Spec.BaseMode;
            if(NetworkServer.active||!NetworkClient.active)LobbyManager.Instance?.SetLobbyModeType(p.Spec.BaseMode);
        }
        private static bool RouteSave(SaveInfo __instance)
        {
            var owner=current;
            if(owner!=null&&ManagedName(__instance.Name))
            {
                try
                {
                    var slot=owner.RequireSeat(__instance);
                    if(slot.Pending&&__instance.roleTable?.Count==0)return false;
                    NativeAdventureSave.Write(__instance);
                    owner.nextSaveWarning=default;
                }
                catch(Exception e)
                {
                    if(RuntimeClock.Elapsed>=owner.nextSaveWarning)
                    {
                        owner.nextSaveWarning=RuntimeClock.AfterSeconds(8);
                        Diag.For(owner.World.Log,"mode.native-save-deferred")?.Write(("reason",e),("save",__instance.Name));
                        UIManager.Instance?.ShowTip("冒险进度未能保存，请检查存档状态。");
                    }
                }
                return false;
            }
            return CanSaveOriginal(__instance);
        }
        // Shared by room broadcast and settlement. True means the original is usable,
        // independently of whether Harmony should run the game's disk writer.
        private static bool CanSaveOriginal(SaveInfo __instance)
        {
            var owner=current;
            if(NativeWriteReceipt.CanSave(__instance,SaveInfo.Load,out var error))
            {
                if(owner!=null)owner.nextSaveWarning=default;
                return true;
            }
            if(owner!=null&&RuntimeClock.Elapsed>=owner.nextSaveWarning)
            {
                owner.nextSaveWarning=RuntimeClock.AfterSeconds(8);
                Diag.For(owner.World.Log,"mode.native-save-deferred")?.Write(("reason",error),("save",__instance.Name));
                UIManager.Instance?.ShowTip("原冒险记录尚未核实，已暂停保存、同步与结算。请核对原档后重试。");
            }
            return false;
        }
        private static void BeforeSave(ModHookContext c)=>Call(h=>
        {if(c.Target is SaveInfo s && Attr(s) is string id && !h.serializing.ContainsKey(s)){h.serializing.Add(s,s.modeType);s.modeType=id;}});
        private static void AfterSave(ModHookContext c)=>Call(h=>
        {if(c.Target is SaveInfo s&&h.serializing.TryGetValue(s,out var old)){h.serializing.Remove(s);s.modeType=old;}});
        private static void RestoreCache(string mode)
        {
            var found=SavedModes(mode).Where(s=>s.Valid).ToArray();
            if(found.Length==1)ModeChoiceUI.beforeSave[mode]=found[0].Save;else ModeChoiceUI.beforeSave.Remove(mode);
        }
        private static void CacheSavedModes(ModHookContext c)=>Call(h=>
        {
            var plans=RegisteredModes();
            var slots=ScanMenuSlots(AdventureModeService.Bases.Append("Story").Concat(plans.Where(p=>!h.World.Indexed(p)).Select(p=>p.ModeId)),plans,refresh);
            foreach(var plan in plans)if(h.World.Indexed(plan))ModeChoiceUI.beforeSave.Remove(plan.ModeId);
            h.nativeMenuStamps.Clear();
            foreach(var slot in slots)
            {
                var only=slot.Value.Count==1&&slot.Value[0].Valid?slot.Value[0]:null;
                ModeChoiceUI.beforeSave[slot.Key]=only?.Save;
                if(IsMenuNative(slot.Key))h.nativeMenuStamps[slot.Key]=only?.Stamp;
            }
        });
        private static void MapBefore(ModHookContext c)=>Call(h=>
        {
            if(!(c.Target is MapManager map)||!(c.Arguments.FirstOrDefault() is string id))return;
            var approved=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);if(!approved.IsSuccess||approved.Value.Provider=="Game"||approved.Value.ModeId!=id)return;var p=approved.Value;
            var go=GameObject.Find("ModeManager");if(go==null)return;
            IModeManager? parent=p.Spec.BaseMode=="Normal"?go.GetComponent<NormalMapManager>():p.Spec.BaseMode=="Teach"?go.GetComponent<TeachMapManager>():
                p.Spec.BaseMode=="Slot"?go.GetComponent<SlotMachineManager>():go.GetComponent<SublimationManager>();
            if(parent!=null)map.ModeMapManager=parent;
        });
        private static void MapAfter(ModHookContext c)=>Call(h=>h.EnsureDispatcher(c.Target as MapManager));
        internal void EnsureDispatcher(MapManager? map)
        {
            if(map==null||map.ModeMapManager==null)return;
            var life=World.CaptureLifetime();var chosen=World.Plan(World.HostAccess,World.ActiveScope);
            if(life==null||!chosen.IsSuccess||chosen.Value.Provider=="Game"){ReleaseDispatcher();return;}
            var p=chosen.Value;if(installed!=null&&Owns(installed)&&installedPlan?.ModeId==p.ModeId&&
                installedPlan.Revision.Equals(p.Revision)&&lifetime!.Adventure.Equals(life.Adventure))return;
            ReleaseDispatcher();
            var parent=map.ModeMapManager is ModeManagerProxy old?old.Base:map.ModeMapManager;
            if(p.Spec.BaseMode=="Normal")map.ModeMapManager=new ModeManagerProxy(this,p,parent);
            else {map.ModeMapManager=parent;AttachConcrete(parent.GetType());}
            installed=map.ModeMapManager;installedPlan=p;lifetime=life;boundMap=map;
            ResumePeerChapter(map,p);
            Diag.For(World.Log, "mode.dispatched")?.Write(("mode", p.ModeId), ("hostBase", parent.GetType().Name), ("level", parent.Level));
        }
        private static void BeforeStartRole(ModHookContext c)=>Call(h=>
        {
            var mode=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);
            if(mode.IsSuccess&&h.World.OrdinaryMode(mode.Value))h.ObserveOrdinaryMembers(c.Arguments.FirstOrDefault() as IDictionary<string,RoleTable>);
            if(mode.IsSuccess)h.World.ObserveStartMembers(mode.Value,c.Arguments.FirstOrDefault() as IDictionary<string,RoleTable>);
            if(mode.IsSuccess&&mode.Value.Provider!="Game"&&c.Arguments.FirstOrDefault() is IDictionary<string,RoleTable> roles)
                foreach(var member in roles.Where(x=>x.Value!=null&&!h.freshlyCreated.Contains(x.Key)))
                {
                    if(!h.restored.Add(member.Key))continue;
                    var role=member.Value;role.SpecialVarMap["Aura.Core.StartReused"]="1";
                    if(!role.SpecialVarMap.ContainsKey(Signature))role.SpecialVarMap[Signature]=AtomicFileStore.Key(SaveKey()+"\n"+mode.Value.ModeId+"\n"+role.Id);
                    Diag.For(h.World.Log, "mode.role-reused")?.Write(("player", member.Key), ("mode", mode.Value.ModeId));
                    h.Record(role,mode.Value,true);
                }
        });
        internal RoleTable Initialized(RoleTable row)
        {
            if(row==null||string.IsNullOrWhiteSpace(row.Id))return row!;
            freshlyCreated.Add(row.Id);
            var plan=World.Prepare(new OwnerRef(OwnerKind.Player,row.Id),false,true);
            if(plan.IsSuccess){World.MarkNewOpening(row,plan.Value.Plan);Apply(row,plan.Value,false,true);}
            Diag.For(World.Log, "mode.role-initialized")?.Write(("player", row.Id), ("mode", Current().Mode), ("cards", row.cardList.Count));
            return row;
        }
        private static bool IsRestored(NativeModes h,RoleTable role)=>role.IsStarted&&role.SpecialVarMap.ContainsKey(Signature) || h.restored.Contains(role.Id);
        private static void BeforeCareer(ModHookContext c)=>Call(h=>
        {
            var role=RoleTable.Instance;if(role==null)return;
            var selected=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);
            if(selected.IsSuccess&&h.World.OrdinaryMode(selected.Value)){h.BeforeOrdinaryCareer(role);return;}
            if(IsRestored(h,role))return;
            var p=h.World.Prepare(new OwnerRef(OwnerKind.Player,role.Id),false);
            if(!p.IsSuccess)return;
            if(p.Value.Fields.TryGetValue(StartSlot.Career,out var career))GameEntryUI.career=role.Career=new DataConfig(career.Definitions[0],DataType.Career);
            if(p.Value.Fields.TryGetValue(StartSlot.Familiar,out var pet))GameEntryUI.partner=new DataConfig(pet.Definitions[0],DataType.Partner);
        });
        private static bool CanReady(bool __0,GameEntryUI __instance)
        {
            var h=current;if(h==null)return true;
            if(!__0){h.CancelReady();return true;}
            var role=RoleTable.Instance;if(role==null||role.IsStarted||IsRestored(h,role))return true;
            var real=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);if(!real.IsSuccess)return h.ExplainStart(real.Error.Message);
            if(real.Value.Provider=="Game")
            {
                if(!h.World.OrdinaryMode(real.Value)||!h.IsRemote||h.ConfigureReady(role))return true;
                RestoreReadyDisplay(__instance);return false;
            }
            var p=h.World.Prepare(new OwnerRef(OwnerKind.Player,RoleTable.Instance.Id),false);
            return p.IsSuccess||h.ExplainStart(p.Error.Message);
        }
        private bool ExplainStart(string reason)
        {Diag.For(World.Log, "mode.start-rejected")?.Write(("reason", reason));UIManager.Instance?.ShowTip(reason);return false;}
        private static bool CanStart(GameServer __instance)
        {
            var h=current;if(h==null||!NetworkServer.active)return true;
            var mode=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);if(mode.IsSuccess&&mode.Value.Provider=="Game")
            {
                if(!h.World.OrdinaryMode(mode.Value))return true;
                if(!h.World.OrdinaryReady(out var reason))return h.RejectLaunch(reason);
                var owners=__instance.LobbyInfo.AddedPlayers.Where(member=>h.OrdinaryNewMember(member.Id)&&h.World.OwnsOrdinary(mode.Value,member.Id))
                    .Select(member=>new OwnerRef(OwnerKind.Player,member.Id)).ToArray();
                if(owners.Length==0)return true;
                foreach(var owner in owners)if(!h.OrdinaryLaunchApproved(owner.Id))return h.RejectLaunch("原玩家需对最新开局选择重新准备。");
                foreach(var owner in owners)
                    if(!h.World.RevealAtDeparture(owner.Id,out var failure))return h.RejectLaunch(failure);
                var accepted=h.World.AuthorizeStart(owners);
                if(!accepted.IsSuccess)return h.RejectLaunch(accepted.Error.Message);
                h.collectingForLaunch=true;return true;
            }
            var check=mode.IsSuccess?h.World.AuthorizeStart(__instance.LobbyInfo.AddedPlayers.Where(p=>!h.restored.Contains(p.Id)).Select(p=>new OwnerRef(OwnerKind.Player,p.Id))):Result<Unit>.Failure(mode.Error);
            if(check.IsSuccess){h.collectingForLaunch=true;return true;}
            return h.RejectLaunch(check.Error.Message);
        }
        private bool RejectLaunch(string reason)
        {
            World.Loadout.Discard();
            collectingForLaunch=false;
            var entry=OrdinaryWindow();
            if(entry!=null)StartInProgress.SetValue(entry,false);
            World.PublishFinale();World.NotifyOrdinaryView();return ExplainStart(reason);
        }
        private static void ClientCollect(ModHookContext c)=>Call(h=>
        {
            if(!(c.Arguments.FirstOrDefault() is RoleTable row)||row.Id!=RoleTable.Instance?.Id||IsRestored(h,row))return;
            var rule=h.World.Prepare(new OwnerRef(OwnerKind.Player,row.Id),false);
            if(rule.IsSuccess&&rule.Value.Plan.Provider!="Game")h.Apply(row,rule.Value,true,false);
        });
        private static void ServerCollect(ModHookContext c)=>Call(h=>
        {
            if(!h.collectingForLaunch||!NetworkServer.active||!(c.Arguments.FirstOrDefault() is RoleTable row))return;
            var owner=new OwnerRef(OwnerKind.Player,row.Id);var p=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);
            if(!p.IsSuccess||p.Value.Provider=="Game"&&(!h.World.OwnsOrdinary(p.Value,row.Id)||!h.freshlyCreated.Contains(row.Id)))return;
            bool reused=IsRestored(h,row);
            if(!reused)
            {var ready=h.World.Prepare(owner,true);if(!ready.IsSuccess){Diag.For(h.World.Log, "mode.start-rejected")?.Write(("player", row.Id), ("reason", ready.Error.Message));return;}
             h.Apply(row,ready.Value,true,false);row.SpecialVarMap[Signature]=ready.Value.Identity;}
            row.SpecialVarMap["Aura.Core.StartReused"]=reused?"1":"0";
            h.Record(row,p.Value,reused);
        });
        private static void BeforeLocalOpening(ModHookContext c)=>Call(h=>
        {
            var row=RoleTable.Instance;h.nativeOpening=null;
            if(row==null||!row.SpecialVarMap.ContainsKey(Signature))return;
            var plan=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);if(!plan.IsSuccess)return;
            if(h.World.OrdinaryMode(plan.Value))
            {
                if(!row.SpecialVarMap.TryGetValue(OrdinaryDeck,out var deckStamp)&&!row.SpecialVarMap.ContainsKey(OrdinaryRelics)&&!row.SpecialVarMap.ContainsKey(OrdinaryPartner))return;
                if(row.SpecialVarMap[Signature]!=AtomicFileStore.Key(h.World.CurrentSave+"\nNormal\n"+row.Id))return;
                h.nativeOpening=new NativeOpening{Role=row,Personal=true,Deck=deckStamp==row.SpecialVarMap[Signature]?row.cardList.ToArray():null,
                    Relics=row.SpecialVarMap.TryGetValue(OrdinaryRelics,out var relicStamp)&&relicStamp==row.SpecialVarMap[Signature]?row.relicList.ToArray():null};
                return;
            }
            if(plan.Value.Provider=="Game")return;
            var replaced=plan.Value.Spec.StartFields.Where(f=>f.Behavior==ModeBehavior.Replace).Select(f=>f.Slot).ToArray();
            h.nativeOpening=new NativeOpening{Role=row,Deck=replaced.Contains(StartSlot.Deck)?row.cardList.ToArray():null,
                Relics=replaced.Contains(StartSlot.Relics)?row.relicList.ToArray():null};
        });
        private static void AfterLocalOpening(ModHookContext c)=>Call(h=>
        {
            var saved=h.nativeOpening;h.nativeOpening=null;
            if(saved==null){h.ApplyLoadout(RoleTable.Instance);return;}
            if(!ReferenceEquals(saved.Role,RoleTable.Instance))return;
            // NormalGame appends cards for each chosen stat after the authoritative role arrives. Keep every other native effect.
            RestoreCollection(saved.Role.cardList,saved.Deck);
            RestoreCollection(saved.Role.relicList,saved.Relics);
            if(saved.Personal){CompletePersonalGrants(saved.Role);h.ApplyLoadout(saved.Role);}
            Diag.For(h.World.Log, "mode.local-opening-confirmed")?.Write(
                ("player", saved.Role.Id), ("cards", saved.Role.cardList.Count), ("relics", saved.Role.relicList.Count));
        });
        private static void RestoreCollection(ObservableCollection<DataConfig> rows,DataConfig[]? expected)
        {
            if(expected==null)return;
            for(int i=0;i<expected.Length;i++)
            {
                if(i<rows.Count&&ReferenceEquals(rows[i],expected[i]))continue;
                int source=i+1;while(source<rows.Count&&!ReferenceEquals(rows[source],expected[i]))source++;
                if(source<rows.Count)rows.Move(source,i);else rows.Insert(i,expected[i]);
            }
            while(rows.Count>expected.Length)rows.RemoveAt(rows.Count-1);
        }
        private static void AdventureSeen(ModHookContext c)=>Call(h=>
        {
            h.collectingForLaunch=false;
            var row=RoleTable.Instance;if(row==null||!row.SpecialVarMap.ContainsKey(Signature))return;
            var p=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);if(p.IsSuccess&&(p.Value.Provider!="Game"||h.World.OwnsOrdinary(p.Value,row.Id)))h.Record(row,p.Value,row.SpecialVarMap.TryGetValue("Aura.Core.StartReused",out var reused)&&reused=="1");
        });
        private void Record(RoleTable row,ModePlan mode,bool reused)
        {
            string action=row.SpecialVarMap.TryGetValue(Signature,out var recorded)?recorded:AtomicFileStore.Key(SaveKey()+"/"+row.Id);
            World.Actual(new StartResult(mode.ModeId,new OwnerRef(OwnerKind.Player,row.Id),reused,row.Career?.data["Id"]??"",
                row.SpecialVarMap.TryGetValue(Companion,out var p)?p:null,row.cardList.Select(d=>d.data["Id"]),row.relicList.Select(d=>d.data["Id"]),action));
        }
        private void Apply(RoleTable row,PreparedStart p,bool final,bool init)
        {
            if(final&&World.OrdinaryMode(p.Plan))
            {
                if(p.Fields.ContainsKey(StartSlot.Familiar))row.SpecialVarMap[OrdinaryPartner]=p.Identity;
                if(p.Fields.ContainsKey(StartSlot.Deck))row.SpecialVarMap[OrdinaryDeck]=p.Identity;
                if(p.Fields.ContainsKey(StartSlot.Relics))row.SpecialVarMap[OrdinaryRelics]=p.Identity;
                row.SpecialVarMap[Signature]=p.Identity;
            }
            foreach(var kv in p.Fields)
            {
                var slot=kv.Key;var o=kv.Value;var field=p.Plan.Spec.StartFields.First(f=>f.Slot==slot);
                if(slot==StartSlot.Career)
                {if(row.Career?.data["Id"]!=o.Definitions[0])row.Career=new DataConfig(o.Definitions[0],DataType.Career);continue;}
                if(slot==StartSlot.Familiar)
                {
                    string familiar=o.Definitions[0],bless=new DataConfig(familiar,DataType.Partner).data["Bless"];row.SpecialVarMap[Companion]=familiar;
                    if(World.OrdinaryMode(p.Plan))RemoveEarlierPreparationBless(row,bless);
                    if(final && !row.blessingConfigs.Any(b=>b.data["Id"]==bless))
                    {
                        var blessing=new DataConfig(bless,DataType.Bless);
                        if(World.OrdinaryMode(p.Plan))blessing.Vars[PendingGrant]=p.Identity;
                        row.blessingConfigs.Add(blessing);
                    }
                    continue;
                }
                if(final&&World.OrdinaryMode(p.Plan)&&slot==StartSlot.Relics){SetPersonalRelics(row,p.Identity,o.Definitions);continue;}
                var list=slot==StartSlot.Deck?row.cardList:row.relicList;
                string stamp=p.Identity+"/"+slot;var existing=list.Where(d=>d.Vars.TryGetValue(Grant,out var origin)&&origin==stamp).ToArray();
                if(field.Behavior==ModeBehavior.Replace && list.Select(d=>d.data["Id"]).SequenceEqual(o.Definitions))continue;
                if(field.Behavior==ModeBehavior.Modify && existing.Select(d=>d.data["Id"]).SequenceEqual(o.Definitions))continue;
                var incoming=o.Definitions.Select(id=>new DataConfig(id,TypeOf(slot))).ToArray();
                foreach(var d in incoming){d.Vars[Grant]=stamp;if(final&&World.OrdinaryMode(p.Plan))d.Vars[PendingGrant]=p.Identity;}
                var outgoing=field.Behavior==ModeBehavior.Replace?list.ToArray():existing;
                foreach(var d in outgoing)list.Remove(d);foreach(var d in incoming)list.Add(d);
            }
            if(final)MarkStarterCards(row,p);
        }
        private static void Buttons(ModHookContext c)=>Call(h=>{if(c.Target is ModeChoiceUI ui)h.DrawButtons(ui);});
        internal void RefreshModeMenu()
        {var view=UIManager.Instance?.GetUI<ModeChoiceUI>("ModeChoiceUI");if(view!=null&&view.isActiveAndEnabled)DrawButtons(view);}
        private void DrawButtons(ModeChoiceUI ui)
        {
            var plans=World.ListHost();
            if(!plans.IsSuccess){cards.Dispose();return;}
            cards.Sync(ui,plans.Value,mode=>ChooseMode(ui,mode),!IsRemote);
        }
    }
}
