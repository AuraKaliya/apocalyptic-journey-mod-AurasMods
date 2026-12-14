using System;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed partial class BundledScenes : ICoreModule
{
    private sealed class Scene
    {
        internal readonly string Title,Path,Digest;
        internal readonly int Priority;
        internal readonly PresentationSlot Slot;
        internal readonly string[] Subjects;
        internal Scene(string title,PresentationSlot slot,string path,string digest,int priority,params string[] subjects)
        {Title=title;Slot=slot;Path=path;Digest=digest;Priority=priority;Subjects=subjects;}
    }
    public Result<Unit> Activate(ICoreSession session)
    {
        string id=session.Module.Value;
        if(!Assets.TryGetValue(id,out var entry))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"缺少随包演出声明。");
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var media=session.GetService<IPresentationApi>();if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        var asset=new ResourceDescriptor(id,ResourceKind.Image,new Version(1,0,0),entry.Path,entry.Digest,ResourceSyncPolicy.SyncFromHost).WithDisplayName(entry.Title);
        foreach(var subject in entry.Subjects)
            asset=asset.WithUsage(ResourceTarget.ForSlot(entry.Slot,subject),ResourceVisibility.Creator);
        var registered=resources.Value.RegisterResource(asset);
        if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        for(int index=0;index<entry.Subjects.Length;index++)
        {
            var result=media.Value.RegisterPresentation(new PresentationDefinition(id+"."+index,entry.Title,entry.Slot,entry.Subjects[index],
                session.Provider.Value+"/"+id,true,entry.Priority));
            if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
        }
        return Result<Unit>.Success(Unit.Value);
    }
    public void Deactivate(ModuleStopReason reason){ }
}
