using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private void InstallRoleSkins()
    {
        InstallRoleIcons();
        Hook(typeof(Witch.MapRole),"$Rougamo_Init",nameof(BeforeRole),nameof(SceneRoleInitialized));
        Hook(typeof(Witch.SceneRole),"$Rougamo_Init",nameof(BeforeRole),nameof(SceneRoleInitialized));
        Hook(typeof(GameEntryUI),"$Rougamo_ApplyRandomDetail",nameof(HideRandomPortrait),null);
        Hook(typeof(GameEntryUI),"$Rougamo_ApplyCareerDetail",nameof(BeforeCareerPortrait),nameof(CareerPortrait));
        Hook(typeof(StatusUI),"$Rougamo_ShowRoleMsg",nameof(BeforeStatusPortrait),nameof(StatusPortraitRefreshed));
        foreach(var type in new[]{typeof(AnimatorRole),typeof(Witch.MapRole),typeof(Witch.SceneRole)})
            Hook(type,"$Rougamo_Update",nameof(AdvanceSkinIdle),null);
        Hook(typeof(StatusManager),"$Rougamo_InitAnimator",nameof(BeforeFightSkin),null);
        Hook(typeof(StatusManager),"$Rougamo_SetSprite",null,nameof(AfterRoleSprite),new[]{typeof(Sprite)});
        Hook(typeof(FightObject),"SyncReflectionSprite",nameof(BeforeRoleReflection),null,new[]{typeof(Sprite)});
        Hook(typeof(FightObject),nameof(FightObject.InitBound),nameof(BeforeFirstBounds),null,new[]{typeof(Sprite),typeof(bool)});
        Hook(typeof(IRole), nameof(IRole.TryGetAnimationConfig), null, nameof(SkinActionConfig),
            new[] { typeof(IStatusManager.AnimatedState) });
    }
    private static void SceneRoleInitialized(AnimatorRole __instance,DataConfig __1)=>RoleStyled(__instance,__1);
    private static void BeforeCareerPortrait(Transform __1)=>Guard(h=>{if(__1!=null)h.BeforeVisual(__1.Find("RoleBack"),PresentationSlot.RoleSkin);});
    private static readonly System.Reflection.FieldInfo RandomCareer=AccessTools.Field(typeof(GameEntryUI),"isRandomCareer");
    private static void HideRandomPortrait(Transform __0)=>Guard(h=>{
        var target=__0?.Find("RoleBack");if(target==null)return;
        if(target.TryGetComponent<CareerDetailVisibility>(out var observer))observer.Career=null;
        h.BeforeVisual(target,PresentationSlot.RoleSkin);
    });
    private static void CareerPortrait(DataConfig __0,Transform __1,bool __3)=>Guard(h=>{
        if(__1==null)return;
        if(!__3)h.ObserveCareerDetail(__1,__0);
        else if(__1.Find("RoleBack") is {} random&&random.TryGetComponent<CareerDetailVisibility>(out var previous))previous.Career=null;
    });
    private static void BeforeStatusPortrait(StatusUI __instance)=>Guard(h=>h.BeforeVisual(__instance.transform.Find("Background"),PresentationSlot.RoleSkin));
    private static void StatusPortrait(StatusUI __instance,StatusUIData __0)=>Guard(h=>{
        if(IsOwnRole(__0.instanceId)&&ReferenceEquals(__instance.statusUIData.career,__0.career)&&__0.career?.data.TryGetValue("Id",out var id)==true)
            h.Bind(__instance.transform.Find("Background"),null,__0.career,id,PresentationSlot.RoleSkin);
    });
    private static void StatusPortraitRefreshed(StatusUI __instance)=>StatusPortrait(__instance,__instance.statusUIData);
    private void DiscoverRoleSkins()
    {
        foreach(var role in UnityEngine.Object.FindObjectsByType<AnimatorRole>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
        {
            if(role==null||!role.isActiveAndEnabled||!role.gameObject.scene.IsValid()||!role.gameObject.scene.isLoaded||
                Frames?.GetValue(role) is not List<Sprite> original||original.Count==0)continue;
            OfferRoleSkin(role.transform,role,role.dataConfig);
        }
        var entry=UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI");
        DiscoverRoleIcons(entry);
        var parent=entry!=null&&entry.isActiveAndEnabled?entry.careerChoiceParent:null;
        if(parent!=null&&RandomCareer?.GetValue(entry) is false)ObserveCareerDetail(parent,parent.Find("Content/RoleParent/Role")?.GetComponent<AnimatorRole>()?.dataConfig);
        foreach(var status in UnityEngine.Object.FindObjectsByType<StatusUI>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
            if(status.isActiveAndEnabled&&IsOwnRole(status.statusUIData.instanceId))OfferRoleSkin(status.transform.Find("Background"),null,status.statusUIData.career);
    }
    private void OfferRoleSkin(Transform? target,AnimatorRole? role,DataConfig? data,ResourceUse? use=null)
    {
        if(target==null||!target.gameObject.activeInHierarchy||data?.data?.TryGetValue("Id",out var id)!=true)return;
        if(bound.TryGetValue((target.GetInstanceID(),PresentationSlot.RoleSkin),out var old))
        {
            if(ReferenceEquals(old.Definition,data)&&old.AppearanceUse==use&&old.Subject==id&&old.Scope.Equals(media.NativeScope()))return;
            Release(old,true);
        }
        Bind(target,role,data,id,PresentationSlot.RoleSkin,appearanceUse:use);
    }
    private static readonly System.Reflection.FieldInfo? RoleIndex=AccessTools.Field(typeof(AnimatorRole),"animaIndex");
    private static bool AdvanceSkinIdle(AnimatorRole __instance)
    {
        if(current==null||!current.bound.TryGetValue((__instance.transform.GetInstanceID(),PresentationSlot.RoleSkin),out var b)||
            b.LastIdle==null||!ReferenceEquals(Frames?.GetValue(__instance),b.LastIdle)||RoleIndex?.GetValue(__instance) is not int index)return true;
        return index<b.LastIdle.Count;
    }
    // A plain AnimatorRole in the multiplayer lobby carries a member ID too. The dressing preview has no ID.
    internal static bool IsOtherRole(string? member,string local)=>!string.IsNullOrEmpty(member)&&member!=local;

    private void LoadSkin(ScopeRef scope,MediaService.Asset primary,string lease,string? state,Func<bool> alive,Action<MediaService.RoleSet?> ready,FightSkin? binding=null)
    {
        var result=media.RoleFrames(scope,primary,state);
        if(!result.IsSuccess){Diag.For(log, "presentation.skin-unavailable")?.Write(("option", primary.Id), ("reason", result.Error.Message));ready(null);return;}
        var set=result.Value;
        if(binding!=null)binding.Plan=set;
        var images=set.Frames.Values.ToArray();int remaining=images.Length;bool failed=false;
        var missing=new HashSet<MediaService.Asset>();
        foreach(var image in images)
        {
            if(!alive()||failed)return;
            player.Probe(image,lease,ok=>{
                if(failed||!alive())return;
                if(!ok||player.SpriteFor(image)==null)
                {
                    if(!media.LocalCostume(primary)){failed=true;ready(null);return;}
                    missing.Add(image);
                }
                if(--remaining!=0)return;
                foreach(var t in set.Playable(missing))
                    set.Sprites[t.State]=t.Frames.Select(id=>player.SpriteFor(set.Frames[id])!).ToArray();
                ready(set.Sprites.Count==0?null:set);
            });
        }
    }
    private static bool InstallIdleSkin(Binding b,MediaService.RoleSet set)
    {
        var role=b.Role!;if(Frames?.GetValue(role) is not List<Sprite> basis||basis.Count==0)return false;
        var idle=set.Tracks.First(t=>t.State=="Idle");var held=set.Sprites["Idle"].ToList();
        var image=role.GetComponent<Image>();var renderer=role.GetComponent<SpriteRenderer>();
        if(image==null&&renderer==null)return false;
        Sprite? Read()=>image!=null?image.sprite:renderer!=null?renderer.sprite:null;
        void Write(Sprite? sprite){if(image!=null)image.sprite=sprite;else if(renderer!=null)renderer.sprite=sprite;}
        var prior=Read();if(prior==null||!basis.Contains(prior))return false;
        float speed=role.animationPerFrame;var scale=role.transform.localScale;
        bool nativeRight=role.dataConfig.data.TryGetValue("Animation",out var originalPath)&&role.TryGetAnimationConfig(originalPath+"/Idle")!="Left";
        var appliedScale=new Vector3(nativeRight==idle.FacesRight?scale.x:-scale.x,scale.y,scale.z);
        var undoGeometry=InstallSkinGeometry(role,basis[0],held[0],image);
        float elapsed=role.animationTimeCounter;int index=RoleIndex?.GetValue(role) is int i?i:0;
        RoleIndex?.SetValue(role,0);role.animationTimeCounter=0;b.LastIdle=idle.Loop?null:held;
        Frames.SetValue(role,held);role.animationPerFrame=(float)idle.FrameSeconds;role.transform.localScale=appliedScale;Write(held[0]);
        b.Restore=()=>{
            if(role==null)return;
            b.LastIdle=null;
            if(ReferenceEquals(Frames.GetValue(role),held)){Frames.SetValue(role,basis);RoleIndex?.SetValue(role,index);role.animationTimeCounter=elapsed;}
            if(role.animationPerFrame==(float)idle.FrameSeconds)role.animationPerFrame=speed;
            var currentScale=role.transform.localScale;if(currentScale.x==appliedScale.x){currentScale.x=scale.x;role.transform.localScale=currentScale;}
            if(held.Any(s=>s==Read()))Write(prior);
            undoGeometry();
        };
        return true;
    }
    private sealed class FightSkin
    {
        internal ScopeRef Scope;internal FightManager Fight=null!;internal StatusManager Body=null!;internal FightObject Actor=null!;internal DataConfig Career=null!;
        internal string Subject="",Lease="",Key="";
        internal Dictionary<IStatusManager.AnimatedState,Sprite[]> Originals=null!;
        internal Dictionary<IStatusManager.AnimatedState,Sprite[]>? Applied;
        internal readonly Dictionary<IStatusManager.AnimatedState,Sprite[]> Written=new();
        internal readonly Dictionary<IStatusManager.AnimatedState,IRole.AnimationConfig> Settings=new();
        internal Sprite? Initial;
        internal ResourceLease<Sprite>? First;
        internal MediaService.RoleSet? Plan;
        internal long Revision;
        internal object Epoch=null!;
        internal void Bind(IStatusManager.AnimatedState state,RoleAnimationTrack track,Sprite[] frames)
        {
            Applied![state]=Written[state]=frames;
            Settings[state]=new IRole.AnimationConfig{AnimationPerFrame=(float)track.FrameSeconds,
                isLoop=track.Loop,Direction=track.FacesRight?"Right":"Left"};
        }
        internal bool LocalCostume;
        internal long BuffRevision=-1;
        internal Sprite[]? SuspendedIdle;
    }
    private readonly Dictionary<StatusManager,FightSkin> fightSkins=new();
    private FightSkin? skillPose;
    private const float SkillPoseSeconds=.8f;
    private float poseUntil;
    internal static bool SkillPoseActive(IStatusManager.AnimatedState action,IStatusManager.State state,float remaining)=>
        action==IStatusManager.AnimatedState.Idle&&state!=IStatusManager.State.Dead&&remaining>0;

    // FightUI skips the attack/skill animation when the caster is the only target. Hold the confirmed
    // pose using this binding's own idle slots. Leave combat state, targeting, effects and the animation clock alone.
    private void ShowConfirmedPose(ScopeRef scope)
    {
        const IStatusManager.AnimatedState idle=IStatusManager.AnimatedState.Idle,skill=IStatusManager.AnimatedState.Skill;
        if(FightPlayer.Instance?.Status is not StatusManager body||!fightSkins.TryGetValue(body,out var skin)||
            !skin.LocalCostume||!skin.Scope.Equals(scope)||!SameFightSkin(skin)||
            !SkillPoseActive(body.animatedState,body.state,SkillPoseSeconds)||skin.Applied==null||!ReferenceEquals(skin.Actor.AnimatedStateSprites,skin.Applied)||
            !skin.Written.TryGetValue(skill,out var pose)||pose.Length!=1||
            !skin.Applied.TryGetValue(skill,out var active)||!ReferenceEquals(active,pose)||
            !skin.Written.TryGetValue(idle,out var cycle)||!skin.Applied.TryGetValue(idle,out var shown)||!ReferenceEquals(shown,cycle)||
            GameRuntimeData.Instance?.settingTable.GetValue("低配模式")!="关闭")return;
        float until=Time.time+GameSpeed.Duration(SkillPoseSeconds);
        if(skillPose!=skin)
        {
            EndSkillPose();
            var still=Enumerable.Repeat(pose[0],cycle.Length).ToArray();
            skin.SuspendedIdle=cycle;
            skin.Written[idle]=skin.Applied[idle]=still;
            skillPose=skin;
        }
        poseUntil=until;
    }

    private void EndSkillPose()
    {
        if(skillPose is not {} skin)return;
        skillPose=null;
        const IStatusManager.AnimatedState idle=IStatusManager.AnimatedState.Idle;
        if(skin.SuspendedIdle is {} cycle&&skin.Applied!=null&&skin.Applied.TryGetValue(idle,out var current)&&
            ReferenceEquals(current,skin.Written[idle]))skin.Written[idle]=skin.Applied[idle]=cycle;
        skin.SuspendedIdle=null;
    }
    private static void BeforeFightSkin(StatusManager __instance)=>Guard(h=>h.DropFightSkin(__instance));
    private static void SkinActionConfig(IRole __instance,IStatusManager.AnimatedState __0,ref IRole.AnimationConfig __result)
    {
        if(__instance is FightObject a&&a.Status is StatusManager body&&current?.fightSkins.TryGetValue(body,out var skin)==true&&
            ReferenceEquals(a,skin.Actor)&&ReferenceEquals(a.AnimatedStateSprites,skin.Applied)&&skin.Written.TryGetValue(__0,out var installed)&&
            a.AnimatedStateSprites.TryGetValue(__0,out var used)&&ReferenceEquals(installed,used)&&skin.Settings.TryGetValue(__0,out var config))__result=config;
    }
    private static DataConfig? FightSkinCareer(FightManager fight,StatusManager body)
    {
        if(body.fatherObject is FightPlayer&&ReferenceEquals(FightPlayer.Instance?.Status,body)&&RoleTable.Instance?.Id==body.InstanceId)return RoleTable.Instance.Career;
        return body.fatherObject is OtherPlayer?fight.roleQueue?.FirstOrDefault(s=>s.InstanceId==body.InstanceId)?.career:null;
    }
    // FightInit.RpcLoadRoles has registered this exact body, but has not measured its feet or
    // reflection yet. Fight_Start (and its Battle scope) only follow the room's ready handshake.
    private static void BeforeFirstBounds(FightObject __instance,ref Sprite? __0,bool __1)
    {
        if(__0!=null||!__1||__instance is not (FightPlayer or OtherPlayer))return;
        Sprite? first=null;
        Guard(h=>first=h.FirstBattleFrame(__instance));
        if(first!=null)__0=first;
    }

    private string FightSkinKey(IEnumerable<MediaService.Asset> choices)=>
        string.Join("\n",choices.Select(media.ScenerySignature));

    private bool RetainFightSkin(FightSkin skin,ScopeRef scope,string key,MediaService.Asset[] options)
    {
        if(skin.Key!=key||!ReferenceEquals(skin.Applied??skin.Originals,skin.Actor.AnimatedStateSprites))return false;
        if(skin.Revision==media.SceneryResourceRevision&&skin.Scope.Equals(scope))return true;
        // A room catalog change may be unrelated to this actor. Revalidate the actual frame
        // references before transferring either an in-flight or an already playing track.
        if(skin.Plan is not {} plan||options.FirstOrDefault(a=>a.Id==plan.Portrait.Id) is not {} selected)return false;
        var verified=media.RoleFrames(scope,selected,skin.Lease.Length==0?"Idle":null);
        if(!verified.IsSuccess||!plan.SameFrames(verified.Value))return false;
        skin.Scope=scope;
        skin.Revision=media.SceneryResourceRevision;
        return true;
    }

    private FightSkin NewFightSkin(ScopeRef scope,FightManager fight,StatusManager body,FightObject actor,
        DataConfig career,string subject,string key)=>new()
    {
        Scope=scope,Fight=fight,Epoch=fight.roleQueue,Body=body,Actor=actor,Career=career,
        Subject=subject,Originals=actor.AnimatedStateSprites,Key=key,Revision=media.SceneryResourceRevision
    };

    private void ShowFormIdle(StatusManager body)
    {
        if(body==null||FightUI.IsReset||body.fatherObject is not (FightPlayer or OtherPlayer)||
            !(battle.HasValue&&scopes.IsLive(battle.Value)||chestScene?.Bodies.Contains(body)==true))return;
        var actor=body.fatherObject;
        if(FirstBattleFrame(actor,true) is {} idle)actor.InitBound(idle,true);
    }
    private Sprite? FirstBattleFrame(FightObject actor,bool formChanged=false)
    {
        const IStatusManager.AnimatedState idle=IStatusManager.AnimatedState.Idle;
        if(FightManager.Instance is not {} fight||fight.IsFake||!formChanged&&fight.fightType!=FightType.Init||fight.roleQueue==null||
            actor.Status is not StatusManager body||body.animatedState!=idle||!ReferenceEquals(body.fatherObject,actor)||
            !fight.statuses.TryGetValue(actor.InstanceId,out var registered)||!ReferenceEquals(registered,body)||
            actor.AnimatedStateSprites==null||fightSkins.ContainsKey(body)||FightSkinCareer(fight,body) is not {} career||
            !career.data.TryGetValue("Id",out var subject))return null;
        var scope=media.NativeScope();
        var options=media.BattleRoleAssets(scope,body.InstanceId,subject,actor is FightPlayer);
        if(options.Length==0||!media.HasRoleAnimations(options[0]))return null;
        var plan=media.RoleFrames(scope,options[0],"Idle");
        if(!plan.IsSuccess||plan.Value.FirstIdle is not {} frame)return null;
        var renderer=body.transform.Find("body")?.GetComponent<SpriteRenderer>();
        if(renderer==null)return null;
        var hold=NewFightSkin(scope,fight,body,actor,career,subject,FightSkinKey(options));
        try
        {
            hold.Plan=plan.Value;
            hold.First=media.Resources.RoleFrame(frame.Path,frame.Digest);
            var first=hold.First.Value;
            hold.Initial=renderer.sprite;
            hold.Applied=new Dictionary<IStatusManager.AnimatedState,Sprite[]>(hold.Originals);
            hold.Bind(idle,plan.Value.Tracks.First(t=>t.State=="Idle"),new[]{first});
            fightSkins.Add(body,hold);
            actor.AnimatedStateSprites=hold.Applied;
            return first;
        }
        catch(Exception ex)
        {
            fightSkins.Remove(body);
            hold.First?.Dispose();
            Diag.For(log,"presentation.skin-unavailable")?.Write(("option",options[0].Id),("reason",ex.GetBaseException()));
            return null;
        }
    }
    // Fight_Win closes battle rules at ResetStates. The very same actors remain
    // visible until this FightUI closes its chest. Never retain a combat scope.
    private sealed class ChestScene
    {
        internal ScopeRef Adventure;
        internal FightManager Fight=null!;
        internal object Epoch=null!;
        internal FightUI View=null!;
        internal string Profile="";
        internal readonly HashSet<StatusManager> Bodies=new();
    }
    private ChestScene? chestScene;
    private void KeepChestSkins(ScopeChange change)
    {
        ReleaseRoleBuff();
        if(change.Parent is not ScopeRef parent||parent.Kind!=ScopeKind.Adventure||!scopes.IsLive(parent)||
            FightManager.Instance is not {} fight||fight.IsFake||fight.statuses==null||fight.roleQueue==null||FightUI.IsReset||
            UIManager.Instance?.GetUI<FightUI>("FightUI") is not {} view||!view.isActiveAndEnabled||view.chest==null||!view.chest.activeInHierarchy)return;
        var scene=new ChestScene{Adventure=parent,Fight=fight,Epoch=fight.roleQueue,View=view,Profile=profile};
        foreach(var body in fight.statuses.Values)
        {
            if(body==null||body.fatherObject is not (FightPlayer or OtherPlayer)||!body.gameObject.activeInHierarchy)continue;
            scene.Bodies.Add(body);
            if(fightSkins.TryGetValue(body,out var skin)&&skin.Scope.Equals(change.Scope))
            {
                skin.Scope=parent;
                skin.Revision=-1; // Recheck the selected frames against the adventure on the next refresh.
            }
        }
        chestScene=scene;
        // Form restoration can run from the scope release callback before the
        // close notification. Supply the selected idle before the next render.
        foreach(var body in scene.Bodies)
            if(!fightSkins.ContainsKey(body))Guard(h=>h.ShowFormIdle(body));
    }
    private bool ShowingChest(ChestScene scene)=>!battle.HasValue&&scopes.IsLive(scene.Adventure)&&scene.Profile==profile&&
        scene.Fight!=null&&ReferenceEquals(FightManager.Instance,scene.Fight)&&ReferenceEquals(scene.Epoch,scene.Fight.roleQueue)&&
        !FightUI.IsReset&&scene.View!=null&&scene.View.isActiveAndEnabled&&scene.View.chest!=null&&scene.View.chest.activeInHierarchy&&
        ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),scene.View);
    private bool SameFightSkin(FightSkin s)
        =>scopes.IsLive(s.Scope)&&owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&s.Fight!=null&&
            ReferenceEquals(FightManager.Instance,s.Fight)&&ReferenceEquals(s.Epoch,s.Fight.roleQueue)&&
            (s.Scope.Kind==ScopeKind.Battle?battle.Equals(s.Scope):battle.HasValue||s.Fight.fightType is FightType.Init or FightType.Start||
                chestScene is {} scene&&scene.Bodies.Contains(s.Body)&&ShowingChest(scene))&&
            !s.Fight.IsFake&&!FightUI.IsReset&&s.Body!=null&&s.Actor!=null&&s.Body.gameObject.activeInHierarchy&&
            s.Fight.statuses.TryGetValue(s.Body.InstanceId,out var original)&&ReferenceEquals(s.Body,original)&&ReferenceEquals(s.Body.fatherObject,s.Actor)&&
            ReferenceEquals(s.Actor.Status,s.Body)&&ReferenceEquals(FightSkinCareer(s.Fight,s.Body),s.Career);
    private readonly Dictionary<(ScopeRef,string),(string Key,MediaService.Asset[] Options)> fightSkinChoices=new();
    private long fightSkinResource=-1;
    private void RefreshBattleSkins(bool changed)
    {
        if(chestScene is {} scene&&!ShowingChest(scene))
        {
            chestScene=null;
            media.EndChestSkin(scene.Adventure);
            foreach(var body in scene.Bodies)DropFightSkin(body);
        }
        if(changed||fightSkinResource!=media.SceneryResourceRevision){fightSkinChoices.Clear();fightSkinResource=media.SceneryResourceRevision;}
        foreach(var s in fightSkins.Values.ToArray())if(!SameFightSkin(s))DropFightSkin(s.Body);
        if(FightUI.IsReset||FightManager.Instance is not FightManager fight||fight.IsFake||fight.statuses==null||
            !battle.HasValue&&fight.fightType!=FightType.Init&&chestScene==null)return;
        var scope=battle??chestScene?.Adventure??media.NativeScope();
        if(!scopes.IsLive(scope))return;
        if(!media.PersonalSlotEnabled(scope,PresentationSlot.RoleSkin))
        {
            if(battle.HasValue)animateOpeningBuff=false;
            foreach(var body in fightSkins.Keys.ToArray())DropFightSkin(body);
            if(battle.HasValue||chestScene!=null)media.SyncLocalRoleSkin(scope,"");
            return;
        }
        bool syncedSelf=false;
        foreach(var body in fight.statuses.Values.ToArray())
        {
            if(body==null||chestScene!=null&&!chestScene.Bodies.Contains(body)||!body.gameObject.activeInHierarchy||body.fatherObject is not FightObject actor||!ReferenceEquals(actor.Status,body)||
                FightSkinCareer(fight,body) is not DataConfig career||!career.data.TryGetValue("Id",out string subject)||actor.AnimatedStateSprites==null)continue;
            bool isLocal=body.fatherObject is FightPlayer&&ReferenceEquals(FightPlayer.Instance?.Status,body)&&RoleTable.Instance?.Id==body.InstanceId;
            if(!isLocal)media.SetKnownMemberCareer(body.InstanceId,subject);
            else syncedSelf=true;
            MediaService.Asset[] ResolveForUnit(ScopeRef at)=>media.BattleRoleAssets(at,body.InstanceId,subject,isLocal);
            string cacheSubject=(isLocal?"self:":"peer:"+body.InstanceId+":")+subject;
            if(!fightSkinChoices.TryGetValue((scope,cacheSubject),out var picked))
            {
                var items=ResolveForUnit(scope);
                fightSkinChoices[(scope,cacheSubject)]=picked=(FightSkinKey(items),items);
            }
            var options=picked.Options;
            if(isLocal&&battle.HasValue&&(options.Length==0||!media.LocalCostume(options[0])))animateOpeningBuff=false;
            if(isLocal&&(battle.HasValue||chestScene!=null))media.SyncLocalRoleSkin(scope,subject,options);
            if(options.Length==0||!media.HasRoleAnimations(options[0])){DropFightSkin(body);continue;}
            string key=picked.Key;
            FightSkin hold;
            if(fightSkins.TryGetValue(body,out var existing)&&RetainFightSkin(existing,scope,key,options))
            {
                if(isLocal)WatchRoleBuff(existing);
                if(existing.Lease.Length!=0||existing.First==null&&!changed)continue;
                hold=existing;
            }
            else
            {
                DropFightSkin(body);
                hold=NewFightSkin(scope,fight,body,actor,career,subject,key);
                fightSkins.Add(body,hold);
            }
            void Prepare(int index)
            {
                if(index==options.Length)
                {
                    if(hold.First!=null)RestoreFightFrames(hold);
                    media.Actual(hold.Scope,PresentationSlot.RoleSkin,subject,"动作帧不可用，使用原生动作。");
                    return;
                }
                var option=options[index];if(!media.HasRoleAnimations(option)){Prepare(index+1);return;}
                string attempt=hold.Lease="role-skin/"+Guid.NewGuid().ToString("N");
                LoadSkin(hold.Scope,option,attempt,null,()=>hold.Lease==attempt&&fightSkins.TryGetValue(body,out var active)&&ReferenceEquals(active,hold)&&SameFightSkin(hold)&&
                    ReferenceEquals(actor.AnimatedStateSprites,hold.Applied??hold.Originals),set=>{
                        var live=battle??media.NativeScope();
                        var actual=ResolveForUnit(live);
                        if(!RetainFightSkin(hold,live,FightSkinKey(actual),actual)){DropFightSkin(body);RefreshBindings(MediaRefresh.Roles);return;}
                        if(set==null){hold.Lease="";player.Stop(attempt);Prepare(index+1);return;}
                        var renderer=body.transform.Find("body")?.GetComponent<SpriteRenderer>();if(renderer==null){DropFightSkin(body);return;}
                        if(hold.First==null)hold.Initial=renderer.sprite;
                        hold.LocalCostume=media.LocalCostume(option);
                        hold.Applied=new Dictionary<IStatusManager.AnimatedState,Sprite[]>(hold.Originals);
                        hold.Written.Clear();hold.Settings.Clear();
                        foreach(var track in set.Tracks)
                            if(set.Sprites.TryGetValue(track.State,out var frames)&&Enum.TryParse<IStatusManager.AnimatedState>(track.State,false,out var state))
                                hold.Bind(state,track,frames);
                        actor.AnimatedStateSprites=hold.Applied;
                        if(hold.Applied.TryGetValue(body.animatedState,out var activeFrames)&&activeFrames.Length>0)
                        {
                            var frame=activeFrames[Math.Min(Math.Max(0,actor.AnimationData.index),activeFrames.Length-1)];
                            if(renderer.sprite!=frame)actor.InitBound(frame,true);
                        }
                        hold.First?.Dispose();hold.First=null;
                        if(isLocal)WatchRoleBuff(hold);
                        media.Actual(hold.Scope,PresentationSlot.RoleSkin,subject,option.Id+" · "+option.Version);
                    },hold);
            }
            Prepare(0);
        }
        if(!syncedSelf&&(battle.HasValue||chestScene!=null))media.SyncLocalRoleSkin(scope,"");
    }
    private void DropFightSkin(StatusManager body)
    {
        if(!fightSkins.TryGetValue(body,out var s))return;fightSkins.Remove(body);
        try{RestoreFightFrames(s);}
        finally{if(s.Lease.Length!=0)player.Stop(s.Lease);}
    }
    private void RestoreFightFrames(FightSkin s)
    {
        if(buffView?.Skin==s)ReleaseRoleBuff();
        try{RestoreOwnedSprites(s);}
        finally
        {
            var first=s.First;
            s.First=null;s.Applied=null;s.Plan=null;s.Written.Clear();s.Settings.Clear();
            first?.Dispose();
        }
    }
    private void RestoreOwnedSprites(FightSkin s)
    {
        if(s==skillPose)EndSkillPose();
        if(s.Actor!=null&&s.Body!=null&&s.Applied!=null&&ReferenceEquals(s.Actor.AnimatedStateSprites,s.Applied))
        {
            var renderer=s.Body.transform.Find("body")?.GetComponent<SpriteRenderer>();var shown=renderer!=null?renderer.sprite:null;
            foreach(var key in s.Originals.Keys.ToArray())if(!s.Applied.ContainsKey(key))s.Originals.Remove(key);
            foreach(var entry in s.Applied)
                if(!s.Written.TryGetValue(entry.Key,out var framesWritten)||!ReferenceEquals(framesWritten,entry.Value))s.Originals[entry.Key]=entry.Value;
            s.Actor.AnimatedStateSprites=s.Originals;
            if(shown!=null&&s.Written.Values.Any(batch=>batch.Contains(shown)))
            {
                var basis=s.Originals.TryGetValue(s.Body.animatedState,out var frames)&&frames.Length>0?frames[Math.Min(Math.Max(0,s.Actor.AnimationData.index),frames.Length-1)]:s.Initial;
                // Reopening a fight clears statuses before destroying the previous actors.
                if(basis!=null&&ReferenceEquals(s.Actor.Status,s.Body))s.Actor.InitBound(basis,true);
                else if(renderer!=null)renderer.sprite=basis;
            }
        }
    }
    private void ReleaseBattleSkins(ScopeRef? scope)
    {
        if(scope==null||chestScene?.Adventure.Equals(scope.Value)==true)chestScene=null;
        foreach(var s in fightSkins.Values.Where(s=>scope==null||s.Scope.Equals(scope.Value)).ToArray())DropFightSkin(s.Body);
        foreach(var k in fightSkinChoices.Keys.Where(k=>scope==null||k.Item1.Equals(scope.Value)).ToArray())fightSkinChoices.Remove(k);
    }
}
