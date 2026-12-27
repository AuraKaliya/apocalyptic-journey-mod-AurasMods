using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private static bool ValidRoleAnimations(PresentationDefinition spec,string provider)
    {
        if(spec.LocalArtwork is {} art)
        {
            bool Owned(PublishedResourceRef image)=>Pinned(image)&&image.Id.Provider.Value==provider;
            if(spec.Slot!=PresentationSlot.RoleSkin||spec.Subject=="*"||spec.CareerPortraitOnly||
                spec.SyncPolicy!=PresentationSyncPolicy.Local||spec.AlternativeResources.Count!=0||
                !ResourceId.TryParse(spec.Resource,out var cover)||cover.Provider.Value!=provider||
                !Owned(art.Status)||!Owned(art.Avatar)||!Owned(art.ChoiceIcon)||
                spec.RoleAnimations.Any(t=>t==null||!t.Frames.All(Owned)))return false;
            if(art.BuffAppearance is {} appearance&&(!Id(appearance.Buff)||!Owned(appearance.IdleTransition)||
                !(appearance.EnterSeconds is >=.025 and <=10&&appearance.ExitSeconds is >=.025 and <=10)||
                !spec.RoleAnimations.Any(t=>t.State=="Idle"&&t.Loop)||
                spec.RoleAnimations.SelectMany(t=>t.Frames).Select(f=>f.Sha256).Distinct().Count()!=spec.RoleAnimations.Sum(t=>t.Frames.Count)||
                !ValidVariant(appearance)))return false;

            bool ValidVariant(RoleBuffAppearance rule)
            {
                if(rule.Levels is {} levels)
                    return levels.Count is >=2 and <=120 && levels.SamplesPerLevel is >=1 and <=60 &&
                        levels.RefillSamples is >=1 and <=118 && levels.RefillSeconds is >=.025 and <=10 &&
                        (levels.OpeningSamples==0?levels.OpeningSeconds==0:
                            levels.OpeningSamples is >=1 and <=117 && levels.OpeningSeconds is >=.025 and <=10) &&
                        levels.Count*levels.SamplesPerLevel+levels.RefillSamples+levels.OpeningSamples<=120 &&
                        spec.RoleAnimations.Sum(t=>t.Frames.Count)<=128;
                return rule.Poses.Count==spec.RoleAnimations.Count-1&&
                    spec.RoleAnimations.All(t=>t.State=="Idle"||t.Frames.Count==1&&
                        rule.Poses.TryGetValue(t.State,out var frame)&&Owned(frame));
            }
        }
        if(spec.CareerPortraitOnly)return spec.Slot==PresentationSlot.RoleSkin&&spec.Subject!="*"&&
            spec.SyncPolicy==PresentationSyncPolicy.Local&&spec.RoleAnimations.Count==0&&
            spec.AlternativeResources.Count==0&&ResourceId.TryParse(spec.Resource,out _);
        var tracks=spec.RoleAnimations;if(tracks.Count==0)return true;
        return spec.Slot==PresentationSlot.RoleSkin&&tracks.Count<=32&&spec.AlternativeResources.Count==0&&
            tracks.All(t=>t!=null&&Id(t.State)&&t.Frames.Count is >0 and <=128&&t.FrameSeconds>=.025&&t.FrameSeconds<=10&&
                t.Frames.All(f=>f.Version!=null&&Address(f.Id.ToString())&&f.Sha256?.Length==64&&f.Sha256.All(Uri.IsHexDigit)))&&
            tracks.Select(t=>t.State).Distinct(StringComparer.Ordinal).Count()==tracks.Count&&tracks.Any(t=>t.State=="Idle")&&tracks.Sum(t=>t.Frames.Count)<=512;
    }
    internal bool HasRoleAnimations(Asset option)=>option.Picture?.Actions.Count>0||definitions.TryGetValue(option.Id,out var d)&&d.Spec.RoleAnimations.Count!=0;

    internal sealed class BuffFramePlan
    {
        internal RoleBuffAppearance Rule=null!;
        internal string File="";
        internal readonly Dictionary<string,Asset> Poses=new(StringComparer.Ordinal);
    }

    // Called for the already selected local skin only. A partial variant never
    // removes its normal tracks, or makes its private files wardrobe choices.
    internal BuffFramePlan? BuffFrames(ScopeRef scope,RoleSet selected,string subject)
    {
        var cover=selected.Portrait;
        if(scope.Kind!=ScopeKind.Battle||!scopes.IsLive(scope)||!owner.HasLocalPlayer||
            !definitions.TryGetValue(cover.Id,out var decl)||decl.Spec.LocalArtwork?.BuffAppearance is not {} rule||
            CostumeIdentity(decl,subject)?.Identity!=cover.Identity||!selected.SameTracks(decl.Spec.RoleAnimations))return null;
        var reference=rule.IdleTransition;
        var item=content.GetPublishedResource(owner,reference.Id.ToString(),scope);
        if(item==null||!item.Identity.Equals(reference)||item.Descriptor.Kind!=ResourceKind.Other||
            !item.Descriptor.Usages.Any(u=>u.Use==ResourceUse.RoleFrameTransition&&u.Subject==subject&&u.Visibility==ResourceVisibility.Internal))return null;
        var file=content.ResourceStore.PresentationFile(item);
        if(!file.IsSuccess)return null;
        var plan=new BuffFramePlan{Rule=rule,File=file.Value};
        foreach(var pose in rule.Poses)
        {
            var asset=LocalImage(scope,cover,subject,ResourceUse.RoleAnimationFrame,pose.Value);
            if(asset==null)return null;
            plan.Poses.Add(pose.Key,asset);
        }
        return plan;
    }
    internal Asset[] BattleRoleAssets(ScopeRef scope,string member,string subject,bool local)
    {
        if(!owner.HasLocalPlayer||!scopes.IsLive(scope)||string.IsNullOrEmpty(member)||
            local!=(member==owner.LocalPlayer.Id))return Array.Empty<Asset>();
        if(!local)return IsConnectedRoom?RemoteRoleSkin(scope,member,subject):Array.Empty<Asset>();
        return ResolveOutfit(scope,new CharacterAppearance(subject,ResourceUse.BattlePortrait,AppearanceMotion.Frames)).Choices;
    }

    internal sealed class RoleSet
    {
        internal Asset Portrait=null!;
        internal IReadOnlyList<RoleAnimationTrack> Tracks=null!;
        internal readonly Dictionary<PublishedResourceRef,Asset> Frames=new();
        internal readonly Dictionary<string,Sprite[]> Sprites=new(StringComparer.Ordinal);
        internal Asset? FirstIdle=>Tracks.FirstOrDefault(t=>t.State=="Idle") is {} idle?Frames[idle.Frames[0]]:null;

        // A failed decoder affects this playback only. Keep the authorized plan intact for handoff.
        internal IEnumerable<RoleAnimationTrack> Playable(ISet<Asset> missing)=>missing.Count==0?Tracks:
            Tracks.Where(t=>t.Frames.All(f=>!missing.Contains(Frames[f])));

        // Compare two independently authorized plans. The definition alone cannot tell us
        // which of its tracks are complete in the new room or scope.
        internal bool SameFrames(RoleSet other)=>Portrait.Id==other.Portrait.Id&&Portrait.Identity==other.Portrait.Identity&&
            Frames.Count==other.Frames.Count&&SameTracks(other.Tracks);
        internal bool SameTracks(IReadOnlyList<RoleAnimationTrack> other)=>Tracks.Count==other.Count&&
            Tracks.Zip(other,(a,b)=>a.State==b.State&&a.FrameSeconds==b.FrameSeconds&&
                a.Loop==b.Loop&&a.FacesRight==b.FacesRight&&a.Frames.SequenceEqual(b.Frames)).All(same=>same);
    }
    // Only a complete track may replace that native state. Keep independent states usable on partial installs.
    private Result<RoleSet> LocalRoleFrames(ScopeRef scope,Asset primary,Declaration decl,string? state)
    {
        var spec=decl.Spec;
        if(CostumeIdentity(decl,spec.Subject) is not {} current||current.Identity!=primary.Identity)
            return Fail<RoleSet>(CoreErrorCode.SourceUnavailable,"这套本地皮肤的声明已变化。");
        var tracks=new List<RoleAnimationTrack>();
        var plan=new RoleSet{Portrait=primary,Tracks=tracks.AsReadOnly()};
        foreach(var track in spec.RoleAnimations)
        {
            if(state!=null&&track.State!=state)continue;
            var frames=new Dictionary<PublishedResourceRef,Asset>();
            foreach(var id in track.Frames.Distinct())
            {
                if(plan.Frames.ContainsKey(id))continue;
                var frame=LocalImage(scope,primary,spec.Subject,ResourceUse.RoleAnimationFrame,id);
                if(frame==null)break;
                frames[id]=frame;
            }
            if(!track.Frames.All(id=>plan.Frames.ContainsKey(id)||frames.ContainsKey(id)))continue;
            foreach(var item in frames)plan.Frames.Add(item.Key,item.Value);
            tracks.Add(track);
        }
        return tracks.Count==0?Fail<RoleSet>(CoreErrorCode.SourceUnavailable,"缺少指定的本地角色动作帧。"):Result<RoleSet>.Success(plan);
    }

    internal Result<RoleSet> RoleFrames(ScopeRef scope,Asset primary,string? state=null)
    {
        if(primary.Picture is {} entry&&entry.Actions.Count>0&&content.Pictures is {} library&&owner.HasLocalPlayer&&
            library.List(owner.LocalPlayer.Id).Contains(entry)&&library.Available(owner.LocalPlayer.Id,entry))
        {
            var set=new RoleSet{Portrait=primary,Tracks=entry.Tracks()};
            foreach(var frame in set.Tracks.SelectMany(t=>t.Frames).Distinct())
                set.Frames[frame]=new Asset{Id=primary.Id,Resource=frame.Id.ToString(),Version=primary.Version,Digest=frame.Sha256,
                    Path=library.FileFor(owner.LocalPlayer.Id,frame.Sha256),Kind=nameof(ResourceKind.Image)};
            return Result<RoleSet>.Success(set);
        }
        if(!definitions.TryGetValue(primary.Id,out var decl)||decl.Spec.RoleAnimations.Count==0)return Fail<RoleSet>(CoreErrorCode.SourceUnavailable,"缺少该角色的动作帧声明。");
        if(decl.Spec.LocalArtwork!=null)return LocalRoleFrames(scope,primary,decl,state);
        var root=content.GetPublishedResource(owner,primary.Resource,scope);
        if(root==null||root.Identity.Sha256!=primary.Digest||root.Identity.Version.ToString()!=primary.Version)return Fail<RoleSet>(CoreErrorCode.SourceUnavailable,"角色皮肤预览原件已换版。");
        var refs=new HashSet<PublishedResourceRef>(root.Descriptor.Dependencies);
        var plan=new RoleSet{Portrait=primary,Tracks=decl.Spec.RoleAnimations};
        foreach(var id in plan.Tracks.SelectMany(t=>t.Frames).Distinct())
        {
            if(!refs.Contains(id))return Fail<RoleSet>(CoreErrorCode.SourceUnavailable,"动作帧未列入这份皮肤的发布依赖。");
            var item=content.ResourceStore.Dependency(id);
            if(!item.IsSuccess||item.Value.Descriptor.Kind!=ResourceKind.Image)return Fail<RoleSet>(CoreErrorCode.SourceUnavailable,"缺少指定版本的角色动作帧。");
            var file=content.ResourceStore.PresentationFile(item.Value);if(!file.IsSuccess)return Result<RoleSet>.Failure(file.Error);
            plan.Frames[id]=new Asset{Id=primary.Id,Resource=id.Id.ToString(),Kind=nameof(ResourceKind.Image),Version=id.Version.ToString(),Digest=id.Sha256,Path=file.Value,Seconds=primary.Seconds};
        }
        return Result<RoleSet>.Success(plan);
    }
}
