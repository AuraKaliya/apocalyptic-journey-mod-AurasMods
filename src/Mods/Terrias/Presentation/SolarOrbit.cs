using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Terrias.Presentation;

public sealed partial class SolarOrbit:ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var media=session.GetService<IPresentationApi>();if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        if(media.Value is not ICharacterOrbitApi orbits)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"缺少角色轨道外观接口。");
        var settings=session.GetService<ISettingsApi>();if(!settings.IsSuccess)return Result<Unit>.Failure(settings.Error);
        var setting=settings.Value.RegisterSetting(new SettingSpec("Visual.SolarOrbit","乌娜的战斗轨道火",SettingValueKind.Boolean,"false"));
        if(!setting.IsSuccess)return Result<Unit>.Failure(setting.Error);
        foreach(var file in Files.Where(f=>f.LocalId!="Orbit.Atlas"))
        {
            var answer=resources.Value.RegisterResource(file);if(!answer.IsSuccess)return Result<Unit>.Failure(answer.Error);
        }
        var ids=Files.Select(d=>new PublishedResourceRef(new ResourceId(session.Provider,d.LocalId),d.Version,d.Sha256)).ToArray();
        // The archived strip is optional. The shipped six-layer renderer only consumes the mask and noise.
        resources.Value.RegisterResource(Files.Single(file=>file.LocalId=="Orbit.Atlas"));
        var registered=orbits.RegisterCharacterOrbit(new CharacterOrbitDefinition("WuNaOrbit","Terrias_wuna_wuna",setting.Value,100,ids[0],ids[1],ids[2],
            "Terrias/WunaOrbitFire","_MainTex","_NoiseTex","_TerriasFlowTime","_TerriasIntensity","_TerriasLayer","_TerriasCoreMode",Layers));
        if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        return Result<Unit>.Success(Unit.Value);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
