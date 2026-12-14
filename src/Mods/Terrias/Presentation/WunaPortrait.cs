using System;
using System.Collections.Generic;
using System.Reflection;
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
    private const string Root = "Resources/Characters/Wuna/Live2D/Default/";
    internal const string Model = Root + "Wuna.model3.json";
    internal const string ModelHash = "76fb12656bf2441e557f7fd3e12e43e8ca23e69bc045f47da1d1ef5f5cc06fec";
    internal const string Moc = Root + "Wuna.moc3";
    internal const string MocHash = "c4bfe4adb1d3a3e02ff0ff5bce3475e657936e3c0090cc928d6db5859c407159";
    internal const string Atlas = Root + "Textures/Texture00.png";
    internal const string AtlasHash = "1b9ea09e386020b22685330f71c8aa5e83e259a984c09a89bd0f8254e349bb42";
    internal const string SecondAtlas = Root + "Textures/Texture01.png";
    internal const string SecondAtlasHash = "1e8161ac9570f128da404f5db585107ac498d8da2c5853dcbd38461afbbfb6f6";
    internal const string Info = Root + "Wuna.cdi3.json";
    internal const string InfoHash = "a2e4fe6f10290845720fc99327dd79c59084c428ed217fe5245d15dc6baa8961";
    internal const string Idle = Root + "Motions/FloatIdle.motion3.json";
    internal const string IdleHash = "5016436bc1592fd54b7494bb75733a5225ad7b5244476ab133fe63e8791acb9e";
    internal const string Poster = Root + "Poster.png";
    internal const string PosterHash = "62a010112fc9dc1bfb395fc67d9af5ee198b3ed16e0234342e183f65140544c6";
    internal const string Layout = Root + "Layouts/GameEntry.json";
    internal const string LayoutHash = "557f8d2b3ce82e802364bbdbb02c16a6aae4547bc958bdfb859dd44441b5d6a4";
    private static readonly Version ModelVersion = new(1, 1, 0);
    // The poster is now an image release. Its prior Other declaration cannot share the same immutable version.
    private static readonly Version PosterVersion = new(1, 1, 1);
    private static readonly Version LayoutVersion = new(1, 1, 0);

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
                descriptor = descriptor.WithUsage(ResourceUse.DynamicPortrait, "Terrias_wuna_wuna", ResourceVisibility.Internal);
            if (path == Poster)
                descriptor = descriptor.WithUsage(ResourceUse.CareerPortrait, "Terrias_wuna_wuna", ResourceVisibility.Internal);
            var asset = resources.Value.RegisterResource(descriptor);
            if (!asset.IsSuccess) return Result<Unit>.Failure(asset.Error);
            files.Add(path, new PublishedResourceRef(new ResourceId(session.Provider, id), version, hash));
        }

        var registered = portraits.RegisterCareerPortrait(new CareerPortraitDefinition("Terrias_wuna_wuna",
            mode: PortraitMode.Live2D, model: files[Model], poster: files[Poster], layout: files[Layout],
            createGaze: CreateGaze));
        return registered.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(registered.Error);
    }

    private static IPortraitGaze CreateGaze() => new WunaPortraitInteraction();
    public void Deactivate(ModuleStopReason reason) { }
}

internal sealed class WunaPortraitInteraction : IPortraitGaze
{
    // P05 EyeWhiteL/R follow the face independently of the gaze applied to the irises.
    public string LeftEyeDrawable => "ArtMeshLayer41";
    public string RightEyeDrawable => "ArtMeshLayer45";
    private float x, y, attention;

    public (float X, float Y) Evaluate(bool tracking, float offsetX, float offsetY, float idleX, float idleY, float deltaSeconds)
    {
        float dt = Math.Clamp(deltaSeconds, 0, .1f);
        if (tracking)
        {
            float u = 2.14f * offsetX, v = 1.95f * offsetY;
            float length = Math.Max(1f, (float)Math.Sqrt(u*u + v*v));
            float follow = 1f - (float)Math.Exp(-dt / .072);
            x += (u / length - x) * follow;
            y += (v / length - y) * follow;
        }
        attention += ((tracking ? 1f : 0f) - attention) * (1f - (float)Math.Exp(-dt / (tracking ? .11 : .31)));
        if (!tracking && attention < .001f) attention = x = y = 0;
        return (idleX + (x - idleX) * attention, idleY + (y - idleY) * attention);
    }
}
