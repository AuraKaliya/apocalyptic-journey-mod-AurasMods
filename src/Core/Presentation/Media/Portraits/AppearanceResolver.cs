using System;
using Aura.Core.Content.Catalog;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private sealed partial class Api : ICharacterAppearanceApi
    {
        public Result<ResolvedAppearance> ResolveAppearance(ScopeRef scope,CharacterAppearance request)
            =>world.ResolveAppearance(actor,scope,request);
    }

    // Native bindings retain the entire ordered list for asynchronous fallback and handover checks.
    internal readonly struct Outfit
    {
        internal readonly Asset[] Choices;
        private readonly MediaService media;
        private readonly CharacterAppearance request;
        internal Outfit(MediaService media,ScopeRef scope,CharacterAppearance request,Asset[] choices)
        {
            this.media=media;
            this.request=request;
            if(request.Use==ResourceUse.CareerPortrait||choices.Length==0){Choices=choices;return;}
            // A local outfit owns each use separately. Never paint its wide cover into a sprite slot.
            if(media.LocalCostume(choices[0]))
            {
                var image=media.ProjectCostume(scope,request,choices[0]);
                Choices=image==null?Array.Empty<Asset>():new[]{image};
                return;
            }
            Choices=request.Use is ResourceUse.Avatar or ResourceUse.ChoiceIcon?Array.Empty<Asset>():
                choices.Any(media.LocalCostume)?choices.Where(a=>!media.LocalCostume(a)).ToArray():choices;
        }
        internal PortraitRule? Portrait(int index,out bool animated)
        {
            animated=false;
            if(request.Use!=ResourceUse.CareerPortrait)return null;
            var rule=media.PortraitFor(request.Subject,index<Choices.Length?Choices[index].Id:null,out var model);
            animated=model && request.Motion==AppearanceMotion.Live2D;
            return rule;
        }
    }

    internal bool LocalCostume(Asset asset)=>definitions.TryGetValue(asset.Id,out var skin)&&skin.Spec.LocalCostume;

    // This is an identity for resolving parts, never a drawable asset. Only LocalImage obtains the file.
    private Asset? CostumeIdentity(Declaration declaration,string subject)
    {
        var spec=declaration.Spec;
        if(spec.LocalArtwork==null||spec.Subject!=subject||
            !portraits.TryGetValue((subject,declaration.Id),out var rule)||!rule.Owner.IsActive||
            rule.Spec.Mode!=PortraitMode.Live2D||rule.Spec.Poster.Id.ToString()!=spec.Resource)return null;
        var poster=rule.Spec.Poster;
        return new Asset{Id=declaration.Id,Resource=spec.Resource,Digest=poster.Sha256,
            Version=poster.Version.ToString(),Seconds=spec.Seconds,Kind=nameof(ResourceKind.Image)};
    }

    private Asset? LocalImage(ScopeRef scope,Asset cover,string subject,ResourceUse use,PublishedResourceRef reference)
    {
        var item=content.GetPublishedResource(owner,reference.Id.ToString(),scope);
        if(item==null||!item.Identity.Equals(reference)||item.Descriptor.Kind!=ResourceKind.Image||
            !item.Descriptor.Usages.Any(u=>u.Use==use&&u.Subject==subject&&u.Visibility==ResourceVisibility.Internal))return null;
        var file=content.ResourceStore.PresentationFile(item);
        return file.IsSuccess?new Asset{Id=cover.Id,Resource=reference.Id.ToString(),Kind=nameof(ResourceKind.Image),
            Version=reference.Version.ToString(),Digest=reference.Sha256,Path=file.Value,Seconds=cover.Seconds}:null;
    }

    private static bool UsesTracks(CharacterAppearance request)=>request.Use==ResourceUse.BattlePortrait||
        request.Use==ResourceUse.CharacterPortrait&&request.Motion==AppearanceMotion.Frames;

    private Asset? ProjectCostume(ScopeRef scope,CharacterAppearance request,Asset cover)
    {
        if(!definitions.TryGetValue(cover.Id,out var skin)||skin.Spec.LocalArtwork is not {} art||
            request.Subject!=skin.Spec.Subject)return null;
        if(UsesTracks(request))return HasRoleAnimations(cover)?cover:null;
        var reference=request.Use switch
        {
            ResourceUse.Avatar=>art.Avatar, ResourceUse.ChoiceIcon=>art.ChoiceIcon,
            ResourceUse.CharacterPortrait=>art.Status, _=>(PublishedResourceRef?)null
        };
        return reference is {} source?LocalImage(scope,cover,request.Subject,request.Use,source):null;
    }

    internal Outfit ResolveOutfit(ScopeRef scope,CharacterAppearance request)
    {
        var options=!request.Original&&request.Use is ResourceUse.CharacterPortrait or ResourceUse.CareerPortrait or ResourceUse.BattlePortrait or ResourceUse.Avatar or ResourceUse.ChoiceIcon
            ? PersonalAssets(scope,PresentationSlot.RoleSkin,request.Subject,roleParts:request.Use!=ResourceUse.CareerPortrait) : Array.Empty<Asset>();
        return new Outfit(this,scope,request,options);
    }

    private static string[] SpiritFrames(string root,ResourceUse use)=>use==ResourceUse.SpiritAvatar
        ?new[]{root+"/Dict",root+"/Idle"}:new[]{root+"/Idle",root+"/Dict"};

    internal Result<ResolvedAppearance> ResolveAppearance(SessionAccess reader,ScopeRef scope,CharacterAppearance request)
    {
        var read=reader.CheckRead(scope);
        if(!read.IsSuccess)return Result<ResolvedAppearance>.Failure(read.Error);
        if(request==null || !Name(request.Subject,160) || request.Subject.Contains("*") ||
           !Enum.IsDefined(typeof(AppearanceMotion),request.Motion))
            return Fail<ResolvedAppearance>(CoreErrorCode.InvalidInput,"形象对象或表现方式无效。");
        var subject=request.Subject;
        bool spirit=request.Use is ResourceUse.SpiritAvatar or ResourceUse.SpiritPortrait;
        bool familiar=request.Use is ResourceUse.FamiliarAvatar or ResourceUse.FamiliarPortrait;
        bool explicitSkin=request.Use==ResourceUse.RoleSkin && request.Published.HasValue;
        if(!spirit && !familiar && !explicitSkin && request.Use is not (ResourceUse.Avatar or ResourceUse.ChoiceIcon or
            ResourceUse.CharacterPortrait or ResourceUse.CareerPortrait or ResourceUse.ArchivePortrait or
            ResourceUse.BattlePortrait or ResourceUse.DialoguePortrait))
            return Fail<ResolvedAppearance>(CoreErrorCode.InvalidInput,"此用途不属于角色形象。");

        // A declared archive image must still be the active release. Never substitute a personal skin or a
        // different kind of image when a pinned resource disappears or changes purpose.
        if(request.Published is {} pinned)
        {
            var current=content.GetPublishedResource(reader,pinned.Id.ToString(),scope);
            if(current==null || !current.Identity.Equals(pinned) || !ResourceTarget.Accepts(request.Use,current.Descriptor.Kind) ||
                !current.Descriptor.HasUsage(request.Use,subject))
                return Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"指定形象的版本、用途或对象不匹配。");
            var imageId=pinned.Id.ToString();
            return Result<ResolvedAppearance>.Success(new ResolvedAppearance(request,imageId,
                skin:explicitSkin || current.Descriptor.Kind==ResourceKind.Skin?imageId:null));
        }

        if(spirit)
        {
            string? folder=request.Animation?.TrimEnd('/');
            bool package=folder?.StartsWith("Mods/",StringComparison.Ordinal)==true;
            if(string.IsNullOrWhiteSpace(folder)||package)
            {
                var enemy=content.Bind(reader).ResolveNative(ContentKind.Enemy,subject,scope);
                if(!enemy.IsSuccess||!enemy.Value.IsAvailable||!enemy.Value.Effective.TryGetValue("Animation",out var declared))
                    return Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"没有找到精灵对应的敌人形态。");
                declared=declared.TrimEnd('/');
                if(package&&declared!=folder)
                    return Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"精灵形态与声明不匹配。");
                folder=declared;
                if(folder.StartsWith("Mods/",StringComparison.Ordinal))
                {
                    var frames=SpiritFrames(folder,request.Use).Where(f=>content.ResourceStore.PackageFrames(enemy.Value.Id.Provider,f)).ToArray();
                    return frames.Length>0?Result<ResolvedAppearance>.Success(new ResolvedAppearance(request,folders:frames)):
                        Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"所属内容包未提供该形态的图像。");
                }
            }
            if(!GameMedia.TryResolveAddress("game:sprite/"+folder,out _,out var root))
                return Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"此形态没有可用的原生图像。");
            return Result<ResolvedAppearance>.Success(new ResolvedAppearance(request,folders:SpiritFrames(root,request.Use)));
        }

        var outfit=ResolveOutfit(scope,request);
        var preferred=outfit.Choices.FirstOrDefault();
        if(preferred!=null&&LocalCostume(preferred)&&UsesTracks(request))
        {
            var frames=RoleFrames(scope,preferred,"Idle");
            preferred=frames.IsSuccess?frames.Value.FirstIdle:null;
        }
        var portrait=outfit.Portrait(0,out var animated);
        if(portrait!=null || preferred!=null)
            return Result<ResolvedAppearance>.Success(new ResolvedAppearance(request,
                portrait?.Spec.Poster.Id.ToString()??preferred?.Resource,skin:preferred?.Id,model:animated?portrait?.Spec.Model:null));

        var source=RoleArtwork.Field(request.Use);
        var row=content.Bind(reader).ResolveNative(familiar?ContentKind.Partner:ContentKind.Career,subject,scope);
        if(!row.IsSuccess || !row.Value.IsAvailable)
            return Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"未找到此用途的角色形象。");
        row.Value.Effective.TryGetValue(source,out var path);
        if(request.Use==ResourceUse.FamiliarPortrait && string.IsNullOrWhiteSpace(path))
            row.Value.Effective.TryGetValue("Model",out path);
        if(string.IsNullOrWhiteSpace(path))
            return Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"未找到此用途的角色形象。");
        if(path.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase))
        {
            var published=content.ResourceStore.PackageSprite(row.Value.Id.Provider,path,request.Use,subject);
            return published!=null
                ? Result<ResolvedAppearance>.Success(new ResolvedAppearance(request,published.Identity.Id.ToString()))
                : Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"角色形象未在所属内容包中发布或登记。");
        }
        var image="game:sprite/"+path;
        return GameMedia.TryResolveAddress(image,out _,out _)
            ? Result<ResolvedAppearance>.Success(new ResolvedAppearance(request,image))
            : Fail<ResolvedAppearance>(CoreErrorCode.SourceUnavailable,"未找到此用途的角色形象。");
    }
}
