using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Terrias.Presentation;

public sealed class BattleCastIntroduction:ICoreModule
{
    private IDisposable? subscription;
    public Result<Unit> Activate(ICoreSession session)
    {
        var rendering=session.GetService<IPresentationApi>();
        if(!rendering.IsSuccess)return Result<Unit>.Failure(rendering.Error);
        if(rendering.Value is not IBattleOpeningApi openings)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"当前不能接入真实战斗开场。");
        var settings=session.GetService<ISettingsApi>();if(!settings.IsSuccess)return Result<Unit>.Failure(settings.Error);
        var views=session.GetService<IViewApi>();if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        var operations=session.GetService<IOperationApi>();if(!operations.IsSuccess)return Result<Unit>.Failure(operations.Error);
        var scopes=session.GetService<IScopeLifecycle>();if(!scopes.IsSuccess)return Result<Unit>.Failure(scopes.Error);
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var field=settings.Value.RegisterSetting(new SettingSpec("Battle.OpeningDirector","战斗开场演出",SettingValueKind.Boolean,"true"));
        if(!field.IsSuccess)return Result<Unit>.Failure(field.Error);
        var rule=openings.RegisterBattleOpening(new BattleOpeningDefinition("NativeBattleCast",field.Value,100));
        if(!rule.IsSuccess)return Result<Unit>.Failure(rule.Error);
        var page=views.Value.RegisterView(new ViewDefinition("BattleCastPreference","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Menu,new ViewRect(.025f,.447f,.185f,.497f))),
            ctx=>{
                var current=settings.Value.GetEffectiveSetting(field.Value,ctx.Scope);
                string state=current.IsSuccess?(current.Value.EffectiveJson=="true"?"开":"关"):"未就绪";
                return new ViewComponent("Toggle",ComponentKind.Button,"战斗开场演出　"+state,enabled:current.IsSuccess&&scopes.Value.HasLocalPlayer);
            },(ctx,action)=>{
                if(action.Key!="Toggle"||!scopes.Value.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请先选择本人档案。");
                var value=settings.Value.GetEffectiveSetting(field.Value,ctx.Scope);if(!value.IsSuccess)return Result<Unit>.Failure(value.Error);
                var begin=operations.Value.BeginOperation(new OperationRequest(ctx.Scope,Guid.NewGuid().ToString("N"),scopes.Value.LocalPlayer,"Terrias.BattleOpeningPreference"));
                if(!begin.IsSuccess)return Result<Unit>.Failure(begin.Error);
                var tx=begin.Value.Transaction!;
                var write=settings.Value.SetPlayerOverride(tx,field.Value,value.Value.Revision,value.Value.EffectiveJson=="true"?"false":"true");
                if(!write.IsSuccess){operations.Value.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(write.Error);}
                var receipt=operations.Value.Commit(tx);if(!receipt.IsSuccess)return Result<Unit>.Failure(receipt.Error);
                return receipt.Value.Status==OperationStatus.Committed?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,receipt.Value.Reason);
            });
        if(!page.IsSuccess)return Result<Unit>.Failure(page.Error);
        var watch=settings.Value.ObserveSettings(runtime.Value,_=>views.Value.Refresh(page.Value));
        if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);
        subscription=watch.Value;return Result<Unit>.Success(Unit.Value);
    }
    public void Deactivate(ModuleStopReason reason){subscription?.Dispose();subscription=null;}
}
