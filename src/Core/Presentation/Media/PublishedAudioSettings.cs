using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private string useBattleTrack="",useCardSound="";
    private void RegisterAudioSwitches()
    {
        string Add(string id,string title)
        {
            var result=preferences.RegisterSetting(new SettingSpec(id,title,SettingValueKind.Boolean,"true"));
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
            return result.Value;
        }
        useBattleTrack=Add("Media.BattleMusic.Enabled","使用个人战斗背景音乐");
        useCardSound=Add("Media.CardSound.Enabled","播放个人出牌音效");
    }
    private bool PersonalAudioEnabled(ScopeRef scope,PresentationSlot slot)
    {
        string key=slot==PresentationSlot.BattleMusic?useBattleTrack:slot==PresentationSlot.CardSound?useCardSound:"";
        if(key.Length==0)return true;
        var prefs=preferences.GetEffectiveSetting(key,scope);
        return prefs.IsSuccess&&prefs.Value.EffectiveJson!="false";
    }
}
