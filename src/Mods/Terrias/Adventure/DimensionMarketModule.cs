using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Shop;

namespace Terrias.Adventure;

public sealed class DimensionMarketModule : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var markets=session.GetService<IPersonalMarketApi>();
        if(!markets.IsSuccess)return Result<Unit>.Failure(markets.Error);
        var catalog=session.GetService<IContentApi>();
        if(!catalog.IsSuccess)return Result<Unit>.Failure(catalog.Error);
        var row=catalog.Value.RegisterContent(new ContentDefinition("DimensionMarket.Node",ContentKind.Map,
            packageRow:new NativeTableRow("terrias","dimension_shop")));
        if(!row.IsSuccess && row.Error.Code!=CoreErrorCode.SourceUnavailable)return Result<Unit>.Failure(row.Error);
        var entry=markets.Value.Register(new PersonalMarket("DimensionMarket","Terrias_terrias_dimension_shop","TerriasDimensionShop",
            new[]{"Terrias_terrias_cardpack_more_dimensions"},new[]{3,4},3,8,8,1,"Terrias_DimensionShop_").WithBuyback(20,70));
        return entry.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(entry.Error);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
