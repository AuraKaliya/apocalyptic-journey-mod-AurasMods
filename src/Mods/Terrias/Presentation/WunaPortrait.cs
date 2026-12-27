using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Globalization;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Presentation;

[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + WunaPortrait.Model, WunaPortrait.ModelHash)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + WunaPortrait.Moc, WunaPortrait.MocHash)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + WunaPortrait.Atlas, WunaPortrait.AtlasHash)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + WunaPortrait.SecondAtlas, WunaPortrait.SecondAtlasHash)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + WunaPortrait.Info, WunaPortrait.InfoHash)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + WunaPortrait.Idle, WunaPortrait.IdleHash)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + WunaPortrait.Poster, WunaPortrait.PosterHash)]
[assembly: AssemblyMetadata("Aura.Resource.Sha256/" + WunaPortrait.Layout, WunaPortrait.LayoutHash)]

namespace Terrias.Presentation;

public sealed class WunaPortrait : ICoreModule
{
    private const string Career = "Terrias_wuna_wuna";
    private const string Skin = "Skin.Wuna.WhiteSun";
    private const string Root = "Resources/Characters/Wuna/Skins/WhiteSun/Live2D/";
    internal const string Model = Root + "Wuna.model3.json";
    internal const string ModelHash = "76fb12656bf2441e557f7fd3e12e43e8ca23e69bc045f47da1d1ef5f5cc06fec";
    internal const string Moc = Root + "Wuna.moc3";
    internal const string MocHash = "55b9ba549dcddf078293021449e0d1492e4e0014c31a4b2f29218e97afec014b";
    internal const string Atlas = Root + "Textures/Texture00.png";
    internal const string AtlasHash = "a00cea094c9f6264834db54321ba8e9520f003f443791b87342cdfdc2d75837c";
    internal const string SecondAtlas = Root + "Textures/Texture01.png";
    internal const string SecondAtlasHash = "54d99c43525cd4538049e315fb3cbfceabbfcc0478404f170af60bf3fee25239";
    internal const string Info = Root + "Wuna.cdi3.json";
    internal const string InfoHash = "cffed94b20574ccac22341c588d83750edf14847e22c28e9a34186f5596190f4";
    internal const string Idle = Root + "Motions/FloatIdle.motion3.json";
    internal const string IdleHash = "5e32ff47ed501a9959c7e4f169e052dfc5a70764a1e4a902e7bddce2789e9f4d";
    internal const string Poster = Root + "Poster.png";
    internal const string PosterHash = "e61193621fd353506dff0fcd7ce923b362b823e81f6af85ba4a30c9e582e8912";
    internal const string Layout = Root + "Layouts/GameEntry.json";
    internal const string LayoutHash = "557f8d2b3ce82e802364bbdbb02c16a6aae4547bc958bdfb859dd44441b5d6a4";
    private static readonly Version ModelVersion = new(1, 3, 0);
    private static readonly Version PosterVersion = new(1, 3, 0);
    private static readonly Version LayoutVersion = new(1, 1, 0);
    private static readonly Version SpriteVersion = new(1, 0, 0);
    private static readonly Version PoseVersion = new(1, 0, 1);

    public Result<Unit> Activate(ICoreSession session)
    {
        var resources = session.GetService<IResourceApi>();
        if (!resources.IsSuccess) return Result<Unit>.Failure(resources.Error);
        var media = session.GetService<IPresentationApi>();
        if (!media.IsSuccess) return Result<Unit>.Failure(media.Error);
        if (media.Value is not ICareerPortraitApi portraits)
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "缺少备战立绘接口。");

        var files = new Dictionary<string, PublishedResourceRef>(StringComparer.Ordinal);
        foreach (var (name, path, hash) in new[] {
            ("Moc", Moc, MocHash), ("Atlas", Atlas, AtlasHash), ("Atlas01", SecondAtlas, SecondAtlasHash),
            ("Info", Info, InfoHash), ("Idle", Idle, IdleHash),
            ("Model", Model, ModelHash), ("Poster", Poster, PosterHash), ("GameEntry", Layout, LayoutHash) })
        {
            // Keep the atlas and poster private to this portrait, outside the general skin picker.
            string id = "Portrait.Wuna." + name;
            var version = path == Layout ? LayoutVersion : path == Poster ? PosterVersion : ModelVersion;
            var descriptor = new ResourceDescriptor(id, path == Poster ? ResourceKind.Image : ResourceKind.Other, version,
                path, hash, ResourceSyncPolicy.SyncFromHost, path == Model
                    ? new[] { files[Moc], files[Atlas], files[SecondAtlas], files[Info], files[Idle] } : null);
            if (path == Model)
                descriptor = descriptor.WithUsage(ResourceUse.DynamicPortrait, Career, ResourceVisibility.Internal);
            if (path == Poster)
                descriptor = descriptor.WithUsage(ResourceUse.CareerPortrait, Career, ResourceVisibility.Internal)
                    .WithUsage(ResourceUse.RoleSkin, Career, ResourceVisibility.Internal);
            var asset = resources.Value.RegisterResource(descriptor);
            if (!asset.IsSuccess) return Result<Unit>.Failure(asset.Error);
            files.Add(path, new PublishedResourceRef(new ResourceId(session.Provider, id), version, hash));
        }

