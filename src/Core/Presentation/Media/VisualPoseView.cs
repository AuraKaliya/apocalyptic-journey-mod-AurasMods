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
        var candidate=OptionsFor(scope,pose.Slot,pose.Subject,pose.Option,true,true,out _)
            .FirstOrDefault(o=>o.Id==pose.Option&&o.Available&&o.Version==pose.Version&&o.Sha256==pose.Digest);
        if(candidate==null)throw new InvalidOperationException("来源已变更。");
        var asset=Resolve(pose.Slot,candidate.Id,candidate.Resource,3,scope,pose.Subject);
        if(!asset.IsSuccess)throw new InvalidOperationException(asset.Error.Message);
        if(pose.State.Length==0)return (new[]{asset.Value},1);
        var resolved=RoleFrames(scope,asset.Value);
        if(!resolved.IsSuccess)throw new InvalidOperationException(resolved.Error.Message);
        var track=resolved.Value.Tracks.First(t=>t.State==pose.State);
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
