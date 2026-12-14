using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Masquerade;

internal static class Polymorph
{
    private const string Family="Terrias_terrias_polymorph",Template=Family+"_role_template",Marker=Family+"_trait";
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var content=session.GetService<IContentApi>();if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        var api=session.GetService<ICareerRuleApi>();if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        foreach(var (kind,row) in new[]{(ContentKind.Card,"polymorph"),(ContentKind.Card,"polymorph_role_template"),(ContentKind.Buff,"polymorph_trait")})
        {
            var bound=content.Value.RegisterContent(new ContentDefinition("Polymorph."+row,kind,packageRow:new NativeTableRow("terrias",row)));
            if(bound.IsSuccess)continue;
            if(bound.Error.Code==CoreErrorCode.SourceUnavailable)
            {var table=content.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));if(table.IsSuccess&&table.Value.Rows.Count==0)break;}
            return Result<Unit>.Failure(bound.Error);
        }
        var result=api.Value.Register(new CareerRule(Family,"2",Array.Empty<string>(),new[]{Family,Template},new[]{Marker},Array.Empty<string>())
            .WithBattleForms(Family,Template,Marker),Run);
        return result.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(result.Error);
    }
    private static void Run(ICareerTurn raw)
    {
        if(raw is not ICareerFormTurn t)return;
        if(t.Moment==CareerMoment.CardPrepared&&t.Definition==Template){t.SetUsable(t.HasFormCard(Template));return;}
        if(t.Moment==CareerMoment.BuffCleared&&t.Definition==Marker){t.ReleaseForm(Marker);return;}
        if(t.Moment!=CareerMoment.Card)return;
        if(t.Definition==Template){t.EnterFormCard(Template,Marker);return;}
        if(t.Definition!=Family)return;
        var choices=t.AvailableForms();
        if(choices.Count==0){t.Notice("当前没有可借用的已解锁角色。");return;}
        t.Choose("百变 · 选择化身",choices.Select(x=>new ChoiceOption(x.Id,x.Name==x.Id?"未命名角色":x.Name,new SelectionArtwork(ContentKind.Career,x.Id))).ToArray(),true,(current,id)=>{
            if(current is ICareerFormTurn choice&&!string.IsNullOrEmpty(id)&&choices.Any(x=>x.Id==id))choice.GiveFormCard(Template,id);
        });
    }
}
