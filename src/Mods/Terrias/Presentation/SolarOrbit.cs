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
    private IDisposable? changes;
    public Result<Unit> Activate(ICoreSession session)
    {
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var media=session.GetService<IPresentationApi>();if(!media.IsSuccess)return Result<Unit>.Failure(media.Error);
        if(media.Value is not ICharacterOrbitApi orbits)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"缺少角色轨道外观接口。");
        var settings=session.GetService<ISettingsApi>();if(!settings.IsSuccess)return Result<Unit>.Failure(settings.Error);
        var views=session.GetService<IViewApi>();if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        var ops=session.GetService<IOperationApi>();if(!ops.IsSuccess)return Result<Unit>.Failure(ops.Error);
        var scopes=session.GetService<IScopeLifecycle>();if(!scopes.IsSuccess)return Result<Unit>.Failure(scopes.Error);
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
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
        var api=settings.Value;var controls=views.Value;var operations=ops.Value;
        var page=controls.RegisterView(new ViewDefinition("SolarOrbitMenu","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Menu,new ViewRect(.025f,.505f,.185f,.555f))),
            ctx=>{
                var value=api.GetEffectiveSetting(setting.Value,ctx.Scope);
                return new ViewComponent("Switch",ComponentKind.Button,"乌娜轨道火 · "+(value.IsSuccess&&value.Value.EffectiveJson=="true"?"开":"关"),enabled:value.IsSuccess&&scopes.Value.HasLocalPlayer);
            },(ctx,action)=>{
                if(action.Key!="Switch"||!scopes.Value.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"原个人设置已关闭。");
                var prior=api.GetEffectiveSetting(setting.Value,ctx.Scope);if(!prior.IsSuccess)return Result<Unit>.Failure(prior.Error);
                var opened=operations.BeginOperation(new OperationRequest(ctx.Scope,Guid.NewGuid().ToString("N"),scopes.Value.LocalPlayer,"Terrias.RoleOrbitPreference"));
                if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
                var tx=opened.Value.Transaction!;
                var write=api.SetPlayerOverride(tx,setting.Value,prior.Value.Revision,prior.Value.EffectiveJson=="true"?"false":"true");
                if(!write.IsSuccess){operations.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(write.Error);}
                var result=operations.Commit(tx);
                if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
                return result.Value.Status==OperationStatus.Committed?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,result.Value.Reason);
            });
        if(!page.IsSuccess)return Result<Unit>.Failure(page.Error);
        var watch=api.ObserveSettings(runtime.Value,_=>controls.Refresh(page.Value));
        if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);
        changes=watch.Value;return Result<Unit>.Success(Unit.Value);
    }
    public void Deactivate(ModuleStopReason reason){changes?.Dispose();changes=null;}
}
