using System;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private string showWorld="",showBackdrop="",reduceMotion="",worldStrength="";
    internal (bool Enabled,bool Backdrop,bool Reduced,float Strength) SceneryPreferences(ScopeRef scope)
    {
        string Read(string key,string fallback)
        {
            var r=preferences.GetEffectiveSetting(key,scope);
            return r.IsSuccess?r.Value.EffectiveJson??fallback:fallback;
        }
        string strength=Read(worldStrength,"0.8");
        return (Read(showWorld,"true")=="true",Read(showBackdrop,"true")=="true",Read(reduceMotion,"false")=="true",
            float.TryParse(strength,NumberStyles.Float,CultureInfo.InvariantCulture,out float value)?Math.Min(1f,Math.Max(0f,value)):0.8f);
    }
    private void RegisterScenerySettings()
    {
        string Register(string id,string title,SettingValueKind kind,string initial,decimal? min=null,decimal? max=null)
        {
            var registered=preferences.RegisterSetting(new SettingSpec("Media.Scenery."+id,title,kind,initial,minimum:min,maximum:max));
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
            return registered.Value;
        }
        showWorld=Register("Enabled","战斗场地表现",SettingValueKind.Boolean,"true");
        showBackdrop=Register("Background","显示场地背景",SettingValueKind.Boolean,"true");
        reduceMotion=Register("ReducedMotion","减少场地动态效果",SettingValueKind.Boolean,"false");
        worldStrength=Register("Intensity","场地光效强度",SettingValueKind.Number,"0.8",0,1);
    }
    private static bool ValidScenery(PresentationDefinition definition)
    {
        var style=definition.Atmosphere;
        static bool Color(string? text)=>text!=null&&text.Length==7&&text[0]=='#'&&text.Skip(1).All(Uri.IsHexDigit);
        return style==null||definition.Slot==PresentationSlot.BattlefieldBackdrop&&Enum.IsDefined(typeof(BattlefieldMotif),style.Motif)&&
            Color(style.PrimaryColor)&&Color(style.AccentColor)&&style.ParticleCount is >=0 and <=36;
    }
    internal BattlefieldAtmosphere? Atmosphere(Asset asset)=>definitions.TryGetValue(asset.Id,out var source)?source.Spec.Atmosphere:null;
    internal long SceneryResourceRevision=>content.ResourceRevision.Value;
    internal string ScenerySignature(Asset asset)=>asset.Id+"/"+asset.Identity+"/"+(definitions.TryGetValue(asset.Id,out var source)?source.Signature:"");
}
