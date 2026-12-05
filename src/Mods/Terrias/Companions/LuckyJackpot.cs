using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Rewards;

namespace Terrias.Companions;

internal static class LuckyJackpot
{
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var data=session.GetService<IContentApi>();if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
        var declaration=data.Value.RegisterContent(new ContentDefinition("Familiars.LuckyJackpotB",ContentKind.Card,packageRow:new NativeTableRow("terrias","lucky_jackpot_b")));
        if(!declaration.IsSuccess)
        {
            var table=data.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
            if(declaration.Error.Code!=CoreErrorCode.SourceUnavailable||!table.IsSuccess||table.Value.Rows.Count!=0)return Result<Unit>.Failure(declaration.Error);
        }
        var prizes=session.GetService<ICheckedCardRewardApi>();if(!prizes.IsSuccess)return Result<Unit>.Failure(prizes.Error);
        var result=prizes.Value.Register(new CheckedCardReward("LuckyJackpotB","1","Terrias_terrias_lucky_jackpot_b",95,4,true,
            new[]{"ember_cloak_lining","Terrias_terrias_ember_cloak_lining"}));
        return result.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(result.Error);
    }
}
