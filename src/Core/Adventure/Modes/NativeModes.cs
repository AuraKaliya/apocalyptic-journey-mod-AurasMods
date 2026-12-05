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
            internal DataConfig[]? Deck,Relics;
        }
        private NativeOpening? nativeOpening;
        private readonly Dictionary<SaveInfo,string> serializing=new Dictionary<SaveInfo,string>();
        private readonly Dictionary<SaveInfo,string> protectedSaves=new Dictionary<SaveInfo,string>();
        private const string Signature="Aura.Core.Start",Companion="Aura.Core.Familiar",Grant="Aura.Core.StartSlot";
        internal NativeModes(AdventureModeService w)=>World=w;
        internal void Attach()
        {
            if(ReferenceEquals(current,this))return;current=this;
            World.CurrentMode=Current;World.SaveIdentity=SaveKey;World.IsDefinition=Exists;
            AttachChapters();
            AttachExpedition();
            AttachBattleRules();
            ModHookRegistry.AddBefore("ModeChoiceUI.CreateNewSave",Creating);
            ModHookRegistry.AddBefore("ModeChoiceUI.StartLobby",InstallMode);
            ModHookRegistry.AddBefore("GameEntryUI.Init",InstallMode);
            ModHookRegistry.AddBefore("GameApp.ReturnToMenu",ReturningToMenu);
            ModHookRegistry.AddBefore("LobbyManager.QuitLobby",LeavingLobby);
            ModHookRegistry.AddAfter("ModeChoiceUI.CreateNewSave",Created);
            ModHookRegistry.AddBefore("ModeChoiceUI.ReturnGame",Resuming);
            ModHookRegistry.AddBefore("ModeChoiceUI.DeleteExistingSavesForMode",ProtectExisting);
            ModHookRegistry.AddAfter("ModeChoiceUI.DeleteExistingSavesForMode",EndProtect);
            ModHookRegistry.AddBefore("ModeChoiceUI.RefreshBeforeSaveCache",ProtectExisting);
            ModHookRegistry.AddAfter("ModeChoiceUI.RefreshBeforeSaveCache",CacheSavedModes);
            ModHookRegistry.AddBefore("SaveInfo.Save",BeforeSave);
            ModHookRegistry.AddAfter("SaveInfo.Save",AfterSave);
            ModHookRegistry.AddBefore("GameServer.StartRole",BeforeStartRole);
            ModHookRegistry.AddAfter("GameEntryUI.SetReady",OrdinaryReadyChanged);
            ModHookRegistry.AddAfter("GameEntryUI.CheckCareer",AfterOrdinaryCareer);
            ModHookRegistry.AddBefore("MapManager.SetMap",MapBefore);
            ModHookRegistry.AddAfter("MapManager.SetMap",MapAfter);
            ModHookRegistry.AddBefore("GameEntryUI.CheckCareer",BeforeCareer);
            patches.Patch(AccessTools.Method(typeof(GameEntryUI),"ChangeReady"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(CanReady)));
            patches.Patch(AccessTools.Method(typeof(GameServer),"StartGame"),prefix:new HarmonyMethod(typeof(NativeModes),nameof(CanStart)));
            ModHookRegistry.AddBefore("PlayerManager.CmdSyncRoleTable",ClientCollect);
            ModHookRegistry.AddBefore("GameServer.ReceiveRoleTable",ServerCollect);
            ModHookRegistry.AddBefore("GameEntryUI.NormalGame",BeforeLocalOpening);
            ModHookRegistry.AddAfter("GameEntryUI.NormalGame",AfterLocalOpening);
            AttachOpeningGates();
            ModHookRegistry.AddAfter("MapManager.MapUIStart",AdventureSeen);
            ModHookRegistry.AddAfter("ModeChoiceUI.DataUpdate",Buttons);
            ModHookRegistry.AddAfter("ModeChoiceUI.Init",Buttons);
            ModHookRegistry.AddAfter("GameEntryUI.Init",LobbyChoices);
            ModHookRegistry.AddAfter("GameEntryUI.UpdateLobby",LobbyChoices);
        }
        internal void Detach(){if(ReferenceEquals(current,this))current=null;ReleaseSelection();patches.UnpatchAll(PatchId);
            foreach(var pair in serializing)pair.Key.modeType=pair.Value;serializing.Clear();foreach(var pair in protectedSaves)pair.Key.modeType=pair.Value;protectedSaves.Clear();}
        private static void Call(Action<NativeModes> f){var n=current;if(n==null)return;try{f(n);}catch(Exception e){n.World.Log("event=mode.native-rejected reason="+e.GetBaseException().Message);}}
        internal static string? Attr(SaveInfo? save)=>save?.GameVars!=null&&save.GameVars.TryGetValue(AdventureModeService.Marker,out var mode)?mode:LegacyMode(save);
        private string Current()
        {
            if(needsSelection||IsRemote)return "Normal";
            var save=GameSaveManager.GetNowSave();if(save!=null)return Attr(save)??save.modeType;
            if(opening!=null)return opening.ModeId;
            return NetworkClient.active&&!NetworkServer.active?"":GameEntryUI.selectedSave?.modeType??"Normal";
        }
        private static string SaveKey()
        {var save=GameSaveManager.GetNowSave();return save==null||string.IsNullOrEmpty(save.Name)||string.IsNullOrEmpty(save.CreatedTime)?"":AtomicFileStore.Key(save.Name+"\n"+save.CreatedTime);}
        private static DataType TypeOf(StartSlot slot)=>slot==StartSlot.Career?DataType.Career:slot==StartSlot.Familiar?DataType.Partner:slot==StartSlot.Deck?DataType.Card:DataType.Relic;
        private static bool Exists(StartSlot slot,string id)
        {
            var tables=Singleton<GameConfigManager>.Instance;var row=tables.GetTable(TypeOf(slot))?.GetOneById(id);
            return row!=null && tables.DataConfigCache.ContainsKey(id) && (slot!=StartSlot.Familiar || row.TryGetValue("Bless",out var bless)&&tables.DataConfigCache.ContainsKey(bless));
        }
        private static void Creating(ModHookContext c)=>Call(h=>h.Select(c));
        private static void Resuming(ModHookContext c)=>Call(h=>{h.Select(c);if(h.opening!=null)RestoreCache(h.opening.ModeId);});
        private void Select(ModHookContext context)
        {
            if(IsRemote)return;
            World.NewSelection();ReleaseDispatcher();needsSelection=false;collectingForLaunch=false;
            opening=context.Arguments.FirstOrDefault() is string id?World.Lookup(id):null;restored.Clear();freshlyCreated.Clear();
        }
        private static void ReturningToMenu(ModHookContext c)=>Call(h=>{if(c.Target is GameApp app&&app.HouseItem!=null&&!app.HouseItem.activeSelf)h.World.LeavingRoom();});
        private static void LeavingLobby(ModHookContext c)=>Call(h=>h.World.LeavingRoom());
        internal void ReleaseSelection(){preparingOrdinaryRole=null;priorBlessings=null;readyOrders.Clear();needsSelection=true;opening=null;nativeOpening=null;collectingForLaunch=false;restored.Clear();freshlyCreated.Clear();ReleaseDispatcher();}
        internal void ReleaseDispatcher()
        {
            UnbindCardCollections();EndCardCracks();confirmedCards.Clear();cacheEvidence.Clear();receivedCardReceipt=null;
            ClearExpedition();
            ReleaseEncounterListeners();
            storyWindows=new System.Runtime.CompilerServices.ConditionalWeakTable<EventUI,StoryBinding>();chapterError=null;
            var map=boundMap;var previous=installed;boundMap=null;installed=null;lifetime=null;installedPlan=null;
            if(map!=null&&previous is ModeManagerProxy proxy&&ReferenceEquals(map.ModeMapManager,proxy))
            {map.ModeMapManager=proxy.Base;World.Log("event=mode.native-restored previous="+proxy.Plan.ModeId);}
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
            var p=opening??World.Lookup(Attr(save)??save.modeType);if(p==null)return;
            save.GameVars[AdventureModeService.Marker]=p.ModeId;save.modeType=p.Spec.BaseMode;
            if(NetworkServer.active||!NetworkClient.active)LobbyManager.Instance?.SetLobbyModeType(p.Spec.BaseMode);
        }
        private static void BeforeSave(ModHookContext c)=>Call(h=>
        {if(c.Target is SaveInfo s && Attr(s) is string id && !h.serializing.ContainsKey(s)){h.serializing.Add(s,s.modeType);s.modeType=id;}});
        private static void AfterSave(ModHookContext c)=>Call(h=>
        {if(c.Target is SaveInfo s&&h.serializing.TryGetValue(s,out var old)){h.serializing.Remove(s);s.modeType=old;}});
        private static void ProtectExisting(ModHookContext c)=>Call(h=>
        {foreach(var s in Singleton<GameRuntimeData>.Instance.Saves)if(s!=null&&Attr(s) is string id&&s.modeType!=id){h.protectedSaves[s]=s.modeType;s.modeType=id;}});
        private static void EndProtect(ModHookContext c)=>Call(h=>{foreach(var p in h.protectedSaves)p.Key.modeType=p.Value;h.protectedSaves.Clear();});
        private static void RestoreCache(string mode)
        {
            var found=Singleton<GameRuntimeData>.Instance.Saves.FirstOrDefault(s=>s!=null&&(Attr(s)==mode||s.modeType==mode)&&ModeChoiceUI.CheckSave(s));
            if(found!=null)ModeChoiceUI.beforeSave[mode]=found;else ModeChoiceUI.beforeSave.Remove(mode);
        }
        private static void CacheSavedModes(ModHookContext c)
        {
            EndProtect(c);Call(h=>{var plans=h.World.ListHost();if(plans.IsSuccess)foreach(var p in plans.Value)RestoreCache(p.ModeId);});
        }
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
            World.Log("event=mode.dispatched mode="+p.ModeId+" hostBase="+parent.GetType().Name+" level="+parent.Level);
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
                    h.World.Log("event=mode.role-reused player="+member.Key+" mode="+mode.Value.ModeId);
                    h.Record(role,mode.Value,true);
                }
        });
        internal RoleTable Initialized(RoleTable row)
        {
            if(row==null||string.IsNullOrWhiteSpace(row.Id))return row!;
            freshlyCreated.Add(row.Id);
            var plan=World.Prepare(new OwnerRef(OwnerKind.Player,row.Id),false,true);
            if(plan.IsSuccess){World.MarkNewOpening(row,plan.Value.Plan);Apply(row,plan.Value,false,true);}
            World.Log("event=mode.role-initialized player="+row.Id+" mode="+Current()+" cards="+row.cardList.Count);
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
        private static bool CanReady(bool __0)
        {
            var h=current;if(h==null||!__0||RoleTable.Instance==null||IsRestored(h,RoleTable.Instance))return true;
            var real=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);if(!real.IsSuccess)return h.ExplainStart(real.Error.Message);if(real.Value.Provider=="Game")return !h.World.OrdinaryMode(real.Value)||h.World.OrdinaryReady(out var reason)||h.ExplainStart(reason);
            var p=h.World.Prepare(new OwnerRef(OwnerKind.Player,RoleTable.Instance.Id),false);
            return p.IsSuccess||h.ExplainStart(p.Error.Message);
        }
        private bool ExplainStart(string reason)
        {World.Log("event=mode.start-rejected reason="+reason);UIManager.Instance?.ShowTip(reason);return false;}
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
            {var ready=h.World.Prepare(owner,true);if(!ready.IsSuccess){h.World.Log("event=mode.start-rejected player="+row.Id+" reason="+ready.Error.Message);return;}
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
                h.nativeOpening=new NativeOpening{Role=row,Deck=deckStamp==row.SpecialVarMap[Signature]?row.cardList.ToArray():null,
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
            var saved=h.nativeOpening;h.nativeOpening=null;if(saved==null||!ReferenceEquals(saved.Role,RoleTable.Instance))return;
            // NormalGame appends cards for each chosen stat after the authoritative role arrives. Keep every other native effect.
            RestoreCollection(saved.Role.cardList,saved.Deck);
            RestoreCollection(saved.Role.relicList,saved.Relics);
            h.World.Log("event=mode.local-opening-confirmed player="+saved.Role.Id+" cards="+saved.Role.cardList.Count+" relics="+saved.Role.relicList.Count);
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
                    if(final && !row.blessingConfigs.Any(b=>b.data["Id"]==bless))row.blessingConfigs.Add(new DataConfig(bless,DataType.Bless));continue;
                }
                var list=slot==StartSlot.Deck?row.cardList:row.relicList;
                string stamp=p.Identity+"/"+slot;var existing=list.Where(d=>d.Vars.TryGetValue(Grant,out var origin)&&origin==stamp).ToArray();
                if(field.Behavior==ModeBehavior.Replace && list.Select(d=>d.data["Id"]).SequenceEqual(o.Definitions))continue;
                if(field.Behavior==ModeBehavior.Modify && existing.Select(d=>d.data["Id"]).SequenceEqual(o.Definitions))continue;
                var incoming=o.Definitions.Select(id=>new DataConfig(id,TypeOf(slot))).ToArray();
                foreach(var d in incoming)d.Vars[Grant]=stamp;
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
            var parent=ui.transform.Find("ModeList");if(parent==null)return;var plans=World.ListHost();if(!plans.IsSuccess)return;
            var active=new HashSet<string>(plans.Value.Select(p=>p.ModeId),StringComparer.Ordinal);
            foreach(Transform child in parent)
            {
                if(!child.name.StartsWith("AuraMode.",StringComparison.Ordinal)||active.Contains(child.name))continue;
                var retired=child.GetComponent<Button>();if(retired!=null){retired.interactable=false;retired.onClick.RemoveAllListeners();}
                child.gameObject.SetActive(false);
            }
            foreach(var p in plans.Value)
            {
                var found=parent.Find(p.ModeId);var button=found!=null?found.GetComponent<Button>():MakeButton(parent,p.ModeId);
                button.gameObject.SetActive(true);button.interactable=true;((RectTransform)button.transform).sizeDelta=new Vector2(240,70);
                var label=button.GetComponentInChildren<TextMeshProUGUI>();label.text=p.Spec.Title;label.fontSize=23;
                button.onClick.RemoveAllListeners();string mode=p.ModeId;
                button.onClick.AddListener(()=>{if(World.Lookup(mode)==null){DrawButtons(ui);return;}RestoreCache(mode);
                    if(ModeChoiceUI.beforeSave.ContainsKey(mode))ui.ReturnGame(mode);else ui.CreateNewSave(mode);});
            }
        }
    }
}
