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
        foreach(var row in new[]{(ContentKind.Card,"heart_change"),(ContentKind.Buff,"heart_change_control"),(ContentKind.Card,"spirit_ball")})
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
        if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        var capture=session.GetService<ICompanionCaptureApi>();if(!capture.IsSuccess)return Result<Unit>.Failure(capture.Error);
        var ball=capture.Value.RegisterPolicy(new CapturePolicy("DimensionSpiritBall","Terrias/Spirits","*",1000,8000,
            requiredCard:"Terrias_terrias_spirit_ball").WithTerminalProfiles(DimensionCaptureProfiles.Forms));
        return ball.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(ball.Error);
    }
}
