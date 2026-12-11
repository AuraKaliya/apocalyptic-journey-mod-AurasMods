using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Companions;

internal static class NativeFamiliars
{
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var service=session.GetService<IFamiliarSelectionApi>();if(!service.IsSuccess)return Result<Unit>.Failure(service.Error);
        var catalog=session.GetService<IContentApi>();if(!catalog.IsSuccess)return Result<Unit>.Failure(catalog.Error);
        var definitions=new[]{("Dusk","dusk","dusk_afterheat_recovery","dusk_afterheat_recovery_trait"),
            ("StarClayDoll","star_clay_doll","star_clay_doll_placeholder","star_clay_doll_trait"),
            ("SandroneCat","sandrone_cat","sandrone_cat_placeholder","sandrone_cat_trait")};
        var rows=definitions.SelectMany(d=>new[]{(ContentKind.Partner,d.Item2),(ContentKind.Blessing,d.Item3),(ContentKind.Buff,d.Item4)})
            .Concat(new[]{(ContentKind.Buff,"star_clay_body")});
        foreach(var row in rows)
        {
            var registered=catalog.Value.RegisterContent(new ContentDefinition("Familiar."+row.Item1+"."+row.Item2,row.Item1,packageRow:new NativeTableRow("terrias",row.Item2)));
            if(registered.IsSuccess)continue;
            var current=catalog.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
            if(registered.Error.Code==CoreErrorCode.SourceUnavailable&&current.IsSuccess&&current.Value.Rows.Count==0)break;
            return Result<Unit>.Failure(registered.Error);
        }
        foreach(var d in definitions)
        {
            var species=new FamiliarSpecies(d.Item1,"Terrias_terrias_"+d.Item2,"Terrias_terrias_"+d.Item3,true,"Terrias_FamiliarRunActivePartner");
            var registered=service.Value.Register(d.Item1=="SandroneCat"?species.WithArchive("Familiars","桑多涅喵"):species);
            if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        }
        var battle=session.GetService<IFamiliarBattleApi>();if(!battle.IsSuccess)return Result<Unit>.Failure(battle.Error);
        var dusk=battle.Value.Register(new FamiliarBattleRule("DuskAfterheat","1","Dusk","Terrias_terrias_dusk_afterheat_recovery_trait",
            new[]{new FamiliarStatusReward("buff_burn","Terrias_terrias_ember",3),new FamiliarStatusReward("buff_burn","Terrias_terrias_gathered_flame",3)}));
        if(!dusk.IsSuccess)return Result<Unit>.Failure(dusk.Error);
        var doll=battle.Value.Register(new FamiliarBattleRule("StarClayDoll","1","StarClayDoll","Terrias_terrias_star_clay_doll_trait",
            System.Array.Empty<FamiliarStatusReward>()).WithRescue("Terrias_terrias_star_clay_body",2));
        if(!doll.IsSuccess)return Result<Unit>.Failure(doll.Error);
        var cat=battle.Value.Register(new FamiliarBattleRule("SandroneCat","1","SandroneCat","Terrias_terrias_sandrone_cat_trait",
            System.Array.Empty<FamiliarStatusReward>()).WithSettlementGrowth(4,1));
        return cat.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(cat.Error);
    }
}
