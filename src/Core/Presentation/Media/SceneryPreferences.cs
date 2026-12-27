using System;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Combat.Careers;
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
    // A badge is shared battle information. This gate is for the local scenery lease only.
    internal static bool NeedsScenery((bool Enabled,bool Backdrop,bool Reduced,float Strength) config)=>
        config.Enabled&&(config.Backdrop||config.Strength>0);

    // Brightness and motion are live parameters, not part of a texture request's identity.
    internal static bool SameScenery(string subject,bool backdrop,string[] requested,BattleFieldSnapshot state,
        (bool Enabled,bool Backdrop,bool Reduced,float Strength) settings,string[] available)=>
        state.Stacks>0&&state.Field==subject&&NeedsScenery(settings)&&settings.Backdrop==backdrop&&
        requested.SequenceEqual(available,StringComparer.Ordinal);

    // Use only the already authorised fallback chain. A plain picture has no ambient pass.
    internal Asset? AmbientSource(Asset[] sources)=>
        sources.FirstOrDefault(a=>Atmosphere(a) is { Motif: not BattlefieldMotif.None });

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
    internal static bool ValidScenery(PresentationDefinition definition,string provider)
    {
        var style=definition.Atmosphere;
        static bool Label(Aura.Core.Api.GUI.GuiText text,int rows)=>text!=null&&
            new[]{text.Chinese,text.Traditional,text.English,text.Japanese}.All(t=>
                t!=null&&t.Split('\n') is {} lines&&lines.Length<=rows&&lines.All(s=>Name(s,80)));
        if(style?.Status!=null||style?.Layers!=null)
        {
            if(definition.Subject=="*"||definition.AlternativeResources.Count!=0||
                !ResourceId.TryParse(definition.Resource,out var primary)||primary.Provider.Value!=provider)return false;
            if(style.Status is {} status&&(!Label(status.Title,1)||!Label(status.Description,3)||!Color(status.Color)||
                status.MaximumDescription!=null&&!Label(status.MaximumDescription,3)||!Pinned(status.Emblem)||
                status.Emblem.Id.Provider.Value!=provider||primary.Equals(status.Emblem.Id)))return false;
            if(style.Status?.Reactions is {} labels&&(!Label(labels.Charged,1)||!Label(labels.Bloom,1)||!Label(labels.Crystal,1)))return false;
            if(style.Layers is {} sheet&&(!Pinned(sheet.Atlas)||sheet.Atlas.Id.Provider.Value!=provider||
                primary.Equals(sheet.Atlas.Id)||style.Status?.Emblem.Id.Equals(sheet.Atlas.Id)==true))return false;
        }
        if(style?.Layers is {} layers)
        {
            if(layers.Details.Count>0&&(!layers.ReflectiveFloor||layers.Glow!=null||layers.MarkCenters.Count!=0||
                style.Motif is not (BattlefieldMotif.Petals or BattlefieldMotif.Stars)||layers.Details.Count>9||
                layers.Details.Any(p=>p==null||p.Size is <20 or >216||p.X is <0 or >1600||p.Y is <0 or >900||
                    style.Motif==BattlefieldMotif.Petals&&p.Y<layers.GroundRow)))return false;
            if(layers.Glow is {} glow&&(glow.X is <0 or >=1600||glow.Y is <0 or >=900||glow.Start<1||
                glow.Flare<glow.Start||glow.Peak<glow.Flare))return false;
            if(layers.GroundRow is <540 or >700||layers.MarkCenters.Count>9||layers.MarkCenters.Distinct().Count()!=layers.MarkCenters.Count||
                layers.MarkCenters.Any(mark=>mark<88||mark>1512))return false;
        }
        static bool Color(string? text)=>text!=null&&text.Length==7&&text[0]=='#'&&text.Skip(1).All(Uri.IsHexDigit);
        return style==null||definition.Slot==PresentationSlot.BattlefieldBackdrop&&Enum.IsDefined(typeof(BattlefieldMotif),style.Motif)&&
            Color(style.PrimaryColor)&&Color(style.AccentColor)&&style.ParticleCount is >=0 and <=36;
    }
    internal BattlefieldAtmosphere? Atmosphere(Asset asset)=>definitions.TryGetValue(asset.Id,out var source)?source.Spec.Atmosphere:null;
    internal Asset? SceneryAtlas(ScopeRef scope,Asset primary,BattlefieldLayers layers)
    {
        if(!definitions.TryGetValue(primary.Id,out var d)||d.Spec.Atmosphere?.Layers!=layers||
            d.Spec.Resource!=primary.Resource)return null;
        var root=content.GetPublishedResource(owner,primary.Resource,scope);
        if(root==null||root.Identity.Sha256!=primary.Digest||root.Identity.Version.ToString()!=primary.Version||
            !root.Descriptor.Dependencies.Contains(layers.Atlas)||!root.Descriptor.Usages.Any(u=>
                u.Use==ResourceUse.BattlefieldBackdrop&&u.Subject==d.Spec.Subject&&u.Visibility!=ResourceVisibility.Internal))return null;
        var sheet=content.ResourceStore.Dependency(layers.Atlas);
        if(!sheet.IsSuccess||sheet.Value.Descriptor.Kind!=ResourceKind.Image||!sheet.Value.Descriptor.Usages.Any(u=>
            u.Use==ResourceUse.BattlefieldBackdrop&&u.Subject==d.Spec.Subject&&u.Visibility==ResourceVisibility.Internal))return null;
        var file=content.ResourceStore.PresentationFile(sheet.Value);
        return file.IsSuccess?new Asset{Id=primary.Id,Resource=layers.Atlas.Id.ToString(),Kind=nameof(ResourceKind.Image),
            Version=layers.Atlas.Version.ToString(),Digest=layers.Atlas.Sha256,Path=file.Value}:null;
    }
    internal BattlefieldStatus? FieldStatus(string subject,string provider)
    {
        foreach(var d in definitions.Values)
            if(d.Spec.Subject==subject&&d.Spec.IsDefault&&d.Spec.Atmosphere?.Status is {} value&&
                value.Emblem.Id.Provider.Value==provider)return value;
        return null;
    }
    internal Asset? FieldEmblem(ScopeRef scope,string subject,string provider)
    {
        foreach(var d in definitions.Values)
        {
            if(d.Spec.Subject!=subject||d.Spec.Atmosphere?.Status is not {} status||!d.Spec.IsDefault||
                status.Emblem.Id.Provider.Value!=provider)continue;
            return LocalImage(scope,new Asset{Id=d.Id},subject,ResourceUse.BuffIcon,status.Emblem);
        }
        return null;
    }
    internal long SceneryResourceRevision=>content.ResourceRevision.Value;
    internal string ScenerySignature(Asset asset)=>asset.Id+"/"+asset.Identity+"/"+(definitions.TryGetValue(asset.Id,out var source)?source.Signature:"");
}
