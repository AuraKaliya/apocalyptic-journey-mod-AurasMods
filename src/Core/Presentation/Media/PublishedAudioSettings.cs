using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private readonly Dictionary<PresentationSlot,string> personalSwitches = new();
    private void RegisterAudioSwitches()
    {
        var rows = new[] {
            (PresentationSlot.BattleMusic,"使用个人战斗背景音乐"), (PresentationSlot.CardSound,"播放个人出牌音效"),
            (PresentationSlot.RoleSkin,"使用个人角色动作皮肤"), (PresentationSlot.Voice,"播放个人角色语音"),
            (PresentationSlot.SkillScene,"播放技能 CG"), (PresentationSlot.CardScene,"播放出牌 CG"),
            (PresentationSlot.MealScene,"播放美餐 CG"), (PresentationSlot.EventScene,"播放事件 CG") };
        foreach (var row in rows)
        {
            var result=preferences.RegisterSetting(new SettingSpec("Media."+row.Item1+".Enabled",row.Item2,SettingValueKind.Boolean,"true"));
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
            personalSwitches.Add(row.Item1,result.Value);
        }
    }
    private bool PersonalSlotEnabled(ScopeRef scope,PresentationSlot slot)
    {
        if(!personalSwitches.TryGetValue(slot,out string key))return true;
        var prefs=preferences.GetEffectiveSetting(key,scope);
        return prefs.IsSuccess && prefs.Value.EffectiveJson!="false";
    }
}