        var artwork = new Dictionary<string, PublishedResourceRef>(StringComparer.Ordinal);
        foreach (var (key, hash) in WhiteSunAssets.Files)
        {
            string id = Skin + "." + key.Replace('/', '.');
            var spriteVersion = key is "Attack" or "Skill" or "Defend" or "Hit" ? PoseVersion : SpriteVersion;
            var use = key switch
            {
                "Status" => ResourceUse.CharacterPortrait,
                "Avatar" => ResourceUse.Avatar,
                "ChoiceIcon" => ResourceUse.ChoiceIcon,
                _ => ResourceUse.RoleAnimationFrame
            };
            var sprite = new ResourceDescriptor(id, ResourceKind.Image, spriteVersion,
                WhiteSunAssets.Root + key + ".png", hash, ResourceSyncPolicy.SyncFromHost)
                .WithUsage(use, Career, ResourceVisibility.Internal);
            var added = resources.Value.RegisterResource(sprite);
            if (!added.IsSuccess) return Result<Unit>.Failure(added.Error);
            artwork.Add(key, new PublishedResourceRef(new ResourceId(session.Provider, id), spriteVersion, hash));
        }

        var poses = new Dictionary<string, PublishedResourceRef>(StringComparer.Ordinal);
        PublishedResourceRef transition = default;
        foreach (var (state, hash) in new[] {
            ("Idle", WhiteSunCrown.Idle), ("Attack", WhiteSunCrown.Attack), ("Skill", WhiteSunCrown.Skill),
            ("Defend", WhiteSunCrown.Defend), ("Hit", WhiteSunCrown.Hit) })
        {
            bool idleFrames = state == "Idle";
            string id = Skin + ".Crown." + state;
            var resource = new ResourceDescriptor(id, idleFrames ? ResourceKind.Other : ResourceKind.Image, SpriteVersion,
                WhiteSunAssets.Root + "Crown/" + state + (idleFrames ? ".bytes" : ".png"), hash, ResourceSyncPolicy.SyncFromHost)
                .WithUsage(idleFrames ? ResourceUse.RoleFrameTransition : ResourceUse.RoleAnimationFrame, Career, ResourceVisibility.Internal);
            var added = resources.Value.RegisterResource(resource);
            if (!added.IsSuccess) return Result<Unit>.Failure(added.Error);
            var reference = new PublishedResourceRef(new ResourceId(session.Provider, id), SpriteVersion, hash);
            if (idleFrames) transition = reference;
            else poses.Add(state, reference);
        }

        var registered = portraits.RegisterCareerPortrait(new CareerPortraitDefinition(Career,
            skin: new ResourceId(session.Provider, Skin).ToString(), mode: PortraitMode.Live2D,
            model: files[Model], poster: files[Poster], layout: files[Layout],
            createGaze: CreateGaze));
        if (!registered.IsSuccess) return Result<Unit>.Failure(registered.Error);
        var idle = Enumerable.Range(1, 72).Select(i => artwork["Idle/" + i.ToString("D3", CultureInfo.InvariantCulture)]);
        RoleAnimationTrack Pose(string state, bool loop) => new(state, .06, loop, true, new[] { artwork[state] });
        var skin = media.Value.RegisterPresentation(new PresentationDefinition(Skin, "碎镜烛火",
            PresentationSlot.RoleSkin, Career, files[Poster].Id.ToString())
            .WithRoleAnimations(new RoleAnimationTrack("Idle", 1d / 12, true, true, idle),
                Pose("Attack", true), Pose("Skill", true), Pose("Defend", false), Pose("Hit", false))
            .WithLocalRoleArtwork(new RoleSkinArtwork(artwork["Status"], artwork["Avatar"], artwork["ChoiceIcon"],
                new RoleBuffAppearance(Roles.WunaSolar.Crown, 1.32, .83, transition, poses))));
        return skin.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(skin.Error);
    }

    private static IPortraitGaze CreateGaze() => new PortraitGaze("ArtMeshLayer41", "ArtMeshLayer45");
    public void Deactivate(ModuleStopReason reason) { }
}
