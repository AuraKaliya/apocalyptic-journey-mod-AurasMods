using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace Terrias.Presentation;

public sealed class BattleCastIntroduction:ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var rendering=session.GetService<IPresentationApi>();
        if(!rendering.IsSuccess)return Result<Unit>.Failure(rendering.Error);
        if(rendering.Value is not IBattleOpeningApi openings)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"当前不能接入真实战斗开场。");
        var settings=session.GetService<ISettingsApi>();if(!settings.IsSuccess)return Result<Unit>.Failure(settings.Error);
        var field=settings.Value.RegisterSetting(new SettingSpec("Battle.OpeningDirector","战斗开场演出",SettingValueKind.Boolean,"true"));
        if(!field.IsSuccess)return Result<Unit>.Failure(field.Error);
        var rule=openings.RegisterBattleOpening(new BattleOpeningDefinition("NativeBattleCast",field.Value,100));
        if(!rule.IsSuccess)return Result<Unit>.Failure(rule.Error);
        return Result<Unit>.Success(Unit.Value);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
