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

    private void LoadSkin(ScopeRef scope,MediaService.Asset primary,string lease,string? state,Func<bool> alive,Action<MediaService.RoleSet?> ready)
    {
        var result=media.RoleFrames(scope,primary,state);
        if(!result.IsSuccess){Diag.For(log, "presentation.skin-unavailable")?.Write(("option", primary.Id), ("reason", result.Error.Message));ready(null);return;}
        var set=result.Value;var images=set.Frames.Values.ToArray();int remaining=images.Length;bool failed=false;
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
                if(missing.Count>0)set.Tracks=set.Tracks.Where(t=>t.Frames.All(f=>!missing.Contains(set.Frames[f]))).ToArray();
                if(set.Tracks.Count==0){ready(null);return;}
                foreach(var t in set.Tracks)set.Sprites[t.State]=t.Frames.Select(id=>player.SpriteFor(set.Frames[id])!).ToArray();
                ready(set);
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
        internal bool LocalCostume;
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
    private bool SameFightSkin(FightSkin s)
        =>battle.Equals(s.Scope)&&scopes.IsLive(s.Scope)&&owner.HasLocalPlayer&&profile==owner.LocalPlayer.Id&&ReferenceEquals(FightManager.Instance,s.Fight)&&
            !s.Fight.IsFake&&!FightUI.IsReset&&s.Body!=null&&s.Actor!=null&&s.Body.gameObject.activeInHierarchy&&
            s.Fight.statuses.TryGetValue(s.Body.InstanceId,out var original)&&ReferenceEquals(s.Body,original)&&ReferenceEquals(s.Body.fatherObject,s.Actor)&&
            ReferenceEquals(s.Actor.Status,s.Body)&&ReferenceEquals(FightSkinCareer(s.Fight,s.Body),s.Career);
    private readonly Dictionary<(ScopeRef,string),(string Key,MediaService.Asset[] Options)> fightSkinChoices=new();
    private long fightSkinResource=-1;
    private void RefreshBattleSkins(bool changed)
    {
        if(changed||fightSkinResource!=media.SceneryResourceRevision){fightSkinChoices.Clear();fightSkinResource=media.SceneryResourceRevision;}
        foreach(var s in fightSkins.Values.ToArray())if(!SameFightSkin(s))DropFightSkin(s.Body);
        if(battle is not ScopeRef scope||!scopes.IsLive(scope)||FightUI.IsReset||FightManager.Instance is not FightManager fight||fight.IsFake||fight.statuses==null)return;
        if(!media.PersonalSlotEnabled(scope,PresentationSlot.RoleSkin))
        {
            foreach(var body in fightSkins.Keys.ToArray())DropFightSkin(body);
            media.SyncLocalRoleSkin(scope,"");
            return;
        }
        bool syncedSelf=false;
        foreach(var body in fight.statuses.Values.ToArray())
        {
            if(body==null||!body.gameObject.activeInHierarchy||body.fatherObject is not FightObject actor||!ReferenceEquals(actor.Status,body)||
                FightSkinCareer(fight,body) is not DataConfig career||!career.data.TryGetValue("Id",out string subject)||actor.AnimatedStateSprites==null)continue;
            bool isLocal=body.fatherObject is FightPlayer&&ReferenceEquals(FightPlayer.Instance?.Status,body)&&RoleTable.Instance?.Id==body.InstanceId;
            if(!isLocal)media.SetKnownMemberCareer(body.InstanceId,subject);
            else syncedSelf=true;
            MediaService.Asset[] ResolveForUnit()=>isLocal
                ?media.ResolveOutfit(scope,new CharacterAppearance(subject,ResourceUse.BattlePortrait,AppearanceMotion.Frames)).Choices
                :media.IsConnectedRoom?media.RemoteRoleSkin(scope,body.InstanceId,subject):Array.Empty<MediaService.Asset>();
            string cacheSubject=(isLocal?"self:":"peer:"+body.InstanceId+":")+subject;
            if(!fightSkinChoices.TryGetValue((scope,cacheSubject),out var picked))
            {
                var items=ResolveForUnit();
                fightSkinChoices[(scope,cacheSubject)]=picked=(fightSkinResource+"/"+string.Join("\n",items.Select(media.ScenerySignature)),items);
            }
            var options=picked.Options;
            if(isLocal)media.SyncLocalRoleSkin(scope,subject,options);
            if(options.Length==0||!media.HasRoleAnimations(options[0])){DropFightSkin(body);continue;}
            string key=picked.Key;
            // Retain a failed attempt only for this binding and revision, without a sprite lease.
            if(fightSkins.TryGetValue(body,out var currentSkin)&&currentSkin.Key==key&&
                (currentSkin.Lease.Length!=0||!changed&&ReferenceEquals(currentSkin.Originals,actor.AnimatedStateSprites)))continue;
            DropFightSkin(body);
            var hold=new FightSkin{Scope=scope,Fight=fight,Body=body,Actor=actor,Career=career,Subject=subject,Originals=actor.AnimatedStateSprites,
                Key=key};fightSkins.Add(body,hold);
            void Prepare(int index)
            {
                if(index==options.Length){media.Actual(scope,PresentationSlot.RoleSkin,subject,"动作帧不可用，使用原生动作。");return;}
                var option=options[index];if(!media.HasRoleAnimations(option)){Prepare(index+1);return;}
                string attempt=hold.Lease="role-skin/"+Guid.NewGuid().ToString("N");
                LoadSkin(scope,option,attempt,null,()=>hold.Lease==attempt&&fightSkins.TryGetValue(body,out var active)&&ReferenceEquals(active,hold)&&SameFightSkin(hold)&&
                    ReferenceEquals(actor.AnimatedStateSprites,hold.Originals),set=>{
                        var now=ResolveForUnit();
                        string actual=media.SceneryResourceRevision+"/"+string.Join("\n",now.Select(media.ScenerySignature));
                        if(!string.Equals(actual,hold.Key,StringComparison.Ordinal)){DropFightSkin(body);RefreshBindings(MediaRefresh.Roles);return;}
                        if(set==null){hold.Lease="";player.Stop(attempt);Prepare(index+1);return;}
                        var next=new Dictionary<IStatusManager.AnimatedState,Sprite[]>(hold.Originals);
                        foreach(var track in set.Tracks)
                        {
                            if(!Enum.TryParse<IStatusManager.AnimatedState>(track.State,false,out var state))continue;
                            next[state]=hold.Written[state]=set.Sprites[track.State];hold.Settings[state]=new IRole.AnimationConfig{AnimationPerFrame=(float)track.FrameSeconds,
                                isLoop=track.Loop,Direction=track.FacesRight?"Right":"Left"};
                        }
                        var renderer=body.transform.Find("body")?.GetComponent<SpriteRenderer>();if(renderer==null){DropFightSkin(body);return;}
                        hold.LocalCostume=media.LocalCostume(option);
                        hold.Initial=renderer.sprite;hold.Applied=next;actor.AnimatedStateSprites=next;
                        if(next.TryGetValue(body.animatedState,out var activeFrames)&&activeFrames.Length>0)
                            actor.InitBound(activeFrames[Math.Min(Math.Max(0,actor.AnimationData.index),activeFrames.Length-1)],true);
                        media.Actual(scope,PresentationSlot.RoleSkin,subject,option.Id+" · "+option.Version);
                    });
            }
            Prepare(0);
        }
        if(!syncedSelf)media.SyncLocalRoleSkin(scope,"");
    }
    private void DropFightSkin(StatusManager body)
    {
        if(!fightSkins.TryGetValue(body,out var s))return;fightSkins.Remove(body);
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
                if(basis!=null)s.Actor.InitBound(basis,true);
            }
        }
        if(s.Lease.Length!=0)player.Stop(s.Lease);
    }
    private void ReleaseBattleSkins(ScopeRef? scope)
    {
        foreach(var s in fightSkins.Values.Where(s=>scope==null||s.Scope.Equals(scope.Value)).ToArray())DropFightSkin(s.Body);
        foreach(var k in fightSkinChoices.Keys.Where(k=>scope==null||k.Item1.Equals(scope.Value)).ToArray())fightSkinChoices.Remove(k);
    }
}
