using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal (Asset[] Frames,double Seconds) PreviewFrames(ScopeRef scope,VisualPose pose)
    {
        if(!owner.HasLocalPlayer||!scopes.IsLive(scope)||!IsCardLayer(pose.Slot)&&pose.Slot!=PresentationSlot.RoleSkin)
            throw new InvalidOperationException("预览已结束。");
        if(pose.Slot==PresentationSlot.RoleSkin&&pose.State.Length!=0&&!pose.Source.Available&&pose.Source.LocalArtwork!=null)
        {
            // A missing poster cannot be worn again. The current wearer may still inspect surviving tracks.
            var saved=PersonalAssets(scope,pose.Slot,pose.Subject,roleParts:true).FirstOrDefault();
            if(saved?.Id!=pose.Option||!definitions.TryGetValue(saved.Id,out var d)||d.Signature!=pose.Source.DeclarationRevision)
                throw new InvalidOperationException("当前皮肤已更换。");
            return PreviewTrack(scope,saved,pose.State);
        }
        var candidate=OptionsFor(scope,pose.Slot,pose.Subject,pose.Option,true,true,out _)
            .FirstOrDefault(o=>o.MatchesSource(pose.Source));
        if(candidate==null)throw new InvalidOperationException("来源已变更。");
        var asset=Resolve(pose.Slot,candidate.Id,candidate.Resource,3,scope,pose.Subject);
        if(!asset.IsSuccess)throw new InvalidOperationException(asset.Error.Message);
        if(pose.State.Length==0)return (new[]{asset.Value},1);
        return PreviewTrack(scope,asset.Value,pose.State);
    }
    private (Asset[] Frames,double Seconds) PreviewTrack(ScopeRef scope,Asset asset,string state)
    {
        var resolved=RoleFrames(scope,asset,state);
        if(!resolved.IsSuccess)throw new InvalidOperationException(resolved.Error.Message);
        var track=resolved.Value.Tracks.First(t=>t.State==state);
        return (track.Frames.Select(x=>resolved.Value.Frames[x]).ToArray(),track.FrameSeconds);
    }
}

internal sealed class VisualPoseView:MonoBehaviour
{
    private Image image=null!;
    private readonly List<ResourceLease<Sprite>> frames=new();
    private float time;
    private VisualPose pose=null!;
    private double step;
    internal void Bind(MediaService media,ScopeRef scope,VisualPose pose)
    {
        this.pose=pose;
        var track=media.PreviewFrames(scope,pose);
        step=track.Seconds;
        foreach(var item in track.Frames)frames.Add(media.Resources.Sprite(item.Path));
        transform.localScale=Vector3.one*pose.Scale;
        image=gameObject.AddComponent<Image>();image.preserveAspect=true;image.raycastTarget=false;
        image.sprite=frames[pose.Start%frames.Count].Value;
        time=Time.unscaledTime;
        enabled=pose.Playing&&frames.Count>1;
    }
    private void Update()
    {
        if(!image||frames.Count==0)return;
        int index=pose.Start+(int)((Time.unscaledTime-time)/step);
        if(!pose.Loop&&index>=frames.Count){index=frames.Count-1;enabled=false;}
        if(pose.Cursor!=null)pose.Cursor.Frame=index%frames.Count;
        image.sprite=frames[index%frames.Count].Value;
    }
    private void OnDestroy(){foreach(var item in frames)item.Dispose();frames.Clear();}
}
