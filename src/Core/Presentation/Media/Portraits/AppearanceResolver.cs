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
        internal Outfit(MediaService media,CharacterAppearance request,Asset[] choices)
        { this.media=media; this.request=request; Choices=choices; }
        internal PortraitRule? Portrait(int index,out bool animated)
        {
            animated=false;
            if(request.Use!=ResourceUse.CareerPortrait)return null;
            var rule=media.PortraitFor(request.Subject,index<Choices.Length?Choices[index].Id:null,out var model);
            animated=model && request.Motion==AppearanceMotion.Live2D;
            return rule;
        }
    }

    internal Outfit ResolveOutfit(ScopeRef scope,CharacterAppearance request)
    {
        var options=!request.Original&&request.Use is ResourceUse.CharacterPortrait or ResourceUse.CareerPortrait or ResourceUse.BattlePortrait
            ? PersonalAssets(scope,PresentationSlot.RoleSkin,request.Subject) : Array.Empty<Asset>();
        return new Outfit(this,request,options);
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
        var portrait=outfit.Portrait(0,out var animated);
        if(portrait!=null || preferred!=null)
            return Result<ResolvedAppearance>.Success(new ResolvedAppearance(request,
                portrait?.Spec.Poster.Id.ToString()??preferred?.Resource,skin:preferred?.Id,model:animated?portrait?.Spec.Model:null));

        var source=RoleArtwork.Field(request.Use);
        var row=content.Bind(reader).ResolveNative(familiar?ContentKind.Partner:ContentKind.Career,subject,scope);
        if(!row.IsSuccess || !row.Value.IsAvailable || !row.Value.Effective.TryGetValue(source,out var path))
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
