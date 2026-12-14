using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed partial class BundledCardFrames : ICoreModule
{
    private static readonly Version Release=new(1,0,0);
    private sealed class Image
    {
        internal readonly string Path,Sha;
        internal Image(string path,string sha){Path=path;Sha=sha;}
    }
    private sealed class Frame
    {
        internal readonly string Title;
        internal readonly Image Layer;
        internal readonly Image? Background;
        internal readonly CardVisualMapping? Map;
        internal Frame(string title,Image layer,Image? background,CardVisualMapping? map){Title=title;Layer=layer;Background=background;Map=map;}
    }
    public Result<Unit> Activate(ICoreSession session)
    {
        if(!Frames.TryGetValue(session.Module.Value,out var frame))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"卡框模块没有对应的主题。");
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var media=session.GetService<IPresentationApi>();if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        string id=session.Module.Value;
        PublishedResourceRef? background=null;
        if(frame.Background is Image image)
        {
            string name=id+".Paper";var record=resources.Value.RegisterResource(new ResourceDescriptor(name,ResourceKind.Image,Release,image.Path,image.Sha,ResourceSyncPolicy.SyncFromHost));
            if(!record.IsSuccess)return Result<Unit>.Failure(record.Error);
            background=new PublishedResourceRef(new ResourceId(session.Provider,name),Release,image.Sha);
        }
        var release=resources.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Image,Release,frame.Layer.Path,frame.Layer.Sha,ResourceSyncPolicy.SyncFromHost,
            background.HasValue?new[]{background.Value}:null).WithDisplayName(frame.Title)
            .WithUsage(ResourceUse.CardFrame,"*",ResourceVisibility.Creator));
        if(!release.IsSuccess)return Result<Unit>.Failure(release.Error);
        var installed=media.Value.RegisterPresentation(new PresentationDefinition(id,frame.Title,PresentationSlot.CardFrame,"*",session.Provider.Value+"/"+id,frame.Map!=null)
            .WithCardFrame(new CardFrameTheme(background,frame.Map)));
        return installed.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(installed.Error);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
