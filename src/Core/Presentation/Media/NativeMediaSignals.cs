using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Adventure.Events;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;
using Aura.Core.Combat.Effects;
using Aura.Core.Hosting.Modules;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media
{
    // The public ledger can repeat a play for each target, effect step and snapshot.
    internal sealed class CardSceneHistory
    {
        internal static bool Active(FightType phase)=>phase is not (FightType.None or FightType.Win or FightType.Loss or FightType.Escape);
        private readonly HashSet<(OwnerRef,string)> resolved=new();
        internal void Clear()=>resolved.Clear();
        internal bool Observe(OwnerRef player,string playId,int successfulSteps,bool live,OwnerRef? localOnly)=>
            successfulSteps>0&&resolved.Add((player,playId))&&live&&
            (!localOnly.HasValue||player.Equals(localOnly.Value));
    }

    internal sealed partial class NativeMediaSignals:IDisposable
    {
        private sealed class Binding
        {
            internal string Subject="",Lease="";internal ScopeRef Scope;internal PresentationSlot Slot;internal (int,PresentationSlot) Key;
            internal Transform Node=null!;internal AnimatorRole? Role;internal DataConfig Definition=null!;internal Action? Restore;
            internal Sprite? OriginalCardIcon,AppliedCardIcon;
            internal Texture? WrittenTexture;
            internal List<Sprite>? LastIdle;
            internal bool CareerDetail;
            internal ResourceUse? AppearanceUse;
            internal PresentationOption? Trial;
            internal PortraitView? Portrait;
            internal bool PortraitTrial;
            internal CardDeparture? Exit;
            internal string? CardInput;
        }
        private const string HookId="Aura.Core.Presentation.Signals";
        private static NativeMediaSignals? current;
        private readonly Harmony patches=new Harmony(HookId);
        private readonly NativeMediaPlayer player;private readonly MediaService media;private readonly ICombatCardApi cards;
        private readonly CombatEffectsService effects;private readonly CareerRuleService careers;
        private readonly ISettingsApi preferences;private readonly SessionAccess owner;private readonly ScopeCatalog scopes;private readonly Action<string> log;
        private readonly Dictionary<(int,PresentationSlot),Binding> bound=new Dictionary<(int,PresentationSlot),Binding>();
        private readonly Dictionary<string,(string Lease,MediaService.Asset[] Assets)> voices=new Dictionary<string,(string,MediaService.Asset[])>(StringComparer.Ordinal);
        private sealed class VoiceCall
        {
            internal NativeMediaSignals Owner=null!;internal string Subject="",Description="",Lease="";internal ScopeRef Scope;
            internal AudioClip Original=null!,Submitted=null!;internal AudioSource? Source;internal MediaService.Asset? SelectedAsset;internal bool Transferred;
        }
        private readonly Dictionary<int,VoiceCall> speaking=new Dictionary<int,VoiceCall>();
        private sealed class NativeSkill
        {
            internal NativeMediaSignals Owner=null!;internal NativeSkill? Previous;internal ScopeRef Battle;
            internal string Definition="",Unit="",Actor="",Operation="";internal RoleTable Role=null!;internal int Cooldown;internal bool Applied;
            internal CareerRuleService.FormSkillUse? FormUse;
            internal OriginalSkillMedia? Proof;
        }
        private NativeSkill? activeSkill;
        private readonly CardSceneHistory seenCards=new();
        private readonly HashSet<string> heardCardPayments=new(StringComparer.Ordinal);
        private long musicResources=-1;
        private readonly CombatCardService cardPayments;
        private readonly PublicPlayBaseline initialPlays=new();
        private static readonly FieldInfo? Frames=AccessTools.Field(typeof(AnimatorRole),"AnimatedStateSprites");
        private IDisposable? changed;
        private readonly MediaChanges inputs=new();
        private MediaRefresh refresh=MediaRefresh.Scene;
        private bool paymentsChanged=true;
        private ScopeRef? battle;private string music="",musicKey="",profile="";
        internal ScopeRef? CurrentBattle=>battle;
        private long serial;private float next;
        internal NativeMediaSignals(MediaService media,NativeMediaPlayer player,CombatCardService cards,CombatEffectsService effects,CareerRuleService careers,AdventureEventService events,ISettingsApi preferences,
            SessionAccess owner,ScopeCatalog scopes,Action<string> log,GUI.ModeCards modeCards)
        {
            this.modeCards=modeCards;this.media=media;this.player=player;this.cards=cards.Bind(owner);this.preferences=preferences;this.owner=owner;this.scopes=scopes;this.log=log;
            this.effects=effects;this.careers=careers;cardPayments=cards;profile=owner.HasLocalPlayer?owner.LocalPlayer.Id:"";
            cards.OriginalVisualCommitted+=HearOrbitPayment;cards.NativeActionCommitted+=HearOriginalPayment;cards.RecordPayment+=HearHostPayment;cards.PublicPaymentsReceived+=HearPublicPayments;
            current=this;player.MaterialPreview=PreviewCardMaterial;scopes.Changed+=Changed;effects.RecordOutcome+=ObserveEffect;careers.ConfirmedMediaSkill+=ConfirmedSkill;
            careers.LevelWritten+=ObserveRoleLevel;
            InstallOriginalMedia();
            AttachNotation();
            InstallOpeningDirector();
            InstallRoleSkins();
            InstallIconFrames();
            Hook(typeof(Witch.UI.Window.DictEnchItem),"$Rougamo_Init",null,nameof(SealEntry));
            Hook(typeof(Witch.UI.Window.ShopItem),"$Rougamo_DataUpdate",null,nameof(SealShop));
            // Buying a seal refreshes existing sale rows through CheckEnch without another Init.
            Hook(typeof(Witch.UI.Window.SellItem),"$Rougamo_CheckEnch",null,nameof(SealRow));
            Hook(typeof(Witch.UI.Window.ShowCard),"$Rougamo_Init",null,nameof(SealRow));
            Hook(typeof(Witch.UI.Window.SafeBoxItem),"$Rougamo_Init",null,nameof(SealRow));
            InstallSkillEvidence();
            // The public wrapper's postfix restores the gameplay node after the native visual fallback.
            Hook(typeof(MapItem),nameof(MapItem.Init),nameof(LeaveMapArtwork),null,new[]{typeof(MapTree.Node)},nameof(EnterMapArtwork));
            // Snapshot the real engine write before other outer-postfix owners can replace it.
            Hook(typeof(MapItem),"$Rougamo_Init",null,nameof(CaptureNativeMapArtwork),postfixPriority:Priority.First);
            Hook(typeof(MapItem),"$Rougamo_PlayAnimatedPerFrame",nameof(BeforeMapArtFrame),nameof(AfterMapArtFrame));
            Hook(typeof(ICard),"SetCardStyle",nameof(BeforeStyle),nameof(CardStyled));
            InstallCardDeparture();
            Hook(typeof(AnimatorRole),"Init",nameof(BeforeRole),nameof(RoleStyled));
            Hook(typeof(AnimatorRole),"InitSprite",nameof(BeforeRole),nameof(StaticRole));
            Hook(typeof(SkillItem),"RunScript",nameof(BeforeSkill),null,finalizer:nameof(AfterSkill));
            // The outer postfix follows Modifiable.OnSuccess, where the local
            // inventory can accept a batch and defer the first bite's CG.
            Hook(typeof(Witch.FoodItem),nameof(Witch.FoodItem.EatFood),null,nameof(Meal));
            Hook(typeof(AudioManager),"PlayVocal",nameof(Voice),nameof(VoicePlayed),new[]{typeof(string),typeof(AudioClip)},nameof(VoiceReturned));
            var active=scopes.OfKind(ScopeKind.Battle);if(active.Count==1){battle=active[0];if(!cards.HasPublicPayments(active[0]))initialPlays.Reset(battle);CollectCards(false);}
        }
        private void Hook(Type type,string method,string? before,string? after,Type[]? parameters=null,string? finalizer=null,int postfixPriority=Priority.Last)
        {
            try
            {
                var original=AccessTools.Method(type,method,parameters)??throw new MissingMethodException(type.FullName,method);
                patches.Patch(original,before==null?null:new HarmonyMethod(typeof(NativeMediaSignals),before),
                    after==null?null:new HarmonyMethod(typeof(NativeMediaSignals),after){priority=postfixPriority},
                    finalizer:finalizer==null?null:new HarmonyMethod(typeof(NativeMediaSignals),finalizer){priority=Priority.Last});
            }
            catch(Exception ex){Diag.For(log, "presentation.signal-unavailable")?.Write(("point", type.Name + "." + method), ("reason", ex.GetBaseException()));}
        }
        private static void Guard(Action<NativeMediaSignals> callback)
        {
            var hook=current;if(hook==null||!hook.owner.HasLocalPlayer)return;
            try{callback(hook);}catch(Exception ex){Diag.For(hook.log, "presentation.signal-failed")?.Write(("reason", ex.GetBaseException()));}
        }
        internal static void PaintReadOnlyCard(Transform face,DataConfig data,Action<Transform,DataConfig> render,bool ownArt)
        {
            if(face==null||Departing(face))return;
            BeforeCard(face);
            render(face,data);
            BindCard(face,data,ownArt);
        }
        private static void BeforeStyle(Transform __0,out Action? __state)
        {
            __state=null;
            if(__0==null)return;
            if(__0.TryGetComponent<CardDeparture>(out var exit)&&exit.Active)
            {
                __state=exit.BeforeRepaint();
                return;
            }
            BeforeCard(__0);
        }
        private static void CardStyled(Transform __0,DataConfig __1,Action? __state)
        {
            if(__state!=null){Guard(_=>__state());return;}
            BindCard(__0,__1,false);
        }
        private static void BindCard(Transform __0,DataConfig __1,bool ownArt)=>Guard(h=>{
            if(__0==null||__1==null||Departing(__0)||!__1.data.TryGetValue("Id",out var id))return;
            h.SealOnCard(__0,__1);
            if(!ownArt)h.Bind(__0.Find("Front/icon"),null,__1,__1.FaceKey("Icon")=="BackIcon"?VisualScope.BackArt(id):id,PresentationSlot.CardArtwork);
            var front=__0.Find("Front/FrontBack");
            h.Bind(front,null,__1,id,PresentationSlot.CardFrame);
            h.Bind(front,null,__1,id,PresentationSlot.CardMaterial);});
        private static void BeforeCard(Transform __0)=>Guard(h=>{if(__0==null||Departing(__0))return;h.BeforeVisual(__0.Find("Front/icon"),PresentationSlot.CardArtwork);
            var front=__0.Find("Front/FrontBack");h.BeforeVisual(front,PresentationSlot.CardMaterial);h.BeforeVisual(front,PresentationSlot.CardFrame);});
        private static void BeforeRole(AnimatorRole __instance)=>Guard(h=>{if(__instance!=null)h.BeforeVisual(__instance.transform,PresentationSlot.RoleSkin);});
        private void BeforeVisual(Transform node,PresentationSlot slot){if(node!=null&&bound.TryGetValue((node.GetInstanceID(),slot),out var old))Release(old,true);}
        private static void RoleStyled(AnimatorRole __instance,DataConfig __0)=>Guard(h=>{
            if(__instance!=null&&__0!=null&&ReferenceEquals(__instance.dataConfig,__0)&&__0.data.TryGetValue("Id",out var id))
                h.Bind(__instance.transform,__instance,__0,id,PresentationSlot.RoleSkin);});
        private static void StaticRole(AnimatorRole __instance,string __1)=>Guard(h=>{
            if(__instance!=null&&__instance.dataConfig!=null&&__instance.InstanceId==__1&&__instance.dataConfig.data.TryGetValue("Id",out var id))
                h.Bind(__instance.transform,__instance,__instance.dataConfig,id,PresentationSlot.RoleSkin);});
        private static void BeforeSkill(SkillItem __instance,string __0,out NativeSkill? __state)
        {
            __state=null;var h=current;
            if(h==null||__0!="UseScript"||!h.owner.HasLocalPlayer||!h.battle.HasValue)return;
            try
            {
                if(__instance?.dataConfig?.data==null||!__instance.dataConfig.data.TryGetValue("Id",out var skill)||h.careers.HandlesMediaSkill(skill))return;
                var unit=FightPlayer.Instance?.Status;var role=RoleTable.Instance;
                if(unit==null||role==null||!ReferenceEquals(__instance.scriptExecutor?.Self,unit))return;
                __state=new NativeSkill{Owner=h,Previous=h.activeSkill,Battle=h.battle.Value,Actor=h.owner.LocalPlayer.Id,Role=role,Unit=unit.InstanceId,
                    Definition=skill,Operation="native-skill/"+Guid.NewGuid().ToString("N"),Cooldown=role.SkillTime.TryGetValue(skill,out int old)?old:0,
                    FormUse=h.careers.OriginalFormSkill(h.battle.Value,h.owner.LocalPlayer.Id,skill)};
                __state.Proof=h.CaptureSkill(__state,__instance);
                h.activeSkill=__state;
            }
            catch(Exception ex){Diag.For(h.log, "presentation.skill-unavailable")?.Write(("reason", ex.GetBaseException()));}
        }
        private static Exception? AfterSkill(NativeSkill? __state,Exception? __exception)
        {
            if(__state==null)return __exception;
            var h=__state.Owner;h.activeSkill=__state.Previous;
            if(__exception==null&&ReferenceEquals(h,current)&&ReferenceEquals(__state.Role,RoleTable.Instance)&&h.scopes.IsLive(__state.Battle))
                Guard(owner=>{
                    if(__state.Proof!=null){__state.Proof.Returned=true;owner.ShowOriginalSkill(__state);return;}
                    bool cooldown=__state.Role.SkillTime.TryGetValue(__state.Definition,out int now)&&now>__state.Cooldown;
                    if(__state.Applied||cooldown)
                    {
                        owner.careers.ConfirmedFormSkill(__state.FormUse);
                        owner.ConfirmedSkill(__state.Battle,__state.Actor,__state.Definition,__state.Operation);
                    }
                });
            return __exception;
        }
        private void ObserveEffect(CombatSettlement receipt,CombatHostUnit _)
        {
            ObserveLowHealth(receipt,_);
            careers.ObserveMediaSettlement(receipt);
            if(activeSkill!=null&&CareerRuleService.OriginalSkillEffect(receipt,activeSkill.Battle,activeSkill.Definition,activeSkill.Unit))activeSkill.Applied=true;
        }
        private void ConfirmedSkill(ScopeRef scope,string actor,string skill,string op)
        {
            if(owner.HasLocalPlayer&&actor==owner.LocalPlayer.Id&&scopes.IsLive(scope))
            {
                media.NativeSignal(scope,PresentationSlot.SkillScene,skill,op,"confirmed-skill",LocalCareer());
                RoleVoice(scope,PresentationSubjects.SkillVoice(skill),op);
                ShowConfirmedPose(scope);
            }
        }
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Witch.FoodItem,object> eatenFoods=new();
        private static void Meal(Witch.FoodItem __instance)=>Guard(h=>{
            if(__instance?.dataConfig?.data==null||!__instance.dataConfig.data.TryGetValue("Id",out var id)||!h.owner.HasLocalPlayer||
                h.eatenFoods.TryGetValue(__instance,out _))return;
            h.eatenFoods.Add(__instance,new object());
            var batch=Inventory.InventoryService.Dining;
            if(batch.HasValue&&batch.Value.Food==__instance.dataConfig.InstanceID||
                Inventory.NativeInventoryHost.DefersMeal(__instance))return;
            h.OriginalMeal(h.media.NativeScope(),h.owner.LocalPlayer,"native-meal/"+Guid.NewGuid().ToString("N"),id);
        });
        internal void OriginalMeal(ScopeRef scope,OwnerRef actor,string original,string food)
        {
            if(!owner.HasLocalPlayer||!owner.LocalPlayer.Equals(actor)||!scopes.IsLive(scope)||RoleTable.Instance?.Id!=actor.Id)return;
            var career=LocalCareer();string subject=career==null?food:PresentationSubjects.Meal(career);
            if(!media.HasPresentation(PresentationSlot.MealScene,subject,scope,exact:true))subject=food;
            media.NativeSignal(scope,PresentationSlot.MealScene,subject,original,"eaten",career);
        }
        private static void Voice(string __0,ref AudioClip __1,out VoiceCall? __state)
        {
            __state=null;
            var h=current;if(h==null||__1==null||string.IsNullOrWhiteSpace(__0)||!h.owner.HasLocalPlayer)return;
            try
            {
                var scope=h.media.NativeScope();var selections=h.WarmVoice(__0,scope);
                var selected=selections.FirstOrDefault(s=>h.player.ClipFor(s)!=null);
                __state=new VoiceCall{Owner=h,Subject=__0,Scope=scope,Original=__1,Submitted=__1,
                    Description=selections.Length==0?"原生语音":"本句使用原生语音，候选尚未就绪。"};
                if(selected!=null)
                {
                    string lease="native-voice/"+Guid.NewGuid().ToString("N");
                    var clip=h.player.HoldClip(selected,lease);if(clip==null)return;
                    __state.Lease=lease;__state.Submitted=clip;__state.SelectedAsset=selected;__state.Description=selected.Id+" · "+selected.Version;__1=clip;
                }
            }
            catch(Exception ex){Diag.For(h.log, "presentation.voice-failed")?.Write(("reason", ex.GetBaseException()));}
        }
        private static void VoicePlayed(AudioManager __instance,string __0,AudioClip __1,VoiceCall? __state)=>Guard(h=>{
            if(__state!=null&&AccessTools.Field(typeof(AudioManager),"_vocalSources")?.GetValue(__instance) is Dictionary<string,AudioSource> voices&&
                voices.TryGetValue(__0,out var source)&&source!=null&&source.clip==__1)
            {
                int key=source.GetInstanceID();if(h.speaking.TryGetValue(key,out var previous))
                {if(__state.Original==previous.Submitted)__state.Original=previous.Original;h.EndVoice(key,previous,false);}
                if(__state.Lease.Length>0){__state.Source=source;__state.Transferred=true;h.speaking[key]=__state;}
                if(source.isPlaying)
                {
                    h.media.Actual(__state.Scope,PresentationSlot.Voice,__0,__state.Description);
                    if(__state.SelectedAsset!=null)
                        h.media.TryBroadcastTrigger(__state.Scope,PresentationSlot.Voice,__0,"audio-vocal/"+(++h.serial),"original-role-vocal",new[]{__state.SelectedAsset},LocalCareer()??"");
                }
            }
        });
        private static Exception? VoiceReturned(VoiceCall? __state,Exception? __exception)
        {
            if(__state!=null&&!__state.Transferred&&__state.Lease.Length>0)__state.Owner.player.Stop(__state.Lease);
            return __exception;
        }
        private void EndVoice(int key,VoiceCall held,bool restore)
        {
            speaking.Remove(key);var source=held.Source;
            if(restore&&source!=null&&source.clip==held.Submitted){if(source.isPlaying)source.Stop();source.clip=held.Original;}
            player.Stop(held.Lease);
        }
        private MediaService.Asset[] WarmVoice(string subject,ScopeRef scope)
        {
            var found=media.PersonalAssets(scope,PresentationSlot.Voice,subject);
            if(voices.TryGetValue(subject,out var old))
            {
                if(found.Select(x=>x.Identity).SequenceEqual(old.Assets.Select(x=>x.Identity)))
                {
                    // Retry a missed voice only on a new speech request or an explicit refresh.
                    foreach(var asset in old.Assets)
                        if(!player.Holds(asset,old.Lease))player.Probe(asset,old.Lease,_=>{});
                    return old.Assets;
                }
                player.Stop(old.Lease);voices.Remove(subject);
            }
            if(found.Length==0)return found;
            string lease="voice/"+Guid.NewGuid().ToString("N");voices[subject]=(lease,found);
            foreach(var asset in found)player.Probe(asset,lease,_=>{});return found;
        }
        // Only short diagnostic captures need per-event frame numbers. Never log
        // card identities, personal resource addresses or uncommitted choices.
        private void Transition(string action,string? binding=null,long revision=0,MediaRefresh areas=MediaRefresh.None)
        {
            if(Diag.Owner(log)?.MetricsEnabled!=true)return;
            Diag.For(log,"presentation.transition")?.Write(("action",action),("binding",binding),
                ("frame",Time.frameCount),("revision",revision),("areas",areas));
        }
        private void Changed(ScopeChange change)
        {
            // NativeScope never returns a file or a transient choice. Neither owns scene bindings.
            if(!MediaChanges.OwnsScene(change.Scope.Kind))
            {
                Diag.Owner(log)?.Measure("media.scope.ignored",1,0);
                Transition(change.Scope.Kind==ScopeKind.SystemFile?"skip.file":"skip.interaction");
                return;
            }
            if(change.Kind==ScopeChangeKind.Closed)
            {
                skillDraws.RemoveAll(d=>d.Original.Battle.Equals(change.Scope));
                ReleaseScenery(change.Scope);
                if(battle.Equals(change.Scope))KeepChestSkins(change);
                ReleaseBattleSkins(change.Scope);
                ReleaseOrbits(change.Scope);
                if(change.Scope.Kind==ScopeKind.Battle)CloseNotation(change.Scope);
                ReleaseIcons(change.Scope);
                foreach(var b in bound.Values.Where(b=>b.Scope.Equals(change.Scope)).ToArray())Release(b,true);
                portraitCache.CloseScope(change.Scope);
                foreach(var entry in speaking.Where(e=>e.Value.Scope.Equals(change.Scope)).ToArray())EndVoice(entry.Key,entry.Value,true);
            }
            if(change.Scope.Kind==ScopeKind.Battle)
            {
                if(change.Kind==ScopeChangeKind.Opened)animateOpeningBuff=change.Source=="Fight_Start.Init";
                if(change.Kind==ScopeChangeKind.Opened){battle=change.Scope;fieldCursor.Reset(change.Source=="Fight_Start.Init");initialPlays.Reset(null);seenCards.Clear();heardCardPayments.Clear();dyingSceneBattles.Remove(change.Scope);}
                else if(battle.Equals(change.Scope)){dyingSceneBattles.Remove(change.Scope);battle=null;initialPlays.Reset(null);seenCards.Clear();heardCardPayments.Clear();if(music.Length!=0)media.EndSignal(music);music=musicKey="";}
            }
            paymentsChanged=true;
            Transition("scope",areas:MediaRefresh.Scene);
            RefreshBindings(MediaRefresh.Scene);
        }
        internal void RefreshBindings(MediaRefresh areas)
        {
            refresh|=areas;
            if((areas&MediaRefresh.Field)!=0)fieldDirty=true;
            if((areas&MediaRefresh.Icons)!=0)InvalidateIconOptions();
        }
        private void SettingsChanged(IReadOnlyList<SettingSnapshot> values)
        {
            var areas=inputs.Read(values);
            if(areas!=MediaRefresh.None)Transition("settings",areas:areas);
            if((areas&MediaRefresh.Toolbar)!=0)media.GuiIconsChanged();
            RefreshBindings(areas);
        }
        private void Bind(Transform node,AnimatorRole? role,DataConfig definition,string subject,PresentationSlot slot,bool careerDetail=false,ResourceUse? appearanceUse=null)
        {
            if(node==null||string.IsNullOrWhiteSpace(subject))return;
            var key=(node.GetInstanceID(),slot);
            if(bound.TryGetValue(key,out var prior))Release(prior,careerDetail||slot==PresentationSlot.CardMaterial);
            var b=new Binding{Key=key,Scope=media.NativeScope(),Slot=slot,Node=node,Role=role,Definition=definition,Subject=subject,CareerDetail=careerDetail,AppearanceUse=appearanceUse};
            bound[key]=b;Apply(b);if(careerDetail)AttachDrawer(b);
        }
        private void Release(Binding b,bool restore)
        {
            if(!bound.TryGetValue(b.Key,out var currentBinding)||currentBinding!=b)return;
            if(b.Exit!=null&&b.Exit.Active){b.Exit.Finish();return;}
            if(b.CareerDetail)DetachDrawer(b);
            bound.Remove(b.Key);
            ClearVisual(b,restore);
        }
        private void ClearVisual(Binding b,bool restore)
        {
            b.CardInput=null;
            var lease=b.Lease;b.Lease="";
            var reset=b.Restore;b.Restore=null;b.Portrait=null;
            b.OriginalCardIcon=b.AppliedCardIcon=null;b.WrittenTexture=null;
            try {if(restore)reset?.Invoke();}
            finally {if(lease.Length>0)player.Stop(lease);}
        }
        private void Apply(Binding b)
        {
            if(b.Exit!=null)return;
            if(b.Node==null||!b.Node.gameObject.activeInHierarchy){ClearVisual(b,true);return;}
            if(b.Slot==PresentationSlot.RoleSkin&&!media.PersonalSlotEnabled(b.Scope,PresentationSlot.RoleSkin))
            {ClearVisual(b,true);media.Actual(b.Scope,b.Slot,b.Subject,"原生外观");return;}
            var appearance=b.Slot!=PresentationSlot.RoleSkin?null:new CharacterAppearance(b.Subject,
                b.AppearanceUse??(b.CareerDetail?ResourceUse.CareerPortrait:ResourceUse.CharacterPortrait),
                b.CareerDetail?AppearanceMotion.Live2D:b.Role!=null?AppearanceMotion.Frames:AppearanceMotion.Still);
            MediaService.Outfit Outfit()
            {
                if(b.Role!=null&&IsOtherRole(b.Role.InstanceId,owner.LocalPlayer.Id))
                {
                    if(!media.IsConnectedRoom)return new MediaService.Outfit(media,b.Scope,appearance!,Array.Empty<MediaService.Asset>());
                    media.SetKnownMemberCareer(b.Role.InstanceId,b.Subject);
                    return new MediaService.Outfit(media,b.Scope,appearance!,media.RemoteRoleSkin(b.Scope,b.Role.InstanceId,b.Subject));
                }
                return media.TryOn(b.Scope,appearance!,b.Trial);
            }
            var outfit=appearance==null?default:Outfit();
            var candidates=appearance==null?media.PersonalAssets(b.Scope,b.Slot,b.Subject):outfit.Choices;
            long revision=media.SceneryResourceRevision;
            bool animated=false;
            var portrait=b.CareerDetail?outfit.Portrait(0,out animated):null;
            if(portrait!=null&&b.Portrait!=null&&b.Portrait.Matches(portrait,revision,animated)&&
                b.PortraitTrial==(b.Trial!=null))return;
            b.PortraitTrial=b.Trial!=null;
            var input=appearance==null?CardInput(b,candidates):null;
            if(input!=null&&input==b.CardInput&&(b.Restore!=null||input.Length==0))return;
            ClearVisual(b,true);
            b.CardInput=input;
            if(input!=null)Diag.Owner(log)?.Measure("card.bind",1,0);
            if(portrait!=null&&ShowPortrait(b,portrait,animated))return;
            if(candidates.Length==0){if(b.Trial==null)media.Actual(b.Scope,b.Slot,b.Subject,"原生外观");return;}
            var originalChoices=b.Slot==PresentationSlot.RoleSkin?candidates.Select(media.ScenerySignature).ToArray():null;
            long resourceRevision=media.SceneryResourceRevision,tableRevision=media.CardVisualRevision;
            Prepare(0,b.Lease);
            bool CurrentRoleChoice(string lease)
            {
                if(originalChoices==null)return true;
                if(b.Lease!=lease)return false;
                if(owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&scopes.IsLive(b.Scope)&&revision==media.SceneryResourceRevision&&
                    originalChoices.SequenceEqual(Outfit().Choices.Select(media.ScenerySignature),StringComparer.Ordinal))return true;
                RefreshBindings(MediaChanges.For(b.Slot));return false;
            }
            bool OriginalSelection()
            {
                if(b.Exit!=null)return false;
                if(input==null)return true;
                if(resourceRevision==media.SceneryResourceRevision&&tableRevision==media.CardVisualRevision&&
                    input==CardInput(b,media.PersonalAssets(b.Scope,b.Slot,b.Subject)))return true;
                RefreshBindings(MediaChanges.For(b.Slot));return false;
            }
            void Prepare(int index,string previous)
            {
                if(b.Exit!=null||b.Lease!=previous)return;
                string lease="binding/"+Guid.NewGuid().ToString("N");b.Lease=lease;
                if(previous.Length>0)player.Stop(previous);
                if(b.CareerDetail&&index>0)
                {
                    var fallback=outfit.Portrait(index,out var fallbackAnimated);
                    if(fallback!=null&&fallback!=portrait&&ShowPortrait(b,fallback,fallbackAnimated,candidates[0].Id))
                    {
                        b.Lease="";player.Stop(lease);return;
                    }
                }
                if(index==candidates.Length){b.Lease="";player.Stop(lease);media.Actual(b.Scope,b.Slot,b.Subject,"候选素材均未能解码，沿用原生外观。");return;}
                var selected=candidates[index];
                // ShowPortrait already tried the correctly framed poster. Never install it as a raw sprite.
                if(b.CareerDetail&&media.LocalCostume(selected)){Prepare(index+1,lease);return;}
                if(b.Role!=null&&selected.Picture!=null&&!media.HasRoleAnimations(selected))
                {b.Lease="";player.Stop(lease);return;}
                if(b.Role!=null&&media.HasRoleAnimations(selected))
                {
                    var originalFrames=Frames?.GetValue(b.Role);
                    LoadSkin(b.Scope,selected,lease,"Idle",()=>b.Lease==lease&&b.Node!=null&&b.Role!=null&&b.Node.gameObject.activeInHierarchy&&
                        owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&scopes.IsLive(b.Scope)&&ReferenceEquals(b.Definition,b.Role.dataConfig)&&
                        ReferenceEquals(originalFrames,Frames?.GetValue(b.Role)),
                        set=>{if(!CurrentRoleChoice(lease))return;if(set==null){Prepare(index+1,lease);return;}if(!InstallIdleSkin(b,set)){Prepare(index+1,lease);return;}if(b.Trial==null)media.Actual(b.Scope,b.Slot,b.Subject,selected.Id+" · "+selected.Version);});
                    return;
                }
                if(b.Slot==PresentationSlot.CardMaterial)
                {
                    PrepareCardMaterial(b,selected,lease,OriginalSelection,done=>{if(!done){Prepare(index+1,lease);return;}media.Actual(b.Scope,b.Slot,b.Subject,selected.Id+" · "+selected.Version);});
                    return;
                }
                if(b.Slot==PresentationSlot.CardFrame)
                {
                    PrepareCardAppearance(b,selected,lease,OriginalSelection,done=>{if(!done){Prepare(index+1,lease);return;}media.Actual(b.Scope,b.Slot,b.Subject,selected.Id+" · "+selected.Version);});
                    return;
                }
                player.Probe(selected,lease,ok=>{
                if(b.Exit!=null||b.Lease!=lease||!owner.HasLocalPlayer||profile!=owner.LocalPlayer.Id||!scopes.IsLive(b.Scope)||b.Node==null||
                    !b.Node.gameObject.activeInHierarchy||b.Role!=null&&!ReferenceEquals(b.Definition,b.Role.dataConfig)||!CurrentRoleChoice(lease)||!OriginalSelection())return;
                var sprite=ok?player.SpriteFor(selected):null;if(sprite==null){Prepare(index+1,lease);return;}
                var image=b.Node.GetComponent<Image>();var renderer=b.Node.GetComponent<SpriteRenderer>();var mesh=b.Node.GetComponent<MeshRenderer>();
                if(b.Slot==PresentationSlot.CardArtwork&&b.Node.parent!=null)
                {
                    if(b.Node.parent.Find("background")?.GetComponent<MeshRenderer>()!=null){image=null;renderer=null;}else{mesh=null;renderer=null;}
                }
                Action? visual=null;
                if(image!=null){var original=image.sprite;var originalSize=image.rectTransform.sizeDelta;
                    if(b.Slot==PresentationSlot.CardArtwork){b.OriginalCardIcon=original;b.AppliedCardIcon=sprite;}
                    image.sprite=sprite;
                    bool portrait=b.Slot==PresentationSlot.RoleSkin&&b.Role==null&&b.AppearanceUse!=ResourceUse.Avatar;
                    if(portrait)image.SetNativeSize();var appliedSize=image.rectTransform.sizeDelta;
                    visual=()=>{if(image==null)return;if(image.sprite==sprite)image.sprite=original;
                        if(portrait&&image.rectTransform.sizeDelta==appliedSize)image.rectTransform.sizeDelta=originalSize;};}
                else if(renderer!=null){var original=renderer.sprite;renderer.sprite=sprite;visual=()=>{if(renderer!=null&&renderer.sprite==sprite)renderer.sprite=original;};}
                else if(mesh!=null){var material=mesh.material;var original=material.mainTexture;var replacement=sprite.texture;material.mainTexture=replacement;
                    if(b.Slot==PresentationSlot.CardArtwork)b.WrittenTexture=replacement;
                    visual=()=>{if(mesh!=null&&material!=null&&mesh.sharedMaterial==material&&material.mainTexture==replacement)material.mainTexture=original;};}
                if(visual==null){Prepare(index+1,lease);return;}
                if(b.Role!=null&&Frames?.GetValue(b.Role) is List<Sprite> prior)
                {
                    var role=b.Role;var held=new List<Sprite>{sprite};Frames.SetValue(role,held);
                    b.Restore=()=>{if(role!=null&&ReferenceEquals(Frames.GetValue(role),held))Frames.SetValue(role,prior);visual();};
                }
                else b.Restore=visual;
                if(b.Trial==null)media.Actual(b.Scope,b.Slot,b.Subject,selected.Id+" · "+selected.Version);
                });
            }
        }
        internal bool AcceptsCardScene(ScopeRef scope)=>battle.Equals(scope)&&scopes.IsLive(scope)&&
            FightManager.Instance is {} fight&&!fight.IsFake&&!Witch.UI.Window.FightUI.IsReset&&CardSceneHistory.Active(fight.fightType);
        private void CollectCards(bool play)
        {
            if(!battle.HasValue||FightManager.Instance==null||FightManager.Instance.IsFake||Witch.UI.Window.FightUI.IsReset)return;
            var rows=cards.GetPublishedPlays(battle.Value);if(!rows.IsSuccess)return;
            paymentsChanged=false;
            bool live=play&&AcceptsCardScene(battle.Value);
            OwnerRef? localOnly=media.IsConnectedRoom&&owner.HasLocalPlayer?owner.LocalPlayer:null;
            foreach(var row in rows.Value)
            {
                string key=row.Player.Id+"/"+row.PlayId;
                if(!play){heardCardPayments.Add(key);orbitPlayIds.Add((battle.Value,key));}
                if(seenCards.Observe(row.Player,row.PlayId,row.SuccessfulEffectSteps.Count,live,localOnly))
                    media.NativeSignal(battle.Value,PresentationSlot.CardScene,row.Definition,"card/"+key,"paid-effect-scene");
            }
        }
        private void Music()
        {
            if(!battle.HasValue||FightManager.Instance==null||FightManager.Instance.IsFake||Witch.UI.Window.FightUI.IsReset)
            {if(music.Length!=0)media.EndSignal(music);music=musicKey="";return;}
            string subject=FightManager.Instance.level??"*";if(string.IsNullOrWhiteSpace(subject))subject="*";
            var options=media.PersonalAssets(battle.Value,PresentationSlot.BattleMusic,subject);
            string key=string.Join("\n",options.Select(media.ScenerySignature));
            if(musicKey==key)return;if(music.Length>0)media.EndSignal(music);musicKey=key;music="";
            if(options.Length!=0)music=media.NativeSignal(battle.Value,PresentationSlot.BattleMusic,subject,"battle-music/"+(++serial),"bgm")??"";
        }
        private void HearOriginalPayment(ScopeRef scope,OwnerRef buyer,string play,string physical,string definition,int debit,IReadOnlyCollection<string> tags)
        {
            if(media.IsConnectedRoom&&!owner.IsAuthority&&owner.HasLocalPlayer&&buyer.Equals(owner.LocalPlayer))
                initialPlays.Confirm(scope,buyer,play);
            HearPayment(scope,buyer,play,definition,true);
        }
        private void HearHostPayment(ScopeRef scope,PublicCardPlay row){paymentsChanged=true;HearOrbitPayment(scope,row.Player,row.PlayId,row.VisualAction,null,row.VisualBirth);HearPayment(scope,row.Player,row.PlayId,row.Definition,true);}
        private void HearPublicPayments(ScopeRef scope,IReadOnlyList<PublicCardPlay> rows)
        {
            paymentsChanged=true;
            var confirmed=initialPlays.Take(scope);
            foreach(var row in rows)
            {
                bool live=confirmed==null||confirmed.Contains((row.Player,row.PlayId));
                if(live)HearOrbitPayment(scope,row.Player,row.PlayId,row.VisualAction,null,row.VisualBirth);
                else
                {
                    var key=row.Player.Id+"/"+row.PlayId;
                    orbitPlayIds.Add((scope,key));
                    if(battle.Equals(scope))seenCards.Observe(row.Player,row.PlayId,row.SuccessfulEffectSteps.Count,false,null);
                }
                HearPayment(scope,row.Player,row.PlayId,row.Definition,live);
            }
        }
        private void HearPayment(ScopeRef scope,OwnerRef buyer,string play,string definition,bool live)
        {
            if(!owner.HasLocalPlayer||!battle.HasValue||!battle.Value.Equals(scope)||!scopes.IsLive(scope)||FightManager.Instance==null||FightManager.Instance.IsFake||Witch.UI.Window.FightUI.IsReset)return;
            string key=buyer.Id+"/"+play;
            if(heardCardPayments.Add(key)&&live&&(!media.IsConnectedRoom||buyer.Equals(owner.LocalPlayer)))
            {
                media.NativeSignal(scope,PresentationSlot.CardSound,definition,"card/"+key,"paid-card-sound");
            }
        }
        // Direct init hooks own newly created controls. Discovery is the fallback
        // for controls that predate a registration or survived a scope change.
        private const string DiscoveryJob="presentation.discover";
        private void DiscoverExisting()
        {
            int pass=-1;
            var person=profile;
            Aura.Core.Hosting.FrameWork.Cancel(DiscoveryJob);
            Aura.Core.Hosting.FrameWork.Enqueue(DiscoveryJob,()=>
            {
                using var timing=Diag.Time(log,"media.discover");
                if(pass<0)DiscoverRoleSkins();
                else DiscoverVisibleCards(pass);
                return ++pass>=4;
            },()=>current==this&&owner.HasLocalPlayer&&profile==person&&owner.LocalPlayer.Id==person);
        }
        internal void Tick()
        {
            using var timing=Diag.Time(log,"media.tick");
            if(fieldFeedbackVersion!=careers.FieldFeedbackVersion||badgeSchedule.Due(Time.unscaledTime)){fieldFeedbackVersion=careers.FieldFeedbackVersion;fieldDirty=true;}
            DrawIcons();
            if(skillPose is {} posing&&(posing.Body==null||!SkillPoseActive(posing.Body.animatedState,posing.Body.state,poseUntil-Time.time)))EndSkillPose();
            TickRoleBuff();
            // Coalesce the public ledger revisions in this frame without waiting for scene discovery.
            if(paymentsChanged&&battle.HasValue&&owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id)CollectCards(true);
            if(Time.unscaledTime<next)
            {
                if(fieldDirty&&owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id)
                {
                    bool recheck=(refresh&MediaRefresh.Field)!=0;
                    refresh&=~MediaRefresh.Field;
                    RefreshScenery(recheck);
                }
                return;
            }
            next=Time.unscaledTime+.22f;
            string actual=owner.HasLocalPlayer?owner.LocalPlayer.Id:"";
            if(profile!=actual){if(dressing!=null)DetachDrawer(dressing);changed?.Dispose();changed=null;profile=actual;refresh=MediaRefresh.Scene;paymentsChanged=true;media.ProfileChanged();
                ReleaseModeCovers();ReleaseScenery(null);ReleaseIcons(null);ReleaseBattleSkins(null);ReleaseOrbits(null);CloseNotation();lowBody=null;lowScope=null;victory=null;dyingSceneBattles.Clear();
                foreach(var held in speaking.ToArray())EndVoice(held.Key,held.Value,true);
                foreach(var b in bound.Values.ToArray())
                    if(b.Exit!=null)Release(b,true);else ClearVisual(b,true);
                if(music.Length>0)media.EndSignal(music);music=musicKey="";
                foreach(var voice in voices.Values)player.Stop(voice.Lease);voices.Clear();
                heardCardPayments.Clear();seenCards.Clear();initialPlays.Reset(battle.HasValue&&!cardPayments.HasPublicPayments(battle.Value)?battle:null);
                if(actual.Length>0)CollectCards(false);}
            CheckPortraitCache();
            if(actual.Length==0)return;
            if(cardStyleRevision!=media.CardVisualRevision){cardStyleRevision=media.CardVisualRevision;refresh|=MediaRefresh.Cards;}
            if(musicResources!=media.SceneryResourceRevision){musicResources=media.SceneryResourceRevision;refresh|=MediaRefresh.Assets;}
            foreach(var held in speaking.ToArray())
            {
                var source=held.Value.Source;
                if(source==null||source.clip!=held.Value.Submitted)EndVoice(held.Key,held.Value,false);
                else if(!source.isPlaying&&!AudioListener.pause)EndVoice(held.Key,held.Value,true);
            }
            if(changed==null){var observe=preferences.ObserveSettings(scopes.Root,SettingsChanged);if(observe.IsSuccess)changed=observe.Value;}
            foreach(var b in bound.Values.Where(b=>b.Node==null||!b.Node.gameObject.activeInHierarchy).ToArray())Release(b,true);
            var areas=refresh;
            refresh=MediaRefresh.None;
            if(areas!=MediaRefresh.None)Transition("refresh",areas:areas);
            bool Has(MediaRefresh area)=>(areas&area)!=0;
            if(Has(MediaRefresh.Roles)||DrawerVisibilityChanged())UpdateDrawers();
            if(Has(MediaRefresh.Cards|MediaRefresh.Roles))
            {
                using var applying=Diag.Time(log,"media.refresh");
                foreach(var b in bound.Values.ToArray())
                    if(Has(MediaChanges.For(b.Slot))&&bound.TryGetValue(b.Key,out var active)&&active==b)Apply(b);
            }
            if(Has(MediaRefresh.Discover))DiscoverExisting();
            if(Has(MediaRefresh.Voice))
                foreach(string subject in voices.Keys.Concat(new[]{"*"}).Distinct().ToArray())WarmVoice(subject,media.NativeScope());
            if(Has(MediaRefresh.Music))Music();
            RefreshModeCovers(Has(MediaRefresh.Covers));
            RefreshMapArtwork(Has(MediaRefresh.Map));
            RefreshScenery(Has(MediaRefresh.Field));
            RefreshBattleSkins(Has(MediaRefresh.Roles));
            DrawCharacterOrbits();DrawNotations();
        }
        public void Dispose()
        {
            CloseDirector();
            cardPayments.OriginalVisualCommitted-=HearOrbitPayment;cardPayments.NativeActionCommitted-=HearOriginalPayment;cardPayments.RecordPayment-=HearHostPayment;cardPayments.PublicPaymentsReceived-=HearPublicPayments;
            if(ReferenceEquals(current,this)){Aura.Core.Hosting.FrameWork.Cancel(DiscoveryJob);current=null;patches.UnpatchAll(HookId);}
            player.MaterialPreview=null;
            seals.Restore();ReleaseModeCovers();ReleaseScenery(null);ReleaseIcons(null);ReleaseBattleSkins(null);ReleaseOrbits(null);DetachNotation();
            scopes.Changed-=Changed;careers.ConfirmedMediaSkill-=ConfirmedSkill;effects.RecordOutcome-=ObserveEffect;changed?.Dispose();
            careers.LevelWritten-=ObserveRoleLevel;
            foreach(var b in bound.Values.ToArray())Release(b,true);
            foreach(var use in previewMaterials.ToArray())ReleaseCardMaterial(use);
            effectBundles.Dispose();
            portraitCache.Dispose();
            foreach(var held in speaking.ToArray())EndVoice(held.Key,held.Value,true);
            foreach(var voice in voices.Values)player.Stop(voice.Lease);voices.Clear();
        }
    }
}
