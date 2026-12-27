using System;
using System.Reflection;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Presentation;

[assembly: AssemblyMetadata("Aura.Resource.Sha256/Resources/Media/Scenes/Presets.json", ScenePresets.Digest)]

namespace Terrias.Presentation;

public sealed class ScenePresets : ICoreModule
{
    internal const string Digest="2149e1587e80399673558ae69026939a7f74c1b385d30630fc9c19f55b2bbac7";

    public Result<Unit> Activate(ICoreSession session)
    {
        var resources=session.GetService<IResourceApi>();
        var media=session.GetService<IPresentationApi>();
        if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        if(!media.IsSuccess||media.Value is not IScenePresentationApi scenes)
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"未提供场景配置。");
        var release=new ResourceDescriptor("Scene.Presets",ResourceKind.Text,new Version(1,0,0),
            "Resources/Media/Scenes/Presets.json",Digest,ResourceSyncPolicy.SyncFromHost);
        var published=resources.Value.RegisterResource(release);
        if(!published.IsSuccess)return Result<Unit>.Failure(published.Error);
        return scenes.RegisterScenePresets(new PublishedResourceRef(new ResourceId(session.Provider,release.LocalId),release.Version,Digest));
    }

    public void Deactivate(ModuleStopReason reason) { }
}
