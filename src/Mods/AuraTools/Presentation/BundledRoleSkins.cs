using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed partial class BundledRoleSkins : ICoreModule
{
    private static readonly Version Release=new(4,0,0);
    private sealed class File
    {
        internal readonly string Path,Digest;
        internal File(string path,string digest){Path=path;Digest=digest;}
    }
    private sealed class Track
    {
        internal readonly string State;internal readonly double Seconds;internal readonly bool Loop,Right;internal readonly File[] Frames;
        internal Track(string state,double seconds,bool loop,bool right,params File[] frames){State=state;Seconds=seconds;Loop=loop;Right=right;Frames=frames;}
    }
    private sealed class Pack
    {
        internal readonly string Career,Title;internal readonly File Portrait;internal readonly Track[] Tracks;
        internal Pack(string career,string title,File portrait,params Track[] tracks){Career=career;Title=title;Portrait=portrait;Tracks=tracks;}
    }
    // A skin can be installed without the pack supplying the career. A skin title
    // must not then be presented as the character's name in the subject list.
    internal static string SubjectTitle(string subject,string resolved,string language)
    {
        foreach(var pack in Assets.Values)
        {
            if(pack.Career!=subject||pack.Title!=resolved)continue;
            return subject switch
            {
                "Terrias_wuna_wuna"=>new GuiText("乌娜","烏娜","WuNa","ウナ").Resolve(language),
                "Terrias_columbina_columbina"=>new GuiText("哥伦比娅","哥倫比婭","Columbina","コロンビーナ").Resolve(language),
                _=>resolved
            };
        }
        return resolved;
    }
    public Result<Unit> Activate(ICoreSession session)
    {
        string id=session.Module.Value;
        if(!Assets.TryGetValue(id,out var pack))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"缺少随包角色或动作。");
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var media=session.GetService<IPresentationApi>();if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        var frames=new List<PublishedResourceRef>();var actions=new List<RoleAnimationTrack>();
        foreach(var track in pack.Tracks)
        {
            var ordered=new List<PublishedResourceRef>();
            for(int i=0;i<track.Frames.Length;i++)
            {
                var file=track.Frames[i];string local=id+"."+track.State+"."+i;
                var result=resources.Value.RegisterResource(new ResourceDescriptor(local,ResourceKind.Image,Release,file.Path,file.Digest,ResourceSyncPolicy.SyncFromHost));
                if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
                var frame=new PublishedResourceRef(new ResourceId(session.Provider,local),Release,file.Digest);ordered.Add(frame);frames.Add(frame);
            }
            actions.Add(new RoleAnimationTrack(track.State,track.Seconds,track.Loop,track.Right,ordered));
        }
        var portrait=resources.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Skin,Release,pack.Portrait.Path,pack.Portrait.Digest,ResourceSyncPolicy.SyncFromHost,frames).WithDisplayName(pack.Title)
            .WithUsage(ResourceUse.RoleSkin,pack.Career,ResourceVisibility.Creator));
        if(!portrait.IsSuccess)return Result<Unit>.Failure(portrait.Error);
        var registered=media.Value.RegisterPresentation(new PresentationDefinition(id,pack.Title,PresentationSlot.RoleSkin,pack.Career,session.Provider.Value+"/"+id)
            .WithRoleAnimations(actions.ToArray()));
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
    public void Deactivate(ModuleStopReason reason){ }
}
