using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed partial class BundledCardMaterials : ICoreModule
{
    private static readonly Version Release=new(1,0,0);
    private sealed class Preset
    {
        internal readonly string Title,Path,Hash;
        internal readonly Func<PublishedResourceRef,CardMaterialStyle> Create;
        internal Preset(string title,string path,string hash,Func<PublishedResourceRef,CardMaterialStyle> create)
        {Title=title;Path=path;Hash=hash;Create=create;}
    }
    public Result<Unit> Activate(ICoreSession session)
    {
        string id=session.Module.Value;
        if(!Presets.TryGetValue(id,out var preset))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"该模块没有对应的原材质。");
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var media=session.GetService<IPresentationApi>();if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        const string bundle="CardMaterial.Common";
        var shared=resources.Value.RegisterResource(new ResourceDescriptor(bundle,ResourceKind.Other,Release,BundleFile.Path,BundleFile.Hash,ResourceSyncPolicy.SyncFromHost));
        if(!shared.IsSuccess)return Result<Unit>.Failure(shared.Error);
        var original=new PublishedResourceRef(new ResourceId(session.Provider,bundle),Release,BundleFile.Hash);
        var texture=resources.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Image,Release,preset.Path,preset.Hash,ResourceSyncPolicy.SyncFromHost,new[]{original}).WithDisplayName(preset.Title)
            .WithUsage(ResourceUse.CardMaterial,"*",ResourceVisibility.Internal));
        if(!texture.IsSuccess)return Result<Unit>.Failure(texture.Error);
        var registered=media.Value.RegisterPresentation(new PresentationDefinition(id,preset.Title,PresentationSlot.CardMaterial,"*",session.Provider.Value+"/"+id,true)
            .WithCardMaterial(preset.Create(original)));
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
