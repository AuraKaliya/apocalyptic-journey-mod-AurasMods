using System;
using System.Linq;
using Aura.Core.Api.Settings;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private ISettingsApi? personalSettings;
    private IDisposable? recordPreferences;
    private string detailKey="", preferencePlayer="";
    private enum Detail { Basic, Full, Development }
    private Detail preference=Detail.Full, detail=Detail.Full;
    private bool Detailed => detail!=Detail.Basic;
    internal void ConfigurePersonalRecords(ISettingsApi settings)
    {
        var setting=settings.RegisterSetting(new SettingSpec("Records.Detail","战斗记录级别（下一场生效）",
            SettingValueKind.Text,"\"完整\"",choices:new[]{"基础","完整","开发"}));
        if(!setting.IsSuccess)throw new InvalidOperationException(setting.Error.Message);
        detailKey=setting.Value;
        personalSettings=settings;
    }
    private Detail CurrentDetail()
    {
        if(!core.HasLocalPlayer || personalSettings==null)return Detail.Full;
        string current=core.LocalPlayer.Id;
        if(current!=preferencePlayer || recordPreferences==null)
        {
            recordPreferences?.Dispose(); recordPreferences=null;
            preferencePlayer=current; preference=Detail.Full;
            var result=personalSettings.ObserveSettings(core.Runtime,rows=>{
                if(!core.HasLocalPlayer || core.LocalPlayer.Id!=current)return;
                preference=rows.FirstOrDefault(r=>r.Key==detailKey)?.EffectiveJson?.Trim('"') switch
                {
                    "基础"=>Detail.Basic, "开发"=>Detail.Development, _=>Detail.Full
                };
            });
            if(result.IsSuccess)recordPreferences=result.Value;
        }
        return preference;
    }
}
