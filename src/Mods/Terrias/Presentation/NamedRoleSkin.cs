using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

// Single-atlas skins use the same private role-art contract. Register
// dependencies before the model and keep the animation order stable.
internal static class NamedRoleSkin
{
    internal static Result<Unit> Register(ICoreSession session, string career, string skin, string title,
        string root, (string Path, string Digest)[] resourcesByPath, Func<string,Version> revision,
        Func<IPortraitGaze>? createGaze, Func<IReadOnlyDictionary<string,PublishedResourceRef>,RoleBuffAppearance> battle)
    {
        string model = resourcesByPath.Single(f => f.Path.EndsWith(".model3.json", StringComparison.Ordinal)).Path;
        string[] sidecars = resourcesByPath.Select(f => f.Path).Where(p => p.StartsWith("Live2D/", StringComparison.Ordinal)
            && p != model && p != "Live2D/Poster.png" && p != "Live2D/Layouts/GameEntry.json").ToArray();
        string Id(string path) => path switch
        {
            "Live2D/Poster.png" => "Poster", "Live2D/Layouts/GameEntry.json" => "GameEntry",
            "Live2D/Textures/Texture00.png" => "Atlas",
            _ when path == model => "Model",
            _ when path.EndsWith(".moc3", StringComparison.Ordinal) => "Moc",
            _ when path.EndsWith(".cdi3.json", StringComparison.Ordinal) => "Info",
            _ when path.EndsWith(".motion3.json", StringComparison.Ordinal) => "Motion",
            _ => path.Substring(0, path.LastIndexOf('.')).Replace('/', '.')
        };
        var resources = session.GetService<IResourceApi>();
        if (!resources.IsSuccess) return Result<Unit>.Failure(resources.Error);
        var media = session.GetService<IPresentationApi>();
        if (!media.IsSuccess) return Result<Unit>.Failure(media.Error);
        if (media.Value is not ICareerPortraitApi portraits)
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "缺少备战立绘接口。");

        var files = new Dictionary<string, PublishedResourceRef>(StringComparer.Ordinal);
        foreach (var (path, digest) in resourcesByPath.OrderBy(file => file.Path == model))
        {
            string id = skin + "." + Id(path);
            bool transition = path.EndsWith(".bytes", StringComparison.Ordinal);
            bool image = path == "Live2D/Poster.png" || !path.StartsWith("Live2D/", StringComparison.Ordinal) && !transition;
            var version = revision(path);
            var descriptor = new ResourceDescriptor(id, image ? ResourceKind.Image : ResourceKind.Other, version,
                root + path, digest, ResourceSyncPolicy.SyncFromHost,
                path == model ? sidecars.Select(p => files[p]).ToArray() : null);
            ResourceUse? use = path switch
            {
                _ when path == model => ResourceUse.DynamicPortrait,
                "Live2D/Poster.png" => ResourceUse.CareerPortrait,
                _ when transition => ResourceUse.RoleFrameTransition,
                "Avatar.png" => ResourceUse.Avatar,
                "ChoiceIcon.png" => ResourceUse.ChoiceIcon,
                "Status.png" => ResourceUse.CharacterPortrait,
                _ => image ? ResourceUse.RoleAnimationFrame : null
            };
            if (use.HasValue) descriptor = descriptor.WithUsage(use.Value, career, ResourceVisibility.Internal);
            if (path == "Live2D/Poster.png") descriptor = descriptor.WithUsage(ResourceUse.RoleSkin, career, ResourceVisibility.Internal);
            var added = resources.Value.RegisterResource(descriptor);
            if (!added.IsSuccess) return Result<Unit>.Failure(added.Error);
            files.Add(path, new PublishedResourceRef(new ResourceId(session.Provider, id), version, digest));
        }

        var portrait = portraits.RegisterCareerPortrait(new CareerPortraitDefinition(career,
            skin: new ResourceId(session.Provider, skin).ToString(), mode: PortraitMode.Live2D,
            model: files[model], poster: files["Live2D/Poster.png"], layout: files["Live2D/Layouts/GameEntry.json"], createGaze: createGaze));
        if (!portrait.IsSuccess) return Result<Unit>.Failure(portrait.Error);

        var idle = Enumerable.Range(1, 72).Select(i => files["Idle/" + i.ToString("D3", CultureInfo.InvariantCulture) + ".png"]);
        RoleAnimationTrack Pose(string state, bool loop) => new(state, .06, loop, true, new[] { files[state + ".png"] });
        var result = media.Value.RegisterPresentation(new PresentationDefinition(skin, title,
            PresentationSlot.RoleSkin, career, files["Live2D/Poster.png"].Id.ToString())
            .WithRoleAnimations(new RoleAnimationTrack("Idle", 1d / 12, true, true, idle),
                Pose("Attack", true), Pose("Skill", true), Pose("Defend", false), Pose("Hit", false))
            .WithLocalRoleArtwork(new RoleSkinArtwork(files["Status.png"], files["Avatar.png"], files["ChoiceIcon.png"], battle(files))));
        return result.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(result.Error);
    }
}
