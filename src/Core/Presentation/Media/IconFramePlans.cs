using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private string animateIcons="";
    private void RegisterIconSettings()
    {
        var result=preferences.RegisterSetting(new SettingSpec("Media.Icons.Animate","播放祝福、状态与图鉴的逐帧图标",SettingValueKind.Boolean,"true"));
        if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
        animateIcons=result.Value;
    }
    internal bool IconMotion(ScopeRef scope)
    {
        var pref=preferences.GetEffectiveSetting(animateIcons,scope);
        return pref.IsSuccess&&pref.Value.EffectiveJson!="false";
    }
    private static bool ValidIconFrames(PresentationDefinition d)
    {
        if(d.FollowingFrames.Count==0)return d.FrameSeconds==0;
        return d.Slot is PresentationSlot.BlessingIcon or PresentationSlot.BuffIcon or PresentationSlot.EnemyDictionaryIcon
            && d.FollowingFrames.Count<=63&&d.FrameSeconds>=.05&&d.FrameSeconds<=10
            && d.AlternativeResources.Count==0&&d.FollowingFrames.All(Address);
    }

    internal Result<Asset[]> IconFrames(ScopeRef scope,PresentationSlot slot,Asset primary)
    {
        if(!definitions.TryGetValue(primary.Id,out var source)||source.Spec.FollowingFrames.Count==0)
            return Result<Asset[]>.Success(new[]{primary});
        var spec=source.Spec;
        var known=new Dictionary<string,Asset>(StringComparer.Ordinal){{primary.Resource,primary}};
        var frames=new List<Asset>{primary};
        foreach(string address in spec.FollowingFrames)
        {
            if(!known.TryGetValue(address,out var frame))
            {
                var result=Resolve(slot,primary.Id,address,spec.Seconds,scope,spec.Subject);
                if(!result.IsSuccess)return Result<Asset[]>.Failure(result.Error);
                known.Add(address,frame=result.Value);
            }
            frames.Add(frame);
        }
        return Result<Asset[]>.Success(frames.ToArray());
    }

    internal float IconInterval(Asset option)=>definitions.TryGetValue(option.Id,out var source)?(float)source.Spec.FrameSeconds:0;
}
