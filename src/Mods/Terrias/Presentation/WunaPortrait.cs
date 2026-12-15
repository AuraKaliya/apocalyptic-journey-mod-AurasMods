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
    internal const string MocHash = "9e68793b0f4d53138ca993b6eeb41bb4065e3495bb83b858c918977328053581";
    internal const string Atlas = Root + "Textures/Texture00.png";
    internal const string AtlasHash = "ccc3b3c5518582122a772bff1e2c7c97ea3a224a0dc62c06abd4b7af86078457";
    internal const string SecondAtlas = Root + "Textures/Texture01.png";
    internal const string SecondAtlasHash = "75b53302af265a56063971e182937c90b675ccc0a9c1370b44d07adbf8dec6cf";
    internal const string Info = Root + "Wuna.cdi3.json";
    internal const string InfoHash = "cffed94b20574ccac22341c588d83750edf14847e22c28e9a34186f5596190f4";
    internal const string Idle = Root + "Motions/FloatIdle.motion3.json";
    internal const string IdleHash = "5e32ff47ed501a9959c7e4f169e052dfc5a70764a1e4a902e7bddce2789e9f4d";
    internal const string Poster = Root + "Poster.png";
    internal const string PosterHash = "8737c6a02edbfd791e6c88228cfa4e2498bdaa4e13e2c30b40e8e74c410f8eee";
    internal const string Layout = Root + "Layouts/GameEntry.json";
    internal const string LayoutHash = "557f8d2b3ce82e802364bbdbb02c16a6aae4547bc958bdfb859dd44441b5d6a4";
    private static readonly Version ModelVersion = new(1, 2, 0);
    private static readonly Version PosterVersion = new(1, 2, 0);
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
    // P06 EyeWhiteL/R follow the face independently of the gaze applied to the irises.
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
