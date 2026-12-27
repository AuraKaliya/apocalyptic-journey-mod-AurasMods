using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using HarmonyLib;

namespace Aura.Core.Companions
{
    internal sealed partial class NativeCompanions:ICompanionHost,IDisposable
    {
        private const string PatchId="Aura.Core.Companions.Projection";
        private static Action<string,string,string>? observe;
        private readonly Harmony hooks=new Harmony(PatchId);
        private static NativeCompanions? active;
        private readonly CompanionProjectionService world;
        internal NativeCompanions(CompanionProjectionService service,Action<string,string,string> owner)
        {
            world=service;observe=owner;active=this;
            AttachEquipmentBattle();
            AttachControlMarkers();
            AttachRoleActions();
            AttachIntentPlanner();
            CommonCardItem.UseChecker.Add(AllowCarry);
            Hook(typeof(Partner),nameof(Partner.Init),post:nameof(CarryBodyBorn),args:new[]{typeof(DataConfig),typeof(float),typeof(int)});
            Hook(typeof(Fight_Win),"Init",nameof(GrowthOutcome));
            Hook(typeof(Fight_Escape),"Init",nameof(GrowthOutcome));
            Hook(typeof(Fight_Loss),"Init",nameof(GrowthOutcome));
            Hook(typeof(EnemyManager),"AddEnemy",post:nameof(GrowthEnemyAdded),args:new[]{typeof(string)});
            Hook(typeof(PatternManager),"RegisterPartnerOwner",nameof(BeforeOwner),nameof(OwnerRegistered));
            Hook(typeof(PatternManager),"GetFriendlyUnitCount",post:nameof(FormationCount));
            Hook(typeof(PatternManager),"SetFriendlyPosition",nameof(FormationIndex));
            Hook(typeof(PatternManager),"AddPartner",nameof(OpeningPartner),final:nameof(PartnerFinished),args:new[]{typeof(string),typeof(string),typeof(bool),typeof(bool)});
            Hook(typeof(StatusManager),"Init",nameof(InitializingStatus),args:new[]{typeof(FightObject)});
            Hook(typeof(Partner),"AddCardList",nameof(InitialCards));
            Hook(typeof(OtherObj),"get_AnimationLocation",nameof(AnimationLocation));
            Hook(typeof(ObjectAction),"ActionExecute",nameof(BeginSlot),final:nameof(EndSlot));
            Hook(typeof(ObjectCard),"UseCard",nameof(BeginCard),final:nameof(EndCard));
            Hook(typeof(ObjectCard),"SetStatus",post:nameof(CardTargeted));
            Hook(typeof(ScriptExecutor),"SetStatus",nameof(RelativeSelector),args:new[]{typeof(string)});
            Hook(typeof(Witch.UI.Window.FightUI),"CallActionAnimation",nameof(RenderAction));
            Hook(typeof(OtherObj),"ResetActionObj",post:nameof(IntentSlotsReset));
            Hook(typeof(OtherObj),"SetAction",nameof(SelectingIntent),nameof(IntentSelected));
            Hook(typeof(OtherObj),"ApplyActionIntent",post:nameof(IntentReceived));
            Hook(typeof(PatternManager),"RemovePartner",nameof(BeforeRemove),nameof(AfterRemove));
            Hook(typeof(StatusManager),"EnemyDead",nameof(BeforeDeath),final:nameof(AfterDeath));
        }
        private void Hook(Type type,string target,string? pre=null,string? post=null,string? final=null,Type[]? args=null)
        {
            HarmonyMethod? H(string? name)=>name==null?null:new HarmonyMethod(typeof(NativeCompanions),name);
            var method=AccessTools.Method(type,target,args)??throw new MissingMethodException(type.FullName,target);
            hooks.Patch(method,H(pre),H(post),finalizer:H(final));
        }
        private static readonly FieldInfo OriginalGrowthUnit=AccessTools.Field(typeof(FightManager),"fightUnit");
        private static void GrowthEnemyAdded()
        {
            try{active?.world.GrowthEnemyAdded();}
            catch(Exception error){active?.world.GrowthIssue(error);}
        }
        private static void GrowthOutcome(FightUnit __instance)
        {
            try
            {
                if(active==null||FightManager.Instance is not FightManager fight||fight.IsFake||Witch.UI.Window.FightUI.IsReset||
                    !ReferenceEquals(OriginalGrowthUnit.GetValue(fight),__instance))return;
                string? kind=__instance switch{Fight_Win when fight.fightType==FightType.Win=>"Win",Fight_Escape when fight.fightType==FightType.Escape=>"Escape",
                    Fight_Loss when fight.fightType==FightType.Loss=>"Loss",_=>null};
                if(kind=="Win")try{active.world.ObserveOriginalWin();}catch(Exception sample){active.world.GrowthIssue(sample);}
                if(kind!=null)active.world.EndGrowthEncounter(kind);
            }
            catch(Exception error){active?.world.GrowthIssue(error);}
        }
        private static void OwnerRegistered(Partner __0,string __1)
        {
            if(__0?.Status!=null&&__0.dataConfig?.data!=null&&__0.dataConfig.data.TryGetValue("Id",out string def))
            {
                active?.world.AttachOnRegistration(__0,__1);
                observe?.Invoke(__0.Status.InstanceId,def,__1);
            }
        }
        private bool AllowCarry(CommonCardItem item)
        {
            var reason=world.GateCarryCard(item);if(reason==null)return true;
            Witch.UI.UIManager.Instance?.ShowTip(reason);return false;
        }
        private static void CarryBodyBorn(Partner __instance)
        {
            if(active==null)return;
            try{active.world.ApplyEquipmentOpening(__instance);}catch(Exception e){active.world.GearIssue("原精灵入场",e);}
            active.world.ObserveCarryBirth(__instance);
        }
        internal static bool CarryCardAllowed(CommonCardItem item)=>active==null||active.world.GateCarryCard(item)==null;
        public void Dispose(){CommonCardItem.UseChecker.Remove(AllowCarry);if(ReferenceEquals(active,this)){active=null;observe=null;}hooks.UnpatchAll(PatchId);EndBattle();}
        internal void EndBattle(){ClearAttachments();skins.Clear();captureDecks.Clear();foreach(var icon in intentImages.ToArray())icon.Release();}
        public IReadOnlyDictionary<string,string> Active()
        {
            var ids=new Dictionary<string,string>(StringComparer.Ordinal);
            var manager=FightManager.Instance?.patternManager;if(manager==null)return ids;
            foreach(var partner in manager.PatternList)
                if(partner!=null&&partner.Status!=null&&partner.dataConfig?.data!=null&&partner.dataConfig.data.TryGetValue("Id",out string id))
                    ids[partner.Status.InstanceId]=id;
            return ids;
        }
        public Result<Unit> CanAdd(OwnerRef player,string definition)=>CheckPartner(player,definition,false);
        internal Result<Unit> CanAttach(OwnerRef player,string definition)=>CheckPartner(player,definition,true);
        private Result<Unit> CheckPartner(OwnerRef player,string definition,bool attached)
        {
            var battle=FightManager.Instance;
            if(battle?.patternManager==null||!battle.isServer)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Only the native battle host can add a partner.");
            if(battle.TempRoleList==null||!battle.TempRoleList.ContainsKey(player.Id))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Owner is not an active player.");
            if(Singleton<GameConfigManager>.Instance.GetOne(DataType.FightParent,definition)==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Unknown native FightParent definition.");
            if(!attached)return battle.patternManager.CanAddPartner()?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"All native friendly slots are occupied.");
            if(!Mirror.NetworkServer.active||!battle.statuses.TryGetValue(player.Id,out var owner)||owner==null||
                owner.fatherObject is not (FightPlayer or OtherPlayer)||owner.state==IStatusManager.State.Dead)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"随行伙伴的原玩家已离场。");
            if(battle.patternManager.PatternList.Any(p=>p!=null&&attachments.TryGetValue(p,out var view)&&view.OwnerId==player.Id))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"本人已有随行伙伴出战。");
            return Result<Unit>.Success(Unit.Value);
        }
        public string Add(OwnerRef player,string definition)=>FightManager.Instance.patternManager.AddPartnerOnServer(definition,player.Id);
        private static readonly MethodInfo AddAtRoleSeat=AccessTools.Method(typeof(PatternManager),"AddPartner",new[]{typeof(string),typeof(string),typeof(bool),typeof(bool)});
        internal string AddOutsideFormation(OwnerRef player,string definition)=>(string)AddAtRoleSeat.Invoke(FightManager.Instance.patternManager,new object[]{definition,player.Id,true,false});
        internal string NextId()=>"p"+((int)AccessTools.Field(typeof(PatternManager),"indexCount").GetValue(FightManager.Instance.patternManager)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        internal bool TryUnit(string id,out OtherObj unit)
        {
            unit=null!;var fight=FightManager.Instance;
            if(fight==null||!fight.statuses.TryGetValue(id,out var status)||status==null||status.fatherObject is not OtherObj obj||obj==null)return false;
            unit=obj;return true;
        }
        internal Result<Unit> CheckSpawn(string nativeId,string? capturedSpecies,int extraActions)
        {
            var game=Singleton<GameConfigManager>.Instance;
            var data=game.GetOne(DataType.FightParent,nativeId);
            if(data==null||!int.TryParse(data.GetValueOrDefault("ActionCount"),out int count)||count+extraActions>4)
                return Result<Unit>.Failure(CoreErrorCode.UnsupportedBoundary,"The native partner UI supports at most four action slots.");
            if(capturedSpecies==null)return Result<Unit>.Success(Unit.Value);
            var species=game.GetOne(DataType.Enemy,capturedSpecies);
            if(species==null||!species.TryGetValue("CardList",out string list)||Cards(list).Any(id=>game.GetOne(DataType.EnemyCard,id)==null))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The captured species or its native action definitions are unavailable.");
            return Result<Unit>.Success(Unit.Value);
        }
        private readonly Dictionary<OtherObj,string> skins=new Dictionary<OtherObj,string>();
        private readonly Dictionary<OtherObj,string[]> captureDecks=new Dictionary<OtherObj,string[]>();
        private static string[] Cards(string csv)=>csv.Split(',').Select(s=>s.Trim()).Where(s=>s.Length!=0).ToArray();
        [ThreadStatic] private static Entry? entry;
        private sealed class Entry
        {
            internal string Owner="",Definition="",Id="";
            internal Entry? Previous;internal bool Inserted;internal List<string>? Map;internal Partner? Unit;
        }
        private static void OpeningPartner(string __0,string __1,out Entry __state)
        {__state=new Entry{Definition=__0,Owner=__1,Previous=entry};entry=__state;}
        private static Exception? PartnerFinished(Entry __state,Exception? __exception)
        {
            if(__state.Inserted)__state.Map?.Remove(__state.Id);
            if(__state.Unit!=null&&__exception!=null){active?.skins.Remove(__state.Unit);active?.captureDecks.Remove(__state.Unit);}
            entry=__state.Previous;return __exception;
        }
        private static void InitializingStatus(FightObject __0)
        {
            if(__0 is not Partner p||entry==null||entry.Unit!=null||p.Id!=entry.Definition||active==null)return;
            entry.Unit=p;entry.Id=p.InstanceId;
            active.world.InitialAttributes(p,entry.Owner);
        }
        internal void Prepare(Partner p,string? species,CompanionAttributes add,bool absolute=false)
        {
            p.MaxHp=absolute?add.Health:checked(p.MaxHp+add.Health);p.CurHp=p.MaxHp;
            p.Attack=absolute?add.Attack:checked(p.Attack+add.Attack);p.Defend=absolute?add.Defense:checked(p.Defend+add.Defense);
            p.ActionCount=p.MaxActionCount=checked(p.MaxActionCount+add.Actions);
            if(species==null)return;
            PrepareSpecies(p,species);
        }
        private void PrepareSpecies(Partner p,string species)
        {
            var row=Singleton<GameConfigManager>.Instance.GetOne(DataType.Enemy,species)??throw new InvalidOperationException("Missing captured form: "+species);
            skins[p]=row.TryGetValue("Animation",out string animation)&&animation.Length>0?animation:"AnimationLib/无形象敌人";
            captureDecks[p]=Cards(row["CardList"]);
            ApplyPartnerName(p,row);
        }
        internal void RoleAppearance(Partner p,string career,string animation)
        {
            if(animation.Length!=0)skins[p]=animation;
            var role=GameConfigManager.Instance?.AllowedRow(DataType.Career,career);
            if(role!=null)ApplyPartnerName(p,role,captured:false);
        }
        internal static void BindPartnerName(Partner partner,IDictionary<string,string> source,bool captured=true)
        {
            // OtherObj.Init caches the original dictionary before StatusManager.Init.
            // The game reads OtherObj.data for Name and dataConfig.data for scripts.
            var labels=CompanionNames.Labels(source,captured);
            if(labels.Count==0)return;
            var row=new Dictionary<string,string>(partner.dataConfig.data,StringComparer.Ordinal);
            foreach(string key in row.Keys.Where(CompanionNames.IsName).ToArray())row.Remove(key);
            foreach(var label in labels)row[label.Key]=label.Value;
            partner.dataConfig.data=row;
            partner.data=partner.dataConfig.data;
        }
        private static void ApplyPartnerName(Partner partner,IDictionary<string,string> source,bool captured=true)
        {
            BindPartnerName(partner,source,captured);
            // A client can receive the projection after the native bar has already
            // rendered. Keep its existing language listeners and refresh both states.
            if(partner.Status is not StatusManager body)return;
            if(body.statusBarUI!=null)
            {
                string name=Witch.UI.Window.StatusBarUI.GetDisplayName(body);
                foreach(string path in new[]{"Name/Selected/Name","Name/UnSelected/Name"})
                    if(body.statusBarUI.transform.Find(path)?.GetComponent<TMPro.TMP_Text>() is {} label)label.text=name;
            }
            if(body.GetComponent<Witch.UI.KeywordDisplay>() is {} tip)
            {
                body.UpdateDisplay();
                Presentation.NativeTooltip.RefreshOpen(tip);
            }
        }
        private static bool InitialCards(Partner __instance)
        {
            if(active==null||entry==null||!ReferenceEquals(entry.Unit,__instance))return true;
            var map=Singleton<TempDataManager>.Instance.RoleStatusMap;
            if(!string.IsNullOrEmpty(entry.Owner)&&map!=null)
            {
                if(!map.TryGetValue(entry.Owner,out var units)){units=new List<string>();map.Add(entry.Owner,units);}
                if(!units.Contains(entry.Id)){units.Add(entry.Id);entry.Map=units;entry.Inserted=true;}
            }
            active.world.BeforePartnerScripts(__instance,entry.Owner);
            if(active.world.InstallIntentDeck(__instance))return false;
            if(!active.captureDecks.TryGetValue(__instance,out var deck))return true;
            foreach(string id in deck)AddCard(__instance.FightAction,__instance,id,DataType.EnemyCard);return false;
        }
        private static void BeforeOwner(Partner __0,string __1)
        {
            if(entry!=null&&entry.Inserted&&entry.Owner==__1&&ReferenceEquals(entry.Unit,__0))
            {entry.Map!.Remove(entry.Id);entry.Inserted=false;}
        }
        private static bool AnimationLocation(OtherObj __instance,ref string __result)
        {if(active!=null&&active.skins.TryGetValue(__instance,out var skin)){__result=skin;return false;}return true;}
        private static void AddCard(ObjectAction actions,OtherObj obj,string id,DataType type)
        {var card=new ObjectCard{status=(StatusManager)obj.Status};card.Init(new DataConfig(id,type));actions.AddCard(card);}
        private static void BeginSlot(OtherObj ___fatherObj,ObjectAction __instance,out CompanionProjectionService.ActionSlot? __state)
        {__state=active?.world.BeginActionSlot(___fatherObj,__instance.TryGetCard());}
        private static Exception? EndSlot(CompanionProjectionService.ActionSlot? __state,Exception? __exception)
        {if(__state!=null)active?.world.EndActionSlot(__state,__exception==null);return __exception;}
        private static bool BeginCard(ObjectCard __instance,ref StatusManager __0,out CompanionProjectionService.ActionCall? __state)
        {__state=active?.world.BeginCardAction(__instance,ref __0);return __state==null||!__state.Fact.Skipped;}
        private static Exception? EndCard(CompanionProjectionService.ActionCall? __state,Exception? __exception)
        {if(__state!=null)active?.world.EndCardAction(__state);return __exception;}
        private static void CardTargeted(ObjectCard __instance)=>active?.world.RestoreActionTarget(__instance);
        private static void IntentSelected(OtherObj __instance)=>active?.world.ReviewIntent(__instance,freshNative:true);
        private static void SelectingIntent(OtherObj __instance)=>active?.world.BeforeNativeSelection(__instance);
        private static void IntentReceived(OtherObj __instance,bool __result)
        {if(__result)active?.world.ReviewIntent(__instance);}
        private static bool RelativeSelector(ScriptExecutor __instance,string __0,ref List<IStatusManager> __result)
        {
            if(CompanionProjectionService.RoleSelect(__instance,__0,out var original)){__result=original;return false;}
            if(active==null||!active.world.SelectDuringAction(__instance,__0,out var targets))return true;
            __result=targets;return false;
        }
        internal static bool IsRoleWriter(IStatusManager target)=>target is StatusManager original&&
            ActualBuffBar.GetValue(original) is Witch.UI.Window.BuffBarUI bar&&bar!=null&&ReferenceEquals(bar.status,original)&&!bar.isDisplay;
        private static bool RenderAction(IScriptExecutor __0)=>CompanionProjectionService.RenderAction(__0);
        private static readonly FieldInfo NativeDeck=AccessTools.Field(typeof(ObjectAction),"allCards");
        internal static List<ObjectCard> Deck(ObjectAction action)=>(List<ObjectCard>)NativeDeck.GetValue(action);
        internal static void RefreshArrows(OtherObj model)
        {
            if(model.Status is not StatusManager status||status.actionObj==null)return;
            for(int i=0;i<model.ActionCards.Count&&i<status.actionObj.Length;i++)
            {
                var icon=status.actionObj[i];if(icon==null)continue;
                var line=icon.transform.Find("LineUI")?.GetComponent<FightLine>();if(line==null)continue;
                var first=model.ActionCards[i]?.dataConfig?.scriptExecutor?.Object?.FirstOrDefault() as StatusManager;
                if(first==null||first.selfUI==null||ReferenceEquals(first,status)){line.show=false;continue;}
                line.SetStartPos(UnityEngine.Vector3.zero);line.Combine(first.selfUI.transform);line.curvature=.3f+i*.1f;line.show=true;
            }
        }
        [ThreadStatic] private static StatusManager? death;
        private static void BeforeDeath(StatusManager __instance,out StatusManager? __state){__state=death;death=__instance;}
        private static Exception? AfterDeath(StatusManager? __state,Exception? __exception){death=__state;return __exception;}
        [ThreadStatic] private static CompanionExit? intentional;
        private static void BeforeRemove(PatternManager __instance,Partner __0,out bool __state)=>__state=__0!=null&&__instance.PatternList.Contains(__0);
        private static void AfterRemove(PatternManager __instance,Partner __0,bool __state)
        {
            if(!__state||__instance.PatternList.Contains(__0)||active==null)return;
            active.Detach(__0);
            if(!intentional.HasValue)active.world.NativeRetired(__0,ReferenceEquals(death,__0.Status)?CompanionExit.Defeated:CompanionExit.NativeRemoval);
            active.captureDecks.Remove(__0);active.skins.Remove(__0);
        }
        internal void Withdraw(OtherObj obj,CompanionExit reason)
        {
            if(obj is not Partner p||!FightManager.Instance.patternManager.PatternList.Contains(p))throw new InvalidOperationException("Only an existing native partner may withdraw.");
            var fight=FightManager.Instance;var id=p.InstanceId;var status=(StatusManager)p.Status;var view=Witch.UI.UIManager.Instance.GetUI<Witch.UI.Window.FightUI>("FightUI");
            if(view==null||!fight.statuses.TryGetValue(id,out var original)||!ReferenceEquals(original,status))throw new InvalidOperationException("The native partner or battle UI has changed.");
            var previous=intentional;intentional=reason;
            try{fight.patternManager.RemovePartner(p);}finally{intentional=previous;}
            fight.statuses.Remove(id);if(fight.isServer)fight.statusData.Remove(id);
            fight.ActionQueue.RemoveAll(x=>ReferenceEquals(x,p));view.StatusList.RemoveAll(x=>ReferenceEquals(x,status));
            var owners=TempDataManager.Instance?.RoleStatusMap;if(owners!=null)foreach(var items in owners.Values)items?.RemoveAll(x=>x==id);
            EventCenter.Instance.Clear(status);p.StopAllCoroutines();p.enabled=false;p.gameObject.SetActive(false);UnityEngine.Object.Destroy(p.gameObject);
        }
        internal sealed class FormPlan
        {
            public string Version="",Appearance="";
            public int Maximum;
            public string[] Cards=Array.Empty<string>();
            public ObjectActionIntentData Queue=new ObjectActionIntentData();
            internal static Result<FormPlan> Capture(OtherObj donor,BorrowedTraits traits)
            {
                var plan=new FormPlan{Version=Guid.NewGuid().ToString("N"),Maximum=Math.Min(4,donor.MaxActionCount)};
                if((traits&BorrowedTraits.Appearance)!=0)plan.Appearance=donor.AnimationLocation;
                if((traits&BorrowedTraits.Actions)==0)return Result<FormPlan>.Success(plan);
                plan.Cards=Deck(donor.FightAction).Select(c=>c.dataConfig.data["Id"]).ToArray();
                var config=Singleton<GameConfigManager>.Instance;
                foreach(string id in plan.Cards)
                {
                    var type=config.GetTypeById(id);
                    if(type!=DataType.EnemyCard&&type!=DataType.PartnerCard)
                        return Result<FormPlan>.Failure(CoreErrorCode.UnsupportedBoundary,"Unsupported action in the donor's native deck: "+id);
                }
                var queue=donor.FightAction.CaptureIntent();int limit=Math.Min(plan.Maximum,queue.CardIds.Length);
                plan.Queue=new ObjectActionIntentData{CardIds=queue.CardIds.Take(limit).ToArray(),CardIndexes=queue.CardIndexes.Take(limit).ToArray(),
                    TargetIds=queue.TargetIds.Take(limit).ToArray(),ObjectIds=queue.ObjectIds.Take(limit).Select(ids=>ids.ToList()).ToList(),Cooldowns=queue.Cooldowns.ToArray()};
                return Result<FormPlan>.Success(plan);
            }
        }
        internal sealed class Form
        {
            private readonly NativeCompanions bridge;private readonly OtherObj unit;
            private readonly ObjectAction original;private readonly int maximum,current;private readonly string? oldSkin;
            private readonly List<ObjectCard> originalDisplay;private readonly BorrowedTraits traits;private bool restored;
            internal Form(NativeCompanions bridge,OtherObj unit,FormPlan template,BorrowedTraits traits)
            {
                this.bridge=bridge;this.unit=unit;this.traits=traits;original=unit.FightAction;maximum=unit.MaxActionCount;current=unit.ActionCount;
                originalDisplay=unit.ActionCards.ToList();bridge.skins.TryGetValue(unit,out oldSkin);
                try
                {
                    if((traits&BorrowedTraits.Appearance)!=0){bridge.skins[unit]=template.Appearance;((StatusManager)unit.Status).ResetAnimator();}
                    if((traits&BorrowedTraits.Actions)==0)return;
                    var borrowed=new ObjectAction(unit);
                    foreach(var id in template.Cards)
                    {
                        var type=Singleton<GameConfigManager>.Instance.GetTypeById(id);
                        if(type!=DataType.EnemyCard&&type!=DataType.PartnerCard)throw new InvalidOperationException("Unsupported native donor action: "+id);
                        AddCard(borrowed,unit,id,type);
                    }
                    unit.FightAction=borrowed;unit.MaxActionCount=template.Maximum;
                    var planned=template.Queue;unit.ActionCount=Math.Min(unit.MaxActionCount,Math.Max(1,planned.CardIds.Length));
                    if(planned.CardIds.Length>0)ApplyQueue(unit,planned);else unit.SetAction();
                }
                catch{Restore();throw;}
            }
            private static void ApplyQueue(OtherObj obj,ObjectActionIntentData intent)
            {
                obj.ResetActionObj();obj.ActionCards=obj.FightAction.ApplyIntent(intent);obj.ActionCount=obj.ActionCards.Count;
                obj.UpdataActionShow();obj.FightAction.ApplyIntentTargets(intent,FightManager.Instance.statuses);
                AccessTools.Method(typeof(OtherObj),"SetActionObj").Invoke(obj,Array.Empty<object>());
            }
            // One borrowed action occupies one of the recipient's original slots. Restoring the old
            // queue snapshot would replay an action that was already replaced.
            internal void ConsumeSlot()
            {if(!restored&&(traits&BorrowedTraits.Actions)!=0&&original.TryGetCard()!=null)original.DesActionCard(0);}
            internal void Restore(bool refresh=true)
            {
                if(restored)return;restored=true;if(unit==null||unit.Status==null)return;
                if((traits&BorrowedTraits.Appearance)!=0)
                {if(oldSkin!=null)bridge.skins[unit]=oldSkin;else bridge.skins.Remove(unit);if(refresh&&unit.gameObject.activeInHierarchy)((StatusManager)unit.Status).ResetAnimator();}
                if((traits&BorrowedTraits.Actions)!=0)
                {
                    unit.FightAction=original;unit.MaxActionCount=maximum;unit.ActionCount=current;unit.ActionCards=originalDisplay;
                    if(refresh&&FightManager.Instance!=null&&unit.gameObject.activeInHierarchy)DrawExistingIntent(unit);
                }
            }
            // The host's UpdataActionShow executes InitScript. Restoring an existing plan must only redraw it.
            private void DrawExistingIntent(OtherObj actor)
            {
                actor.ResetActionObj();var status=(StatusManager)actor.Status;
                for(int i=0;i<actor.ActionCards.Count&&i<status.actionObj.Length&&i<status.actionText.Length;i++)
                {
                    var card=actor.ActionCards[i];var display=status.actionText[i];if(display==null)continue;
                    display.SetLocalizedText(()=>card.dataConfig.data.Localize("Name"),()=>card.dataConfig.Description().Highlight(card.keyWords),card.keyWords);
                    display.keyWords=card.keyWords;display.type="Action";
                    var visual=status.actionObj[i];if(visual==null)continue;
                    var labels=card.dataConfig.data;
                    bridge.DrawIntentIcon(visual.transform.Find("Icon"),display,labels["BackIcon"],"Icon/ActionIcon/攻击底");
                    bridge.DrawIntentIcon(visual.transform.Find("Icon/child"),display,labels["Icon"],"Icon/ActionIcon/蓄力");
                    string value=card.dataConfig.Vars.GetValueOrDefault("DesVal1","");
                    actor.UpdateText(visual.transform.Find("Icon/val"),System.Text.RegularExpressions.Regex.Replace(value,"</?color[^>]*>",""));
                }
                AccessTools.Method(typeof(OtherObj),"SetActionObj").Invoke(actor,Array.Empty<object>());
            }
        }
    }
}
