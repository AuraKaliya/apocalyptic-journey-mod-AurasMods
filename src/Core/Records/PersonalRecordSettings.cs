using System;
using System.Linq;
using Aura.Core.Api.Settings;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private ISettingsApi? personalSettings;
    private IDisposable? recordPreferences;
    private string sceneSetting="", preferencePlayer="";
    private bool keepScenes=true;
    internal void ConfigurePersonalRecords(ISettingsApi settings)
    {
        string Declare(string id,string label)
        {
            var setting=settings.RegisterSetting(new SettingSpec(id,label,SettingValueKind.Boolean,"true"));
            if(!setting.IsSuccess)throw new InvalidOperationException(setting.Error.Message);
            return setting.Value;
        }
        sceneSetting=Declare("Records.NativeScene","录制本人原生战斗画面");
        personalSettings=settings;
    }
    private bool AllowsSceneRecording()
    {
        if(!core.HasLocalPlayer || personalSettings==null)return false;
        string current=core.LocalPlayer.Id;
        if(current!=preferencePlayer || recordPreferences==null)
        {
            recordPreferences?.Dispose(); recordPreferences=null;
            preferencePlayer=current; keepScenes=false;
            var result=personalSettings.ObserveSettings(core.Runtime,rows=>{
                if(!core.HasLocalPlayer || core.LocalPlayer.Id!=current)return;
                keepScenes=rows.FirstOrDefault(r=>r.Key==sceneSetting)?.EffectiveJson=="true";
            });
            if(result.IsSuccess)recordPreferences=result.Value;
        }
        return keepScenes;
    }
}
