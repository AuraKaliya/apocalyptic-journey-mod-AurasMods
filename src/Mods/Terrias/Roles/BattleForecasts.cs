using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using static Aura.Core.Api.Simulation.ForecastTarget;

namespace Terrias.Roles;

// Only the fixed, visible part of the card. No scripts, draws or secondary triggers are run in a forecast.
internal static class BattleForecasts
{
    internal static Result<Unit> Register(ICoreSession session)
    {
        var api=session.GetService<ICardForecastApi>();
        if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        return api.Value.Register(TacticalNotes.Version,Cards());
    }

    internal static CardForecast[] Cards()
    {
        const string common="Terrias_terrias_",flame=common+"gathered_flame",burn="buff_burn",
            body=common+"body_burn",radiance=common+"solar_radiance",crown=common+"solar_crown";
        const string sun="按普通日耀上限 12 估算，乌娜可达 15。未计冕阶与其他触发。";
        ForecastInstruction Add(string id,int cap,int gain,ForecastTarget who=Self)=>
            new(ForecastEffect.AddStatus,who,gain,id,cap);
        ForecastInstruction Clear(string id,int cap,ForecastTarget who=Self)=>
            new(ForecastEffect.ClearStatus,who,status:id,limit:cap);
        return new CardForecast[]
        {
            new(common+"spark",sun, new(ForecastEffect.Damage,Selected,5),Add(burn,49,2,Selected),Add(radiance,12,1)),
            new(common+"draw_flame","按目标现有灼烧转化，未计被动。",
                new(ForecastEffect.AddStatus,Self,0,flame,999,burn,fromSelected:true),Clear(burn,49,Selected)),
            new(common+"gathered_flame_shield","按当前聚焰估算，未计移除后的联动。",
                new(ForecastEffect.Shield,Self,6,sourceStatus:flame),Clear(flame,999)),
            new(common+"ember_cloak_card","合计后向下取整，未计清除状态带来的联动。",
                new(ForecastEffect.Shield,Self,sourceStatus:burn,secondStatus:body,divisor:2),
                Add(common+"ember_cloak",1,1),Clear(burn,49),Clear(body,999)),
            new(common+"solar_coronation",sun,Add(radiance,12,3),Add(crown,2,2)),
            new("Terrias_wuna_wuna_coronation_token",sun,Add(radiance,12,2),Add(crown,2,2)),
            new(common+"solar_ignition","只列立即触发前的施加量，未计随后的灼烧结算。",Add(burn,49,2,Enemies)),
            new(common+"solar_return","未预测抽牌。"+sun,Add(radiance,12,1)),
            new(common+"kuutar_morning_mist","只列引力涟漪，未预测抽牌和引力变化。",Add(ColumbinaMoon.Ripple,20,3))
        };
    }
}
