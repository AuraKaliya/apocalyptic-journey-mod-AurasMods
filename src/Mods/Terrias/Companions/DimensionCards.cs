using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Companions;

internal static class DimensionCards
{
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var data=session.GetService<IContentApi>();if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
        var battle=session.GetService<ICompanionBattleApi>();if(!battle.IsSuccess)return Result<Unit>.Failure(battle.Error);
        foreach(var row in new[]{(ContentKind.Card,"heart_change"),(ContentKind.Buff,"heart_change_control")})
        {
            var entry=data.Value.RegisterContent(new ContentDefinition("Dimensions."+row.Item2,row.Item1,packageRow:new NativeTableRow("terrias",row.Item2)));
            if(entry.IsSuccess)continue;
            var table=data.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
            if(entry.Error.Code==CoreErrorCode.SourceUnavailable&&table.IsSuccess&&table.Value.Rows.Count==0)break;
            return Result<Unit>.Failure(entry.Error);
        }
        var heart=new CompanionCardEffect("Terrias_terrias_heart_change",CompanionCardEffectKind.ControlTarget,
            actions:1,targetPolicy:CompanionTargetPolicy.Reselect).WithControlWindow(2,"Terrias_terrias_heart_change_control");
        var registered=battle.Value.RegisterCardEffect(heart);
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
}
